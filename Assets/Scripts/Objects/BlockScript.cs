using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class BlockScript : HoldableItem
{
	[SerializeField] protected List<Animator> animators = new();
	protected List<BlockOverlapCheck> _overlapChecks = new();

	/// <summary>
	/// Set by PlayerBlockHandler when its own placement check already accepted
	/// this spot. The old appear check (hide any sub-block found inside
	/// something) then must not run: the accepted margin lets a sub-block start
	/// a little inside a neighbour or a wall until the placing shove frees it,
	/// and the appear check hid it — a square lost a block, and pieces placed
	/// against a wall sometimes vanished (dic 2026).
	/// </summary>
	public bool PlacementChecked { get; set; }

	// ── Piece life (GDD, vida de la pieza, nov 2026) ─────────────────────────
	// The life belongs to the whole piece, not to each block: every kick takes
	// one (once per kick, however many of its blocks it touches) and at zero
	// the piece breaks whole and disappears. Bomb, anvil and super kick deal
	// more than any life, so they break it whole in one go.

	[SerializeField, Min(1), Tooltip("Golpes que aguanta la pieza entera. Igual para todos los tipos (GDD: 3).")]
	private int pieceLife = 3;

	[SerializeField, Tooltip("Tinte con la pieza a punto de romperse (un estado por golpe hasta tener sprites de grieta).")]
	private Color damagedColor = new Color(1f, 0.45f, 0.4f, 1f);

	private List<BlockDamageable> _damageables = new();
	private int _aliveChildCount;
	private int _life;

	/// <summary>Hits left before the piece breaks whole.</summary>
	public int Life => _life;

	// ── Push (GDD, empujar, nov 2026) ─────────────────────────────────────────
	// A placed piece is held still sideways (X frozen) until someone pushes it:
	// leaning on it a moment, or kicking it. The push goes from piece to piece
	// by contact, everything resting on top rides along (and stays behind if
	// it hits something), and two pushes in opposite directions cancel out.
	// What rides along moves exactly as far as what carries it really moved:
	// once the base is stopped (against a wall, another stack), the pieces on
	// top stay where they are instead of sliding off it (dic 2026).

	[Header("Empuje y patada")]
	[SerializeField, Min(0f), Tooltip("Velocidad a la que la patada desliza la pieza (escala con la variable Empuje de la progresión).")]
	private float kickSlideSpeed = 5f;

	[SerializeField, Min(0f), Tooltip("Cuánto dura ese deslizamiento. Velocidad x duración = distancia de la patada.")]
	private float kickSlideSeconds = 0.2f;

	private float _rightUntil, _leftUntil;   // fixed time until which a push in each direction holds
	private float _rightSpeed, _leftSpeed;
	private bool  _xFree;

	// Riding on a pushed piece: follow what the carrier really moved, not the push.
	private BlockScript _carrier;
	private float _followUntil;

	// Sideways distance the physics really moved this piece in the last step.
	private float _lastX, _realizedVX, _realizedAt = float.NegativeInfinity;

	private static readonly RaycastHit2D[]     CastHits = new RaycastHit2D[16];
	private static readonly HashSet<BlockScript> Visited  = new();
	private static readonly Queue<(BlockScript piece, BlockScript carrier)> Frontier = new();
	private const int MaxPushGroup = 32;

	/// <summary>Placed in the world (not in someone’s hand), so it can be pushed.</summary>
	public bool IsPlacedPiece => !holding && rb2d != null && rb2d.bodyType == RigidbodyType2D.Dynamic && gameObject.activeInHierarchy;

	/// <summary>
	/// Pushes <paramref name="first"/> sideways for <paramref name="seconds"/> and with it
	/// every piece it touches in that direction (the chain) and everything
	/// resting on any of them (the riders, which do not push what is in front
	/// of them and only move as far as the piece under them really moves: if
	/// it is stopped, they stay put; if they hit something they stay behind).
	/// </summary>
	public static void PushGroup(BlockScript first, float direction, float speed, float seconds, bool kick = false)
	{
		if (first == null || !first.IsPlacedPiece || direction == 0f) return;

		Visited.Clear();
		Frontier.Clear();
		Frontier.Enqueue((first, null));
		Visited.Add(first);

		Vector2 forward = new Vector2(Mathf.Sign(direction), 0f);
		while (Frontier.Count > 0 && Visited.Count <= MaxPushGroup)
		{
			(BlockScript piece, BlockScript carrier) = Frontier.Dequeue();
			if (carrier == null)
			{
				if (kick) piece.RequestKick(direction, speed * seconds);
				else      piece.RequestPush(direction, speed, seconds);
				piece.EnqueueTouching(forward, null);
			}
			else
			{
				piece.RequestFollow(carrier, kick ? KickDuration : seconds);
				if (kick) piece.RequestHop();
			}

			piece.EnqueueTouching(Vector2.up, piece);
		}
	}

	/// <param name="carrier">Null: part of the chain (pushed itself). Else: rides on that piece.</param>
	private void EnqueueTouching(Vector2 direction, BlockScript carrier)
	{
		var filter = new ContactFilter2D { useTriggers = false };
		filter.NoFilter();
		filter.useTriggers = false;

		int count = rb2d.Cast(direction, filter, CastHits, 0.06f);
		for (int i = 0; i < count; i++)
		{
			// The cast also returns, at distance 0, what it already touches on another side
			// (the piece below when looking ahead, the one beside when looking up). That put
			// supports and neighbours in the group, with the weight of the whole tower, and the
			// piece did not move even with room to. Only what is really that way counts.
			Vector2 n = CastHits[i].normal;
			if (n.sqrMagnitude > 0.01f ? Vector2.Dot(n, direction) > -0.5f
			                           : Vector2.Dot(CastHits[i].point - rb2d.worldCenterOfMass, direction) <= 0f) continue;
			BlockScript other = CastHits[i].collider != null ? CastHits[i].collider.GetComponentInParent<BlockScript>() : null;
			if (other == null || other == this || !other.IsPlacedPiece) continue;
			if (Visited.Add(other)) Frontier.Enqueue((other, carrier));
		}
	}

	private void RequestPush(float direction, float speed, float seconds)
	{
		float until = Time.fixedTime + Mathf.Max(seconds, Time.fixedDeltaTime);
		if (direction > 0f) { _rightUntil = Mathf.Max(_rightUntil, until); _rightSpeed = speed; }
		else                { _leftUntil  = Mathf.Max(_leftUntil, until);  _leftSpeed  = speed; }
	}

	/// <summary>
	/// Rides on <paramref name="carrier"/>: copies what it really moved each step.
	/// One step behind it (it reads the carrier's last step), so it also runs
	/// one step longer: the distance it covers is the same.
	/// </summary>
	private void RequestFollow(BlockScript carrier, float seconds)
	{
		_carrier     = carrier;
		_followUntil = Mathf.Max(_followUntil, Time.fixedTime + Mathf.Max(seconds, Time.fixedDeltaTime) + Time.fixedDeltaTime);
	}

	/// <summary>
	/// How fast the physics really moved this piece sideways in the last step
	/// (0 if it was held by a wall or the stack in front). Worked out once per
	/// tick, whoever asks first, so order between pieces does not matter.
	/// </summary>
	private float RealizedVelocityX()
	{
		float now = Time.fixedTime;
		if (_realizedAt == now) return _realizedVX;

		float x = rb2d.position.x;
		bool lastStep = now - _realizedAt < Time.fixedDeltaTime * 1.5f;
		_realizedVX = lastStep ? (x - _lastX) / Time.fixedDeltaTime : 0f;
		_lastX      = x;
		_realizedAt = now;
		return _realizedVX;
	}

	// A kick leaves fast, dies out smoothly and gives a little hop. It covers
	// the same distance as before (kickSlideSpeed x kickSlideSeconds). What
	// rides on top hops too, so the tower stays together (Mateo, dic 2026).
	private const float KickDuration = 0.35f;  // how long the slide lasts
	private const float KickHopSpeed = 5f;     // initial speed of the hop (~0.3 blocks)
	private const float KickHopRise  = 0.12f;  // how long the hop rises
	private float _kickEnd, _kickPeak, _kickDir, _hopEnd;

	private void RequestKick(float direction, float distance)
	{
		_kickDir  = Mathf.Sign(direction);
		_kickPeak = 3f * distance / KickDuration; // curve (1-t)^2: distance = peak x duration / 3
		_kickEnd  = Time.fixedTime + KickDuration;
		RequestHop();
	}

	private void RequestHop() => _hopEnd = Time.fixedTime + KickHopRise;

	private void FixedUpdate()
	{
		if (!IsPlacedPiece) return;

		RealizedVelocityX();   // keep the record every tick, even when not pushed

		float now   = Time.fixedTime;
		bool  right = now <= _rightUntil;
		bool  left  = now <= _leftUntil;

		// Opposite pushes on the same piece cancel (the "pulseada").
		float velocityX = right && !left ? _rightSpeed : left && !right ? -_leftSpeed : 0f;

		// A kick the same way as a push: the faster one wins. Opposite ways: they cancel.
		bool kicked = now < _kickEnd;
		if (kicked)
		{
			float k     = (_kickEnd - now) / KickDuration;
			float kickV = _kickDir * _kickPeak * k * k;
			if (right && left)                                   velocityX = 0f;
			else if (velocityX == 0f)                            velocityX = kickV;
			else if (Mathf.Sign(velocityX) == Mathf.Sign(kickV)) velocityX = Mathf.Abs(kickV) > Mathf.Abs(velocityX) ? kickV : velocityX;
			else                                                 velocityX = 0f;
		}

		// The hop: up for an instant (making up for damping and gravity), then it falls on its own.
		if (now < _hopEnd)
		{
			float dt   = Time.fixedDeltaTime;
			float hopV = KickHopSpeed * (_hopEnd - now) / KickHopRise;
			float vy   = hopV * (1f + dt * rb2d.linearDamping) - Physics2D.gravity.y * rb2d.gravityScale * dt;
			rb2d.linearVelocity = new Vector2(rb2d.linearVelocity.x, Mathf.Max(rb2d.linearVelocity.y, vy));
		}

		// Not pushed itself: if it rides a pushed piece it moves only with it.
		if (!right && !left && !kicked && now <= _followUntil && _carrier != null && _carrier.IsPlacedPiece)
		{
			velocityX = _carrier.RealizedVelocityX();
			if (Mathf.Abs(velocityX) < 0.01f) velocityX = 0f;
		}

		if (velocityX != 0f)
		{
			if (!_xFree) { rb2d.constraints = RigidbodyConstraints2D.FreezeRotation; _xFree = true; }
			// The piece’s high linear damping (what keeps its fall steady) would eat
			// part of this every step: compensate so it moves at the set speed.
			float damping = 1f + Time.fixedDeltaTime * rb2d.linearDamping;
			rb2d.linearVelocity = new Vector2(velocityX * damping, rb2d.linearVelocity.y);
		}
		else if (_xFree || (rb2d.constraints & RigidbodyConstraints2D.FreezePositionX) == 0)
		{
			rb2d.linearVelocity = new Vector2(0f, rb2d.linearVelocity.y);
			rb2d.constraints    = RigidbodyConstraints2D.FreezeRotation | RigidbodyConstraints2D.FreezePositionX;
			_xFree = false;
		}

		// Falling: the high damping made everything drop at the same slow speed. Now
		// it starts slow and speeds up to a limit, and starts over once it rests.
		// Both scale with the BlockFall progression variable, which used to act
		// through the gravity scale this overrides.
		float vyNow = rb2d.linearVelocity.y;
		if (now >= _hopEnd && vyNow < -FallStartSpeed)
		{
			float dt   = Time.fixedDeltaTime;
			float fall = ProgressionManager.Get(ProgressionVar.BlockFall);
			_fallSpeed = Mathf.Min(Mathf.Max(_fallSpeed, -vyNow) + FallAccel * fall * dt, MaxFallSpeed * fall);

			// Soft landing: it looks at what is below and never sinks into it in this
			// step. Sinking made the physics spit it back up (the bounce) and, in
			// stacks, the contact jitter set off the fall again. If what is below is
			// falling too, what it is about to drop counts, so a stack falls together.
			float travel  = _fallSpeed * dt;
			float allowed = travel;
			var filter = new ContactFilter2D().NoFilter();
			filter.useTriggers = false;
			int hits = rb2d.Cast(Vector2.down, filter, CastHits, travel + 0.02f);
			for (int i = 0; i < hits; i++)
			{
				Rigidbody2D below = CastHits[i].rigidbody;
				float belowFall   = below != null ? Mathf.Max(0f, -below.linearVelocity.y) * dt : 0f;
				allowed = Mathf.Min(allowed, CastHits[i].distance + belowFall);
			}

			if (allowed > 0.005f)
			{
				_fallSpeed = allowed / dt;
				// Makes up for gravity and damping, so the physics step ends exactly at -_fallSpeed.
				float vy = -_fallSpeed * (1f + dt * rb2d.linearDamping) - Physics2D.gravity.y * rb2d.gravityScale * dt;
				rb2d.linearVelocity = new Vector2(rb2d.linearVelocity.x, vy);
			}
			else _fallSpeed = 0f; // resting: normal physics takes over, nothing pushes it down
		}
		else _fallSpeed = 0f;
	}

	private const float FallAccel      = 8f;   // soft start, gentle build-up
	private const float MaxFallSpeed   = 12f;  // faster than a gliding chicken, never through a block
	private const float FallStartSpeed = 0.5f; // under this it counts as resting (contact jitter)
	private float _fallSpeed;

	/// <summary>A kick slides the piece (and its chain) a short way: the same rules as pushing (GDD).</summary>
	private bool OnKicked(Vector2 impulse)
	{
		if (!IsPlacedPiece) return false;
		if (impulse.x == 0f) return true;

		PushGroup(this, Mathf.Sign(impulse.x), kickSlideSpeed * ProgressionManager.Get(ProgressionVar.Push), kickSlideSeconds, kick: true);
		return true;
	}

	protected virtual void Awake()
	{
		foreach (var animator in animators)
		{
			_overlapChecks.Add(animator.GetComponent<BlockOverlapCheck>());

			var damageable = animator.GetComponent<BlockDamageable>();
			if (damageable != null)
				_damageables.Add(damageable);
		}

		_aliveChildCount = _damageables.Count;
		_life            = pieceLife;

		if (TryGetComponent(out KickResponse kick))
			kick.KickOverride = OnKicked;
	}

	/// <summary>
	/// A hit on the piece, from any of its blocks. Kick = 1; bomb, anvil and
	/// super kick pass a huge amount and break it whole.
	/// </summary>
	public void TakeHit(int amount, PlayerController attacker)
	{
		if (amount <= 0 || _life <= 0 || !gameObject.activeInHierarchy) return;

		// The preview in someone's hand is not in play yet: kicks, headbutts,
		// blasts or the anvil going through it must not wear it down (bug, nov
		// 2026: a piece broken in hand was then placed while inactive).
		if (holding) return;

		_life = amount >= _life ? 0 : _life - amount;

		if (_life <= 0)
		{
			Break();
			return;
		}

		// One visual state per hit taken (tint until Arte delivers cracks).
		float t = 1f - (float)_life / pieceLife;
		Color tint = Color.Lerp(Color.white, damagedColor, t);
		foreach (BlockDamageable block in _damageables)
			if (block != null) block.SetTint(tint);
	}

	/// <summary>Breaks the whole piece at once: every block leaves, then the piece returns to the pool.</summary>
	public void Break()
	{
		_life = 0;
		foreach (BlockDamageable block in _damageables)
			if (block != null) block.RemoveFromPlay();
	}

	protected override void OnDisable()
	{
		base.OnDisable();

		// Reset alive counter so the block is fully usable when retrieved from the pool.
		// Each BlockDamageable resets itself via its own OnDisable.
		_aliveChildCount = _damageables.Count;
		_life            = pieceLife;

		// Back to the pool: free to fall and be held again, no push pending.
		_rightUntil = _leftUntil = _followUntil = 0f;
		_kickEnd    = _hopEnd = _fallSpeed = 0f;
		_carrier    = null;
		_realizedAt = float.NegativeInfinity;
		_xFree = false;
		if (rb2d != null) rb2d.constraints = RigidbodyConstraints2D.FreezeRotation;

		foreach (Animator anim in animators)
		{
			anim.enabled = false;
		}
	}

	/// <summary>
	/// Called by a child <see cref="BlockDamageable"/> when it reaches 0 HP.
	/// When all children are dead the block deactivates itself and returns to the pool.
	/// </summary>
	public void OnChildBlockDied()
	{
		_aliveChildCount--;

		if (_aliveChildCount <= 0)
			gameObject.SetActive(false);
	}

	/// <summary>
	/// Swaps every sub-block to the owner's block sprite (paja con plumas de su color).
	/// Null keeps the prefab's sprite. Pooled blocks are shared between players,
	/// so this runs every time a player takes one from the pool.
	/// </summary>
	public void SetBlockSprite(Sprite sprite)
	{
		if (sprite == null) return;

		foreach (SpriteRenderer rend in spriteRenderers)
		{
			rend.sprite = sprite;
		}
	}

	// Placement sound is handled per sub-block inside AnimateAppearRoutine.
	protected override void OnPlaceSfx() { }

    public override void AnimateAppear()
	{
		if (!gameObject.activeInHierarchy) return; // never place a piece that is no longer in play

		Color alphaZero =  new Color (1f, 1f, 1f, 0f);
		foreach (SpriteRenderer rend in spriteRenderers)
		{
			rend.color = alphaZero;
		}
		StartCoroutine(AnimateAppearRoutine(0.1f));
	}
	protected IEnumerator AnimateAppearRoutine(float waitTime)
	{
		bool checkOverlap = !PlacementChecked;
		PlacementChecked = false; // pooled pieces must not carry it to their next placing

		int noteIndex = 0;
		for (int i = 0; i < animators.Count; i++)
		{
			var overlapCheck = _overlapChecks[i];
			if (checkOverlap && overlapCheck.OverlapCheck(overlapCheck.DisableBlock))
				continue;

			var animator = animators[i];
			animator.enabled = true;
			animator.SetTrigger("appear");

			// Sólo dice qué celda de la pieza es (0, 1, 2…); la escala que suena
			// la decide Audio en FMOD con ese dato.
			SimEvents.Raise(SimEvent.BlockPlaced, animator.transform.position, this, noteIndex);
			noteIndex++;

			yield return new WaitForSeconds(waitTime);
		}

		if (checkOverlap)
			foreach (var overlapCheck in _overlapChecks)
				overlapCheck.OverlapCheck(overlapCheck.DisableBlock);

		// Performance (oct 2026): after "appear" the controller sits forever in
		// an empty idle loop, and an enabled Animator is evaluated every frame
		// anyway — 4 per piece, so a tall tower spent a big slice of the frame
		// animating nothing. Switch them off once the last one has settled; a
		// disabled Animator leaves the sprites exactly as they were.
		yield return new WaitForSeconds(AppearSettleSeconds);

		foreach (Animator animator in animators)
			animator.enabled = false;
	}

	// block_orange_appear lasts 0.42 s, plus room for the transition into idle.
	private const float AppearSettleSeconds = 0.6f;
}