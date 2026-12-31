using System;
using UnityEngine;

/// <summary>
/// Handles all physics-based movement for the player.
/// Consumes an InputPayload each tick and produces a StatePayload.
/// Has no knowledge of game state, blocks, UI, or networking.
///
/// Simulation vs presentation: everything that decides gameplay runs in the
/// fixed tick (FixedUpdate) and reads the Rigidbody2D, never the Transform.
/// The Transform is the drawn position: the body interpolates it between the
/// last two ticks, so motion is smooth at any display refresh rate (60 Hz TVs,
/// 144 Hz laptops) and the jump is identical on all of them. With Fusion 2 the
/// tick becomes FixedUpdateNetwork() and its Render() takes over the drawing.
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
public sealed class PlayerMovement : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [SerializeField] private PlatformerValuesSO valuesSO;

    [Header("Ground Detection")]
    [SerializeField] private float raycastDistance = 0.55f;
    [SerializeField] private float checkSpacing    = 0.2f;
    [SerializeField] private float spacingY        = 0.2f;
    [SerializeField] private float headCheckOffset = 0.2f;
    [SerializeField] private LayerMask groundLayer;

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>State snapshot after the last ProcessInput call.</summary>
    public StatePayload CurrentState { get; private set; }

    public bool  IsGrounded => _isGrounded;
    public bool  IsFalling  => _currentVelocity.y < 0f && !_isGrounded;
    public float VelocityY  => _currentVelocity.y;
    public float SpeedX     => Mathf.Abs(_currentVelocity.x);

    /// <summary>Fired when grounded state changes. bool = isGrounded.</summary>
    public event Action<bool> OnGroundedChanged;

    /// <summary>Fired once when a jump is successfully executed.</summary>
    public event Action OnJumped;

    /// <summary>Fired when glide state changes. bool = isGliding.</summary>
    public event Action<bool> OnGlideStateChanged;

    // ── Item state hooks ──────────────────────────────────────────────────────
    // Written only by PlayerItemState subclasses; every state must restore its
    // hook to the default on end so effects never leak across rounds.

    /// <summary>Lateral speed multiplier (papa caliente). 1 = normal.</summary>
    public float SpeedMultiplier { get; set; } = 1f;

    /// <summary>Slows down while charging the super kick. Apart from SpeedMultiplier, so it adds to the potato's. 1 = normal.</summary>
    public float ChargeSpeedMultiplier { get; set; } = 1f;

    /// <summary>Initial jump velocity multiplier (pollo metálico). 1 = normal.</summary>
    public float JumpMultiplier { get; set; } = 1f;

    /// <summary>Gravity multiplier (pollo metálico). 1 = normal.</summary>
    public float GravityMultiplier { get; set; } = 1f;

    /// <summary>Extra gravity applied only while falling (pollo metálico: mismo
    /// salto, caída más pesada). 1 = normal.</summary>
    public float FallGravityMultiplier { get; set; } = 1f;

    /// <summary>While false, holding jump no longer glides (pollo metálico).</summary>
    public bool GlideEnabled { get; set; } = true;

    /// <summary>
    /// States that forbid gliding for a while (stun: "no puede planear mientras
    /// siga aturdido"). A counter so two states never re-enable each other.
    /// </summary>
    public int GlideLocks { get; set; }

    /// <summary>Glide speed multiplier (pollo metálico: the metal weighs, the wings brake less).</summary>
    public float GlideSpeedMultiplier { get; set; } = 1f;

    /// <summary>
    /// Grounded only on other chickens (no block or floor under the feet).
    /// POW does not count a rival's head as ground (GDD).
    /// </summary>
    public bool IsOnPlayer { get; private set; }

    /// <summary>Air jumps left (doble salto). Consumed by HandleJump when airborne past coyote.</summary>
    public int AirJumpsRemaining { get; set; }

    /// <summary>Air jump height relative to the first jump (doble salto). 1 = same.</summary>
    public float AirJumpMultiplier { get; set; } = 1f;

    /// <summary>While true the body is frozen in place: no input velocity, no gravity (moco).</summary>
    public bool HoldPosition { get; set; }

    // ── Private state ─────────────────────────────────────────────────────────

    // Blocks a second ground jump right after takeoff, while the ground rays
    // still touch the floor.
    private const float JumpLockSeconds = 0.5f;

    private Rigidbody2D          _rb;
    private CapsuleCollider2D    _capsule;
    private BoxCollider2D        _body;
    private const float BodyCornerRadius = 0.12f;
    private int                  _solidMask;     // groundLayer without chickens (corner correction)
    private float                _descentTime;   // seconds falling this time (glide entry delay)
    private Rigidbody2D          _groundBody;    // what the feet stand on (a pushed piece carries the chicken)
    private float                _groundCarryX;  // Prototipo: velocidad lateral del último suelo pisado, para llevársela al saltar
    private readonly RaycastHit2D[] _castHits    = new RaycastHit2D[4];
    private readonly Collider2D[]   _overlapHits = new Collider2D[4];
    private readonly ContactPoint2D[] _contacts  = new ContactPoint2D[8];
    private PlayerAnimController _animController;

    private Vector2 _currentVelocity;
    private float   _velocitySmoothing;
    private int     _smoothMode;       // braking / starting on the ground / starting in the air

    // Being hit is kept apart from walking (Mateo, dic 2026): _knockX dies out on
    // its own (drag), adds to what the player presses and never stops dead.
    private float   _knockX;
    private float   _controlLockTimer; // an instant without lateral control after the hit
    private bool    _launched;         // the rise of a hit does not use the jump cut
    private bool    _freshImpulse;     // hit after the last tick: the physics does not know yet
    private float   _pushCap, _pushCapUntil = -1f;
    private const float KnockDragAir = 3.5f, KnockDragGround = 12f, KnockControlLock = 0.1f, MaxLaunchSpeed = 20f;

    /// <summary>Pushing another chicken it goes no faster than this (as slow as pushing a piece). Renewed every tick.</summary>
    public void CapPushSpeed(float cap)
    {
        _pushCap      = cap;
        _pushCapUntil = Time.fixedTime + Time.fixedDeltaTime * 1.5f;
    }

    // The push of a hit ends against whatever stops it sideways (wall, piece).
    private readonly ContactPoint2D[] _knockContacts = new ContactPoint2D[8];
    private void OnCollisionStay2D(Collision2D collision)
    {
        if (_knockX == 0f) return;
        int n = collision.GetContacts(_knockContacts);
        for (int i = 0; i < n; i++)
            if (_knockContacts[i].normal.x * Mathf.Sign(_knockX) < -0.7f) { _currentVelocity.x -= _knockX; _knockX = 0f; return; }
    }

    // Input arrives every frame; the tick reads the latest one. A press is
    // latched until a tick consumes it, so it is never lost on high refresh
    // rates (frames with no tick) nor applied twice on low ones (several ticks
    // in one frame).
    private InputPayload _input;
    private bool         _jumpPressedLatched;

    private bool _isGrounded;
    private bool _wasGrounded;

    // Presentation only (animator + landing sound). Gameplay keeps _isGrounded as is.
    private float _airTime;           // seconds since the feet last touched ground
    private bool  _airByJump;         // left the ground by jumping (shows at once)
    private bool  _shownGrounded;     // false: the first grounded tick tells the animator

    /// <summary>
    /// Walking over a gap narrower than the chicken, the feet lose the ground
    /// for a few ticks until the body rests on both corners. Shorter airtimes
    /// than this do not switch the animation to falling nor play the landing.
    /// </summary>
    private const float AirShowDelay = 0.1f;
    private bool _isPlayerOnHead;
    private bool _isHoldingJump;
    private bool _isGliding;

    private float _coyoteTimer;

    // Prototipo: al salir del borde flota a su altura solo estos segundos y luego cae; el resto
    // del coyote time (PlatformerValuesSO) todavía puede saltar. Antes flotaba todo el coyote time. 0 = cae al instante.
    public const float EdgeHang = 0.05f;
    private bool _coyoteHanging;
    private float _jumpBufferTimer;
    private float _jumpLockTimer;

    private float _calculatedGravity;
    private float _calculatedInitialJumpVelocity;

    // Set by Teleport: interpolation is off until the next tick so the body
    // jumps instead of sliding from where it was.
    private bool _restoreInterpolation;

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    private void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _capsule   = GetComponent<CapsuleCollider2D>();

        // Flat feet and head (Mateo, dic 2026): the round base of the capsule rolled off the
        // corner of the blocks. The body is a rectangle of the same size with rounded corners:
        // it holds on an edge, another chicken can stand on its head and the corners still
        // slide when they brush something. The capsule stays, switched off, as its measurements.
        if (_capsule != null)
        {
            _body = gameObject.AddComponent<BoxCollider2D>();
            _body.edgeRadius     = BodyCornerRadius;
            _body.size           = _capsule.size - Vector2.one * (2f * BodyCornerRadius);
            _body.offset         = _capsule.offset;
            _body.sharedMaterial = _capsule.sharedMaterial;
            _body.includeLayers  = _capsule.includeLayers;
            _body.excludeLayers  = _capsule.excludeLayers;
            _capsule.enabled     = false;
        }
        _solidMask = groundLayer.value & ~(1 << LayerMask.NameToLayer("Player"));

        _rb.gravityScale   = 0f;
        _rb.freezeRotation = true;
        _rb.interpolation  = RigidbodyInterpolation2D.Interpolate;

        CalculateJumpValues();
    }

    private void OnDisable()
    {
        _input              = default;
        _jumpPressedLatched = false;
    }

    /// <summary>
    /// Injects the PlayerAnimController reference from PlayerController.
    /// Called before any Update runs.
    /// </summary>
    public void SetAnimController(PlayerAnimController animController)
    {
        _animController = animController;
    }

    /// <summary>The simulation tick. All movement decisions happen here.</summary>
    private void FixedUpdate()
    {
        if (valuesSO == null) return;

        if (_restoreInterpolation)
        {
            _rb.interpolation     = RigidbodyInterpolation2D.Interpolate;
            _restoreInterpolation = false;
        }

        float dt = Time.fixedDeltaTime;

        UpdateTimers(dt);
        CheckGround();

        // If the physics held the fall (caught on a corner, resting where the rays do not
        // reach), the fall speed does not keep building up underneath: it takes the real one.
        // Otherwise the chicken hung there and then dropped at full speed. Not with a hit the
        // physics has not seen yet, only in the air and never upwards.
        if (!_freshImpulse && !_isGrounded && _currentVelocity.y < 0f && _rb.linearVelocity.y > _currentVelocity.y + 0.5f)
            _currentVelocity.y = Mathf.Min(_rb.linearVelocity.y, 0f);
        _freshImpulse = false;

        _isHoldingJump = _input.jumpHeld;

        if (HoldPosition)
        {
            _currentVelocity   = Vector2.zero;
            _velocitySmoothing = 0f;
            _knockX            = 0f;
        }
        else
        {
            HandleHorizontalMovement(_input.moveDirection, dt);
            HandleJump(_jumpPressedLatched);
        }
        _jumpPressedLatched = false;

        // Gravity always applies, regardless of game state.
        HandleGravity(dt);
        NotifyGroundedChange();
        UpdateShownGrounded(dt);
        _animController?.SetVelocityY(_currentVelocity.y);

        if (_launched && (_currentVelocity.y <= 0f || _isGrounded)) _launched = false;
        // Thrown by a hit: not held to the jump's limit, but to a safety one in case forces add up.
        _currentVelocity.y = Mathf.Min(_currentVelocity.y, _launched ? MaxLaunchSpeed : valuesSO.maxJumpSpeed);
        ApplyCornerCorrection(dt);
        ApplyLedgeCorrection(dt);
        HeadbuttPieces(); // después de las correcciones: esquivar la esquina no daña
        ApplyCeilingCut();
        ApplyVelocityToRigidbody();

        CurrentState = new StatePayload
        {
            position   = _rb.position,
            velocity   = _currentVelocity,
            isGrounded = _isGrounded,
        };
    }

    // ── Public methods ────────────────────────────────────────────────────────

    /// <summary>
    /// Main entry point. Called by PlayerController every Update with the
    /// current frame's InputPayload. Only stores it: the next tick applies it.
    /// </summary>
    public void ProcessInput(InputPayload input)
    {
        _input = input;
        if (input.jumpPressed) _jumpPressedLatched = true;
    }

    /// <summary>
    /// Applies an external velocity impulse (kick, explosion, spring, etc.).
    /// </summary>
    public void AddImpulse(Vector2 impulse, bool resetSpeed = false)
    {
        if (resetSpeed) { _currentVelocity = Vector2.zero; _knockX = 0f; }

        _currentVelocity += impulse;
        _knockX          += impulse.x;
        _launched         = impulse.y > 0f;
        _freshImpulse     = true;
        _controlLockTimer = KnockControlLock;
        _isGrounded       = false;
        _coyoteTimer      = 0f;
    }

    /// <summary>
    /// Kills lateral momentum without touching the fall. Used by the stun: a
    /// player who only has input locked keeps sliding by deceleration, which
    /// reads as skidding rather than as being dazed.
    /// </summary>
    public void StopHorizontal()
    {
        _currentVelocity.x = 0f;
        _velocitySmoothing = 0f;
        _knockX            = 0f;
    }

    /// <summary>
    /// Instantly moves the body (teleport item, spawn, death zone). Clears
    /// velocity and airborne timers. Any instant reposition of the chicken must
    /// go through here: writing transform.position directly is overwritten by
    /// interpolation, or slides the chicken across the screen.
    /// </summary>
    public void Teleport(Vector2 position)
    {
        _rb.interpolation     = RigidbodyInterpolation2D.None;
        _rb.position          = position;
        transform.position    = position;
        _restoreInterpolation = true;

        _currentVelocity   = Vector2.zero;
        _velocitySmoothing = 0f;
        _knockX            = 0f;
        _launched          = false;
        _isGrounded        = false;
        _coyoteTimer       = 0f;
    }

    /// <summary>Recalculates gravity and jump velocity from the ScriptableObject values.</summary>
    public void CalculateJumpValues()
    {
        if (valuesSO == null) return;

        _calculatedGravity             = 2f * valuesSO.peakHeight / -(valuesSO.timeToPeak * valuesSO.timeToPeak);
        _calculatedInitialJumpVelocity = -_calculatedGravity * valuesSO.timeToPeak;
    }

    // ── Movement ──────────────────────────────────────────────────────────────

    private void HandleHorizontalMovement(float moveDirection, float dt)
    {
        // Lateral speed is one of the seven progression variables. The jump is
        // deliberately left untouched (doc §4.3), so only the arc width changes.
        float targetSpeed = moveDirection * valuesSO.maxSpeed * ProgressionManager.Get(ProgressionVar.LateralSpeed) * SpeedMultiplier * ChargeSpeedMultiplier;

        // An instant without lateral control after a hit, so it is felt.
        if (_controlLockTimer > 0f) { _controlLockTimer -= dt; moveDirection = 0f; targetSpeed = 0f; }

        if (moveDirection != 0f)
            transform.localScale = new Vector3(Mathf.Sign(moveDirection), 1f, 1f);

        // Walking is worked out without the push of a hit, which is added at the end.
        float moveX = _currentVelocity.x - _knockX;

        // Turning round or going faster than asked uses the brake; only gaining speed uses the start.
        bool braking = Mathf.Abs(targetSpeed) < 0.01f
                    || Mathf.Sign(targetSpeed) != Mathf.Sign(moveX) && Mathf.Abs(moveX) > 0.01f
                    || Mathf.Abs(targetSpeed) < Mathf.Abs(moveX);
        bool accelGrounded = !braking && _isGrounded;
        // Changing mode, the smoothing does not carry its own inertia over.
        int mode = braking ? 0 : accelGrounded ? 1 : 2;
        if (mode != _smoothMode) { _velocitySmoothing = 0f; _smoothMode = mode; }

        float smoothTime = braking
            ? valuesSO.decelerationTime
            : (accelGrounded ? valuesSO.accelerationTime : valuesSO.airAccelerationTime);

        moveX = Mathf.SmoothDamp(moveX, targetSpeed, ref _velocitySmoothing, smoothTime, Mathf.Infinity, dt);
        if (Time.fixedTime <= _pushCapUntil) moveX = Mathf.Clamp(moveX, -_pushCap, _pushCap);

        // Little drag in the air (a long arc), a lot when sliding along the ground.
        _knockX *= Mathf.Exp(-(_isGrounded ? KnockDragGround : KnockDragAir) * dt);
        if (Mathf.Abs(_knockX) < 0.1f) _knockX = 0f;

        _currentVelocity.x = moveX + _knockX;

        _animController?.SetSpeed(Mathf.Abs(_currentVelocity.x));
    }

    private void HandleJump(bool jumpPressed)
    {
        if (jumpPressed)
            _jumpBufferTimer = valuesSO.jumpBufferTime;

        bool canJump = _jumpBufferTimer > 0f
                    && _coyoteTimer     > 0f
                    && !_isPlayerOnHead
                    && _jumpLockTimer  <= 0f;

        // Air jump (doble salto item): a fresh press while airborne, past coyote.
        // Ignores the jump lock on purpose — it only guards the ground jump, and
        // would otherwise block a double jump within 0.5 s of takeoff.
        bool canAirJump = !canJump
                       && _jumpBufferTimer   > 0f
                       && !_isGrounded
                       && _coyoteTimer      <= 0f
                       && AirJumpsRemaining  > 0
                       && !_isPlayerOnHead;

        if (!canJump && !canAirJump) return;

        float multiplier = JumpMultiplier * (canAirJump ? AirJumpMultiplier : 1f);

        _currentVelocity.y = _calculatedInitialJumpVelocity * multiplier;
        _isGrounded        = false;
        _jumpBufferTimer   = 0f;
        _coyoteTimer       = 0f;

        if (canAirJump)
        {
            AirJumpsRemaining--;
        }
        else
        {
            _jumpLockTimer = JumpLockSeconds;

            // Prototipo: al saltar de una pieza empujada se lleva su velocidad. Va por _knockX, que se
            // suma a lo que pulsa el jugador y se apaga solo en el aire; antes se perdía al despegar.
            _knockX            += _groundCarryX;
            _currentVelocity.x += _groundCarryX;
        }

        SimEvents.Raise(SimEvent.PlayerJumped, _rb.position, this);
        _airByJump = true;
        ShowGrounded(false);
        OnJumped?.Invoke();
    }

    // A jump, a hit or a teleport set _coyoteTimer to 0 and end it.
    private bool HangsInCoyote => _coyoteHanging && !_isGrounded && _coyoteTimer > Mathf.Max(0f, valuesSO.coyoteTime - EdgeHang);

    private void HandleGravity(float dt)
    {
        if (HoldPosition)
        {
            _currentVelocity.y = 0f;
            return;
        }

        if (_isGrounded)
        {
            if (_currentVelocity.y <= 0f)
                _currentVelocity.y = -0.1f;
            return;
        }

        if (HangsInCoyote)
        {
            _currentVelocity.y = 0f;
            return;
        }

        float gravity = _calculatedGravity * GravityMultiplier;

        // Falling can be heavier than rising (pollo metálico: no recorta el salto,
        // solo hace la caída más rápida). Se decide antes de integrar para que
        // todo el tick de descenso use la misma gravedad.
        if (_currentVelocity.y < 0f)
            gravity *= FallGravityMultiplier;

        _currentVelocity.y += gravity * dt;

        _descentTime = _currentVelocity.y < 0f ? _descentTime + dt : 0f;

        if (_currentVelocity.y < 0f)
        {
            bool  isGliding       = _isHoldingJump && GlideEnabled && GlideLocks <= 0
                                 && _descentTime >= valuesSO.glideEntryDelay;
            float glideMultiplier = isGliding ? valuesSO.glideResistance : 0f;
            // El tope de caída también escala con el peso: si no, un pollo pesado
            // solo llegaría antes al mismo límite en vez de caer más rápido.
            float fallLimit       = isGliding ? -4f : -25f * FallGravityMultiplier;

            if (isGliding != _isGliding)
            {
                _isGliding = isGliding;
                OnGlideStateChanged?.Invoke(_isGliding);
                SimEvents.Raise(_isGliding ? SimEvent.PlayerGlideStarted : SimEvent.PlayerGlideEnded, _rb.position, this);
            }

            _animController?.SetGliding(isGliding);

            if (isGliding)
            {
                // GDD: a fixed glide speed. The fall brakes at once (no slow
                // ease into it) and then holds; heavier states glide faster.
                float target = -valuesSO.glideFallSpeed * GlideSpeedMultiplier;
                _currentVelocity.y = Mathf.Max(_currentVelocity.y, target);
                _currentVelocity.y = Mathf.MoveTowards(_currentVelocity.y, target, Mathf.Abs(gravity) * dt);
            }
            else
            {
                float nextY = _currentVelocity.y
                            + gravity * (valuesSO.fallMultiplier - 1f - glideMultiplier) * dt;

                _currentVelocity.y = Mathf.Clamp(nextY, fallLimit, 50f);
            }
        }
        else if (_currentVelocity.y > 0f && !_isHoldingJump && !_launched)
        {
            _currentVelocity.y += gravity * (valuesSO.lowJumpMultiplier - 1f) * dt;
        }
    }

    private void ApplyVelocityToRigidbody()
    {
        // GDD (empujar): a chicken standing on a piece that is being pushed
        // travels with it. Not on another chicken (that one never drags you).
        Vector2 velocity = _currentVelocity;
        if (_isGrounded && _groundBody != null)
            velocity.x += _groundBody.linearVelocity.x;

        _rb.linearVelocity = velocity;
    }

    private static Rigidbody2D PickGroundBody(Collider2D col)
    {
        if (col == null || IsPlayerCollider(col)) return null;
        Rigidbody2D body = col.attachedRigidbody;
        return body != null && body.bodyType == RigidbodyType2D.Dynamic ? body : null;
    }

    // ── Corner correction ─────────────────────────────────────────────────────

    /// <summary>
    /// GDD (colisionar): rising into the corner of a block, the chicken is
    /// slid sideways just enough to pass instead of bonking. Only when the way
    /// straight up is blocked and a small side step clears it; the smaller
    /// step wins. Chickens are not corners (they are excluded from the mask).
    /// </summary>
    private void ApplyCornerCorrection(float dt)
    {
        if (_capsule == null || _currentVelocity.y <= 0f || valuesSO.cornerCorrection <= 0f) return;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(_solidMask);

        Vector2 centre   = _rb.position + _capsule.offset;
        Vector2 size     = _capsule.size - new Vector2(0.02f, 0f); // a wall it is touching is not a corner
        float   distance = _currentVelocity.y * dt + 0.02f;

        if (!BodyBlocked(centre, size, filter, distance)) return;

        const float step = 0.02f;
        for (float shift = step; shift <= valuesSO.cornerCorrection + 0.0001f; shift += step)
        {
            foreach (float side in new[] { -1f, 1f })
            {
                Vector2 moved = centre + new Vector2(side * shift, 0f);
                if (Physics2D.OverlapBox(moved, size, 0f, filter, _overlapHits) > 0) continue;
                if (BodyBlocked(moved, size, filter, distance)) continue;

                _rb.position += new Vector2(side * shift, 0f);
                // Prototipo: si venía andando hacia el bloque, ese impulso lo metía otra vez debajo en el mismo tick.
                if (_currentVelocity.x * side < 0f && !_launched) StopHorizontal();
                return;
            }
        }
    }

    /// <summary>
    /// Prototipo: la misma ayuda con los pies. Cayendo (o en lo más alto del salto) hacia una
    /// plataforma, si faltó muy poco para llegar al borde, sube justo encima. Solo si el jugador
    /// va hacia ella y arriba hay sitio para el cuerpo entero.
    /// </summary>
    private void ApplyLedgeCorrection(float dt)
    {
        float dir = Mathf.Sign(_input.moveDirection);
        if (_capsule == null || valuesSO.ledgeCorrection <= 0f || HoldPosition || _isGrounded) return;
        if (_input.moveDirection == 0f || _currentVelocity.y > 0f || _currentVelocity.x * dir <= 0f) return;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(_solidMask);

        Vector2 centre = _rb.position + _capsule.offset;
        Vector2 size   = _capsule.size - new Vector2(0.02f, 0f);
        Vector2 ahead  = new(dir * Mathf.Max(0.05f, Mathf.Abs(_currentVelocity.x) * dt), 0f); // donde estará en este tick

        if (Physics2D.OverlapBox(centre + ahead, size, 0f, filter, _overlapHits) == 0) return;

        const float step = 0.02f;
        for (float rise = step; rise <= valuesSO.ledgeCorrection + 0.0001f; rise += step)
        {
            Vector2 up = new(0f, rise);
            if (Physics2D.OverlapBox(centre + up, size, 0f, filter, _overlapHits) > 0) return; // techo
            if (Physics2D.OverlapBox(centre + up + ahead, size, 0f, filter, _overlapHits) > 0) continue;

            _rb.position      += up;
            _currentVelocity.y = 0f;
            return;
        }
    }

    /// <summary>
    /// Prototipo: cabezazo. Subiendo (salto propio, patada, llanta...), darle a una pieza con la cabeza le
    /// quita 1 vida, como una patada, y ahí se acaba la subida: un golpe por subida. Si toca dos piezas a la
    /// vez, daña las dos. Cayendo o quieto no daña, tampoco si le cae una pieza encima.
    /// Los huevos siguen en HeadCollider, que antes también dañaba piezas con solo rozarlas.
    /// </summary>
    private void HeadbuttPieces()
    {
        if (_capsule == null || _currentVelocity.y <= 0f) return;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(_solidMask);

        // Franja fina en lo alto de la cabeza, algo más estrecha que el cuerpo: lo que roza de lado no cuenta.
        Vector2 size   = new Vector2(_capsule.size.x - 0.1f, 0.2f);
        Vector2 centre = _rb.position + _capsule.offset + Vector2.up * (_capsule.size.y * 0.5f - 0.1f);
        int n = Physics2D.BoxCast(centre, size, 0f, Vector2.up, filter, _castHits, HeadReach);

        PlayerController self = GetComponent<PlayerController>();
        var hit = new System.Collections.Generic.HashSet<UnityEngine.Object>(); // la vida es de la pieza: un golpe por pieza, no por bloque
        for (int i = 0; i < n; i++)
        {
            if (!_castHits[i].collider.TryGetComponent(out BlockDamageable block)) continue;
            if (hit.Add(block.Piece != null ? block.Piece : (UnityEngine.Object)block)) block.TakeDamage(1, self);
        }
        if (hit.Count > 0) _currentVelocity.y = 0f;
    }

    private const float HeadReach = 0.05f;

    /// <summary>
    /// Head against a block the corner correction could not clear: the rise
    /// ends there. Before, the jump speed was re-applied every tick, so the
    /// chicken stayed glued under the block (up to ~0.4 s with the jump held)
    /// and pushed the piece up, then dropped (dic 2026, "pollos atrapados").
    /// Only on real contact, so the chicken still reaches the block and never
    /// stops short of it.
    /// </summary>
    private void ApplyCeilingCut()
    {
        if (_capsule == null || _currentVelocity.y <= 0f) return;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(_solidMask);

        // Only the flat of the head: its round corners slide past a block's corner or a wall on their own.
        Vector2 head = _capsule.size - new Vector2(HeadCornerSlack * 2f, 0f);
        if (BodyBlocked(_rb.position + _capsule.offset, head, filter, CeilingSkin))
            _currentVelocity.y = 0f;
    }

    /// <summary>How close the head must be to a block to count as touching it.</summary>
    private const float CeilingSkin = 0.02f;

    /// <summary>How much of each side of the head a block may cover without counting as a ceiling.</summary>
    private const float HeadCornerSlack = 0.04f;

    /// <summary>
    /// Something right above. Only the top half of the body looks: stuck in a
    /// narrow gap, the pieces at its feet counted as a ceiling and it could
    /// not jump out.
    /// </summary>
    private bool BodyBlocked(Vector2 centre, Vector2 size, ContactFilter2D filter, float distance) =>
        Physics2D.BoxCast(centre + new Vector2(0f, size.y * 0.25f), new Vector2(size.x, size.y * 0.5f), 0f, Vector2.up, filter, _castHits, distance) > 0;

    // ── Ground detection ──────────────────────────────────────────────────────

    private void CheckGround()
    {
        // The body, not the Transform: the Transform is the interpolated
        // (drawn) position and lags up to one tick behind.
        Vector2 pos = _rb.position;

        // Flat feet: the three rays start at the same height and span the whole body.
        // Closer together, a chicken standing on the tip of its foot did not know it was on ground.
        float feet = _body != null ? _body.size.x * 0.5f + _body.edgeRadius - 0.04f : checkSpacing;
        float mid  = _body != null ? 0f : 0.07f;

        Collider2D footL = RaycastNonTrigger(new Vector2(pos.x - feet, pos.y - spacingY), Vector2.down);
        Collider2D footC = RaycastNonTrigger(new Vector2(pos.x, pos.y - spacingY - mid), Vector2.down);
        Collider2D footR = RaycastNonTrigger(new Vector2(pos.x + feet, pos.y - spacingY), Vector2.down);

        bool wasGrounded = _isGrounded;
        _isGrounded = footL != null || footC != null || footR != null || IsWedged();
        if (!wasGrounded && _isGrounded) MetalLandingDamage(footL, footC, footR);
        // Only if it walked off: with the floor taken from under it, it falls as always.
        if (wasGrounded && !_isGrounded)
            _coyoteHanging = _currentVelocity.y <= 0f && Mathf.Abs(_currentVelocity.x - _knockX) > 1f;
        _groundBody = PickGroundBody(footC) ?? PickGroundBody(footL) ?? PickGroundBody(footR);
        if (_isGrounded) _groundCarryX = _groundBody != null ? _groundBody.linearVelocity.x : 0f;
        // Needs a foot ray on a chicken: wedged between pieces hits no ray at all.
        IsOnPlayer  = (footL != null || footC != null || footR != null)
                   && (footL == null || IsPlayerCollider(footL))
                   && (footC == null || IsPlayerCollider(footC))
                   && (footR == null || IsPlayerCollider(footR));

        RaycastHit2D headL = Physics2D.Raycast(new Vector2(pos.x - checkSpacing, pos.y + headCheckOffset),         Vector2.up, raycastDistance, groundLayer);
        RaycastHit2D headC = Physics2D.Raycast(new Vector2(pos.x,                pos.y + headCheckOffset + 0.07f), Vector2.up, raycastDistance, groundLayer);
        RaycastHit2D headR = Physics2D.Raycast(new Vector2(pos.x + checkSpacing, pos.y + headCheckOffset),         Vector2.up, raycastDistance, groundLayer);

        _isPlayerOnHead = IsPlayerCollider(headL.collider)
                       || IsPlayerCollider(headC.collider)
                       || IsPlayerCollider(headR.collider);
    }

    /// <summary>
    /// Dropped into a gap narrower than the chicken, the round of its feet rests
    /// on the two inner corners and every foot ray points into the gap: it was
    /// "falling" forever, could not jump (no ground) and the fall speed pinned
    /// it in place (dic 2026, reporte de Ana). Wedged = a corner under the
    /// round bottom and a solid on the other side (corner or wall), so it
    /// counts as standing and can jump or walk out. A single ledge corner with
    /// nothing on the other side stays as before: it slides off.
    /// </summary>
    private bool IsWedged()
    {
        if (_capsule == null) return false;

        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(groundLayer);
        int count = _rb.GetContacts(filter, _contacts);
        if (count < 2) return false;

        // Below this the body is round (the corners of the flat feet).
        float round      = _body != null ? _body.edgeRadius : _capsule.size.x * 0.5f;
        float arcCentreY = _rb.position.y + _capsule.offset.y - _capsule.size.y * 0.5f + round;

        // A corner under the round bottom pushes the chicken sideways (and up);
        // it is wedged when something on the other side stops that: another
        // corner, or a flat wall (a column next to a lower block, dic 2026).
        bool cornerPushesRight = false, cornerPushesLeft = false;
        bool blockedRight      = false, blockedLeft      = false;
        for (int i = 0; i < count; i++)
        {
            ContactPoint2D c = _contacts[i];
            if (c.normal.y < -WedgeMinNormalY) continue; // a ceiling holds nothing up

            bool underArc = c.point.y < arcCentreY && c.normal.y > WedgeMinNormalY;
            if (c.normal.x > 0f)
            {
                blockedLeft = true;                       // pushed right: the solid is on the left
                if (underArc) cornerPushesRight = true;
            }
            else if (c.normal.x < 0f)
            {
                blockedRight = true;
                if (underArc) cornerPushesLeft = true;
            }
        }
        return (cornerPushesRight && blockedRight) || (cornerPushesLeft && blockedLeft);
    }

    /// <summary>Contacts flatter than this are walls, not a corner holding the chicken up.</summary>
    private const float WedgeMinNormalY = 0.05f;

    // A metal chicken landing on a piece takes one life from it (one per piece and landing),
    // from any height. The minimum only leaves out the tiny hops physics gives when pushing.
    private const float MetalLandingMinSpeed = 1.5f;
    private void MetalLandingDamage(params Collider2D[] feet)
    {
        if (-_currentVelocity.y < MetalLandingMinSpeed) return;
        if (_isGliding) return; // Prototipo: si llega aleteando no daña; solo la caída normal.
        if (!TryGetComponent(out MetalChickenState metal) || !metal.IsActive) return;
        PlayerController self = GetComponent<PlayerController>();

        var hit = new System.Collections.Generic.HashSet<UnityEngine.Object>();
        foreach (Collider2D col in feet)
        {
            if (col == null || !col.TryGetComponent(out BlockDamageable block)) continue;
            if (hit.Add(block.Piece != null ? block.Piece : (UnityEngine.Object)block)) block.TakeDamage(1, self);
        }
    }

    private Collider2D RaycastNonTrigger(Vector2 origin, Vector2 direction)
    {
        RaycastHit2D[] hits = Physics2D.RaycastAll(origin, direction, raycastDistance, groundLayer);
        foreach (var hit in hits)
        {
            // Not its own body, which reaches where the foot rays start (it floated), nor
            // what the ray starts inside of (a chicken or a block against its side).
            if (!hit.collider.isTrigger && hit.collider.attachedRigidbody != _rb && hit.distance > 0f)
                return hit.collider;
        }
        return null;
    }

    private static bool IsPlayerCollider(Collider2D col) =>
        col != null && col.gameObject.CompareTag("Player");

    // ── Timers ────────────────────────────────────────────────────────────────

    private void UpdateTimers(float dt)
    {
        if (_jumpBufferTimer > 0f) _jumpBufferTimer -= dt;
        if (_jumpLockTimer   > 0f) _jumpLockTimer   -= dt;

        if (_isGrounded)
            _coyoteTimer = valuesSO.coyoteTime;
        else if (_coyoteTimer > 0f)
            _coyoteTimer -= dt;
    }

    // ── Grounded change notification ──────────────────────────────────────────

    private void NotifyGroundedChange()
    {
        if (_isGrounded == _wasGrounded) return;

        if (_isGrounded)
        {
            // A dip over a small gap is not a landing (no sound).
            if (_airByJump || _airTime >= AirShowDelay)
                SimEvents.Raise(SimEvent.PlayerLanded, _rb.position, this);

            if (_isGliding)
            {
                _isGliding = false;
                OnGlideStateChanged?.Invoke(false);
                SimEvents.Raise(SimEvent.PlayerGlideEnded, _rb.position, this);
            }
        }

        _wasGrounded = _isGrounded;
        OnGroundedChanged?.Invoke(_isGrounded);
    }

    /// <summary>
    /// The animator's "on ground": landing shows at once, leaving the ground
    /// only after AirShowDelay (a jump shows at once, from HandleJump).
    /// </summary>
    private void UpdateShownGrounded(float dt)
    {
        if (_isGrounded)
        {
            _airTime   = 0f;
            _airByJump = false;
            ShowGrounded(true);
            return;
        }

        _airTime += dt;
        if (HangsInCoyote) return; // still up on the edge
        if (_airByJump || _airTime >= AirShowDelay)
            ShowGrounded(false);
    }

    private void ShowGrounded(bool grounded)
    {
        if (_shownGrounded == grounded) return;
        _shownGrounded = grounded;
        _animController?.SetGrounded(grounded);
    }

    // ── Editor helpers ────────────────────────────────────────────────────────

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        float startY = transform.position.y - spacingY;
        float x      = transform.position.x;

        Gizmos.color = Color.yellow;

        Gizmos.DrawLine(new Vector2(x,                startY - 0.07f),                   new Vector2(x,                startY - raycastDistance));
        Gizmos.DrawLine(new Vector2(x - checkSpacing, startY),                            new Vector2(x - checkSpacing, startY - raycastDistance));
        Gizmos.DrawLine(new Vector2(x + checkSpacing, startY),                            new Vector2(x + checkSpacing, startY - raycastDistance));

        Gizmos.DrawLine(new Vector2(x,                startY + headCheckOffset + 0.07f),  new Vector2(x,                startY + headCheckOffset + raycastDistance));
        Gizmos.DrawLine(new Vector2(x - checkSpacing, startY + headCheckOffset),          new Vector2(x - checkSpacing, startY + headCheckOffset + raycastDistance));
        Gizmos.DrawLine(new Vector2(x + checkSpacing, startY + headCheckOffset),          new Vector2(x + checkSpacing, startY + headCheckOffset + raycastDistance));
    }
#endif
}