using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Manages the full lifecycle of the block the player is currently holding.
/// Depends on PlayerMovement for grounded state and position.
/// Depends on PlayerController for game rank and materials.
/// Has no knowledge of input, physics, or UI.
/// </summary>
public sealed class PlayerBlockHandler : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [SerializeField] private Transform blockPosition;
    [SerializeField] private Transform blockCheckPoint;
    [SerializeField] private LayerMask blockLayer;
    [SerializeField] private LayerMask layersToDetect;
    [SerializeField] private float blockDetectDistance = 0.1f;

    [Header("Empujar (GDD)")]
    [SerializeField, Min(0f), Tooltip("Cuánto hay que insistir contra una pieza antes de que empiece el empuje. Muy corto: lo justo para no empujar sin querer.")]
    private float pushThreshold = 0.12f;

    [SerializeField, Min(0f), Tooltip("Velocidad a la que se mueve lo empujado (escala con la variable Empuje de la progresión).")]
    private float pushSpeed = 3f;

    [Header("Colocar")]
    [SerializeField, Min(0f), Tooltip("Margen de colocación: la pieza se crea aunque se meta hasta esto en otra pieza ya colocada, y al colocarla empuja a esa vecina (y lo que lleve encima) hacia fuera. Más que esto, o contra suelo, paredes, pollos u objetos, se rechaza. 0 = cualquier roce rechaza.")]
    private float placementTolerance = 0.25f;

    [SerializeField, Min(0.1f), Tooltip("Velocidad a la que sale la vecina empujada al colocar.")]
    private float placementShoveSpeed = 4f;

    /// <summary>Placed pieces the held one may overlap, with the way and distance to shove each out.</summary>
    private readonly List<(BlockScript piece, float direction, float depth)> _shoves = new();

    /// <summary>Into a side wall: the new piece itself slides out this way, this far.</summary>
    private float _selfShoveDirection, _selfShoveDepth;

    private static int ItemLayer => LayerMask.NameToLayer("Item");

    /// <summary>What blocked the last check (editor log on a rejected place).</summary>
    private Collider2D _blocker;

    private float _pushInsist;
    // The pushed piece gets a few millimetres ahead and the short sensor kept losing it: the push
    // started over and its animation flickered. While pushing, the sensor reaches further and
    // forgives losing it for an instant; the animation holds a moment after the contact.
    private const float PushReachExtra = 0.3f, PushMissGrace = 0.15f, PushAnimHold = 0.15f;
    private float _pushMiss, _pushAnimHold;
    private const float MetalPushedFactor = 0.7f; // a metal chicken is pushed at 70 %
    private bool Pushing => _pushInsist >= pushThreshold;
    private PlayerInputHandler _inputHandler;

    // ── Public API ────────────────────────────────────────────────────────────

    public HoldableItem CurrentBlock { get; private set; }
    public bool IsBlockUnavailable   { get; private set; }
    public bool CanPlaceBlock        { get; private set; }

    /// <summary>
    /// False while the placement cooldown is running. Owned by this class only —
    /// nothing outside may write it, or the cooldown is lost.
    /// </summary>
    public bool IsAvailable { get; private set; } = true;

    /// <summary>
    /// True while the player is taking part in a round. Set by PlayerController.
    /// Kept separate from IsAvailable so the per-frame "player is playing" flag
    /// cannot overwrite the placement cooldown.
    /// </summary>
    public bool IsInGame { get; set; }

    // ── Private refs ──────────────────────────────────────────────────────────

    private PlayerMovement      _movement;
    private PlayerAnimController _animController;
    private PlayerController    _controller;
    private Rigidbody2D         _rb;

    private PlatformerValuesSO _values;

    // Both delays count down on the simulation tick (FixedUpdate), not with
    // DOVirtual: a pending tween could not be cancelled, so a block swapped in
    // mid-delay inherited the old countdown and became placeable early.
    private bool  _generationPending;
    private float _generationTimer;
    private float _placementTimer;

    // ── Progression-scaled values ─────────────────────────────────────────────

    /// <summary>Cooldown between placements, scaled by the current phase.</summary>
    private float PlacementCooldown => _values != null
        ? _values.blockPlacementCD * ProgressionManager.Get(ProgressionVar.PlacementCadence)
        : 0f;

    /// <summary>Delay before a freshly received block can be placed, scaled by the current phase.</summary>
    private float GenerationDelay => _values != null
        ? _values.blockGenerationDelay * ProgressionManager.Get(ProgressionVar.BlockGeneration)
        : 0.3f;

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    private void Awake()
    {
        _movement     = GetComponent<PlayerMovement>();
        _controller   = GetComponent<PlayerController>();
        _inputHandler = GetComponent<PlayerInputHandler>();
        _rb           = GetComponent<Rigidbody2D>();
    }

    private void Update()
    {
        // Pushing works the same during the 3-2-1 as in the round. The push
        // animation keeps updating during the placement cooldown: the player is
        // still leaning on the block either way.
        if (_controller != null && _controller.IsAlive) CheckPushing();

        if (!IsInGame) return;

        if (!IsAvailable) return;

        HandleBlockLogic();
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;

        TickPush(dt);

        // Pushing another chicken is as slow as pushing a piece.
        if (_inputHandler != null && _movement != null && _controller != null && _controller.IsAlive)
        {
            float move = _inputHandler.CurrentInput.moveDirection;
            Rigidbody2D other = Mathf.Abs(move) >= 0.5f && Mathf.Sign(move) == Mathf.Sign(transform.localScale.x) ? ChickenInFront() : null;
            if (other != null)
            {
                bool heavy = other.TryGetComponent(out MetalChickenState m) && m.IsActive;
                _movement.CapPushSpeed(pushSpeed * ProgressionManager.Get(ProgressionVar.Push) * (heavy ? MetalPushedFactor : 1f));
            }
        }

        if (_generationPending)
        {
            _generationTimer -= dt;
            if (_generationTimer <= 0f)
            {
                _generationPending = false;
                CanPlaceBlock      = true;
            }
        }

        if (!IsAvailable)
        {
            _placementTimer -= dt;
            if (_placementTimer <= 0f)
                IsAvailable = true;
        }
    }

    // ── Public methods ────────────────────────────────────────────────────────

    /// <summary>
    /// Discards the current block and assigns a new one already initialized.
    /// Called by ItemCapsule when the capsule breaks and gives the player a new item.
    /// </summary>
    public void SwapBlock(HoldableItem newBlock)
    {
        DropBlock();
        CurrentBlock = newBlock;
        CurrentBlock.SetOwner(_controller);
        CurrentBlock.StartHold();
        StartGenerationDelay();
    }

    /// <summary>Prototipo: pulsar colocar ahora haría algo (colocar, o el aviso de que no cabe). Si no, PlayerController guarda la pulsación.</summary>
    public bool ReadyToPlace => CurrentBlock != null && CanPlaceBlock && (CurrentBlock.BypassPlacementChecks || _movement.IsGrounded);

    /// <summary>
    /// Attempts to place the current block. Called by PlayerController when
    /// PlaceBlock input is received.
    /// </summary>
    public void TryPlaceBlock()
    {
        if (CurrentBlock == null) return;

        // Throwables launch from anywhere: only the generation delay applies.
        if (CurrentBlock.BypassPlacementChecks)
        {
            if (!CanPlaceBlock) return;
        }
        else
        {
            // On the run the drawn chicken is up to a tick behind its body: placed from
            // there, the piece would land on the chicken itself. It leaves from where the
            // body really is, checked again right before letting go.
            CurrentBlock.transform.position = PhysicalHoldPosition;
            UpdateBlockAvailability();
            if (CurrentBlock.Body != null) CurrentBlock.Body.position = CurrentBlock.transform.position;
        }

        if (!CurrentBlock.BypassPlacementChecks && (!_movement.IsGrounded || !CanPlaceBlock || IsBlockUnavailable))
        {
            if (!_movement.IsGrounded || !CanPlaceBlock)
                return;

            if (Application.isEditor && _blocker != null)
                Debug.Log($"[Colocar] Rechazada por '{_blocker.name}' (capa {LayerMask.LayerToName(_blocker.gameObject.layer)})", _blocker);

            SimEvents.Raise(SimEvent.BlockPlaceRejected, transform.position, this);
            return;
        }

        _animController.PlayPlace();
        if (CurrentBlock is BlockScript placed)
            placed.PlacementChecked = true;
        CurrentBlock.PlaceHoldable();
        ShoveOverlappedPieces();
        CurrentBlock = null;
        CanPlaceBlock      = false;
        _generationPending = false;
        IsAvailable        = false;
        _placementTimer    = PlacementCooldown;
    }

    /// <summary>
    /// Drops and disables the current block without placing it.
    /// Called by PlayerController on death or game reset.
    /// </summary>
    public void DropBlock()
    {
        if (CurrentBlock == null) return;

        CurrentBlock.gameObject.SetActive(false);
        CurrentBlock       = null;
        CanPlaceBlock      = false;
        _generationPending = false;
    }

    /// <summary>
    /// Called by PlayerController on Awake to inject dependencies and settings.
    /// The ScriptableObject is kept as a live reference (not copied) so the
    /// progression system can scale its values every frame.
    /// </summary>
    public void Initialize(PlatformerValuesSO values, PlayerAnimController animController)
    {
        _values         = values;
        _animController = animController;
    }

    // ── Private logic ─────────────────────────────────────────────────────────

    private void HandleBlockLogic()
    {
        if (CurrentBlock == null)
        {
            FetchNewBlock();
            return;
        }

        UpdateBlockTransform();
        UpdateBlockAvailability();
    }

    private void FetchNewBlock()
    {
        PoolingManager poolManager = GameManager.instance.poolManager;
        int third                  = GameplayCamera.ViewThird(transform.position.y);
        GameObject randomBlock     = poolManager.GetPooledBlock(blockPosition.position, third);

        CurrentBlock = randomBlock.GetComponent<HoldableItem>();
        CurrentBlock.SetOwner(_controller);
        if (CurrentBlock is BlockScript block)
            block.SetBlockSprite(_controller.BlockSprite);
        CurrentBlock.StartHold();

        StartGenerationDelay();
    }

    /// <summary>A freshly received block becomes placeable after GenerationDelay.</summary>
    private void StartGenerationDelay()
    {
        CanPlaceBlock      = false;
        _generationPending = true;
        _generationTimer   = GenerationDelay;
    }

    /// <summary>
    /// Where the held piece goes measured from the body, not from the drawn
    /// (interpolated) chicken: on the run they differ by up to a tick, and
    /// checking the drawn one made the preview flicker red.
    /// </summary>
    private Vector3 PhysicalHoldPosition => _rb != null
        ? blockPosition.position + (Vector3)(_rb.position - (Vector2)transform.position)
        : blockPosition.position;

    private void UpdateBlockTransform()
    {
        CurrentBlock.transform.position   = blockPosition.position;
        CurrentBlock.transform.localScale  = new Vector3(transform.lossyScale.x, 1f, 1f);
    }

    private void UpdateBlockAvailability()
    {
        if (CurrentBlock.BypassPlacementChecks)
        {
            IsBlockUnavailable      = false;
            CurrentBlock.overlapping = false;
            return;
        }

        // Standing on something is enough: it can be placed on the run (Mateo, dic 2026).
        IsBlockUnavailable = !_movement.IsGrounded;

        if (!IsBlockUnavailable)
            IsBlockUnavailable = !CanPlaceHere();

        CurrentBlock.overlapping = IsBlockUnavailable;
    }

    /// <summary>
    /// Pixel Play (14 dic) + Andrés (18 dic): the piece is created where it is
    /// held, never moved. Clipping a placed piece by up to placementTolerance is
    /// allowed and that piece gets shoved out on placing (see
    /// ShoveOverlappedPieces); into a side wall the new piece shoves itself
    /// out. Chickens, items or a deeper overlap still reject it.
    /// </summary>
    private bool CanPlaceHere()
    {
        _shoves.Clear();
        _selfShoveDepth = 0f;
        _blocker = null;

        foreach (Collider2D col in CurrentBlock.GetColliders())
        {
            if (!SubBlockFits(col))
            {
                _shoves.Clear();
                _selfShoveDepth = 0f;
                return false;
            }
        }
        return true;
    }

    private bool SubBlockFits(Collider2D col)
    {
        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(layersToDetect);
        filter.useTriggers = false;

        // Shape from the Transform, not collider.bounds: the held piece was
        // moved this frame and the physics copy lags until the next sync.
        // Pieces only flip, never rotate, so a sub-block is an axis-aligned box.
        Rect mine;
        int  count;
        if (col is BoxCollider2D box)
        {
            Transform t      = box.transform;
            Vector2   centre = t.TransformPoint(box.offset) + (PhysicalHoldPosition - CurrentBlock.transform.position);
            Vector3   scale  = t.lossyScale;
            Vector2   size   = new Vector2(box.size.x * Mathf.Abs(scale.x), box.size.y * Mathf.Abs(scale.y));
            mine  = new Rect(centre - size * 0.5f, size);
            count = Physics2D.OverlapBox(centre, size, 0f, filter, _overlapResults);
        }
        else
        {
            Bounds b = col.bounds;
            mine  = new Rect(b.min, b.size);
            count = col.Overlap(filter, _overlapResults);
        }

        for (int i = 0; i < count; i++)
        {
            Collider2D other = _overlapResults[i];
            if (other == col || CurrentBlock.GetColliders().Contains(other)) continue;
            if (TryAllowOverlap(mine, other)) continue;

            _blocker = other;
            return false;
        }
        return true;
    }

    /// <summary>
    /// A shallow overlap is fine with a placed piece or with the level (side
    /// walls, floor); never with a chicken or an item. Up or down (resting on
    /// it, or brushing one above): physics settles it, pieces fall freely.
    /// Sideways into a piece: that piece is queued to be shoved out. Sideways
    /// into a wall: the walls don't move, so the new piece shoves itself out,
    /// and whoever stands in its way gets pushed with it (Andrés, 18 dic).
    /// </summary>
    private bool TryAllowOverlap(Rect mine, Collider2D other)
    {
        if (placementTolerance <= 0f) return false;
        if (other.CompareTag("Player") || other.gameObject.layer == ItemLayer) return false;

        BlockScript piece = other.GetComponentInParent<BlockScript>();
        if (piece != null && !piece.IsPlacedPiece) return false; // someone else's held piece

        Bounds theirs   = other.bounds;
        float  intoLeft  = theirs.max.x - mine.xMin;   // they stick into my left side
        float  intoRight = mine.xMax - theirs.min.x;   // they stick into my right side
        float  xDepth    = Mathf.Min(intoLeft, intoRight);
        float  yDepth    = Mathf.Min(mine.yMax - theirs.min.y, theirs.max.y - mine.yMin);

        if (yDepth <= placementTolerance) return true;
        if (xDepth >  placementTolerance) return false;

        // Away from the side they stick into.
        float awayFromThem = intoRight < intoLeft ? -1f : 1f;

        if (piece == null)
        {
            // Walls on both sides: no way out.
            if (_selfShoveDepth > 0f && _selfShoveDirection != awayFromThem) return false;
            _selfShoveDirection = awayFromThem;
            _selfShoveDepth     = Mathf.Max(_selfShoveDepth, xDepth);
            return true;
        }

        float direction = -awayFromThem;
        for (int i = 0; i < _shoves.Count; i++)
        {
            if (_shoves[i].piece != piece) continue;
            // Pinched from both sides: nowhere to shove it.
            if (_shoves[i].direction != direction) return false;
            if (xDepth > _shoves[i].depth) _shoves[i] = (piece, direction, xDepth);
            return true;
        }
        _shoves.Add((piece, direction, xDepth));
        return true;
    }

    /// <summary>
    /// The new piece stays put (X frozen like every placed piece); each
    /// neighbour it was let into slides out with the normal push rules: its
    /// chain in front and whatever rides on top go along.
    /// </summary>
    private void ShoveOverlappedPieces()
    {
        const float extraTicks = 0.04f; // a little past the overlap, so they end apart
        foreach ((BlockScript piece, float direction, float depth) in _shoves)
        {
            if (piece == null || !piece.IsPlacedPiece) continue;
            BlockScript.PushGroup(piece, direction, placementShoveSpeed, depth / placementShoveSpeed + extraTicks);
        }
        _shoves.Clear();

        if (_selfShoveDepth > 0f && CurrentBlock is BlockScript self && self.IsPlacedPiece)
            BlockScript.PushGroup(self, _selfShoveDirection, placementShoveSpeed, _selfShoveDepth / placementShoveSpeed + extraTicks);
        _selfShoveDepth = 0f;
    }

    // Runs every frame for every sub-block of the held piece: one reused buffer
    // instead of a new List per call (that was ~16 lists a frame with 4 players).
    private readonly List<Collider2D> _overlapResults = new();

    private static readonly RaycastHit2D[] ChickenHits = new RaycastHit2D[4];

    /// <summary>Another chicken right in front: it is something to push too.</summary>
    private Rigidbody2D ChickenInFront()
    {
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(1 << LayerMask.NameToLayer("Player"));
        int n = Physics2D.Raycast(blockCheckPoint.position, transform.right * transform.localScale.x, filter, ChickenHits, blockDetectDistance + 0.05f);
        for (int i = 0; i < n; i++)
            if (ChickenHits[i].rigidbody != null && ChickenHits[i].rigidbody != _rb) return ChickenHits[i].rigidbody;
        return null;
    }

    /// <summary>Drives the push animation bool.</summary>
    private void CheckPushing()
    {
        RaycastHit2D hit = Physics2D.Raycast(
            blockCheckPoint.position,
            transform.right * transform.localScale.x,
            blockDetectDistance,
            blockLayer
        );

        _pushAnimHold = hit.collider != null || Pushing || ChickenInFront() != null ? PushAnimHold : _pushAnimHold - Time.deltaTime;
        _animController.SetTouchingBlock(_pushAnimHold > 0f);
    }

    /// <summary>
    /// GDD (empujar): walking into a placed piece and holding the direction a
    /// moment turns into a push. Renewed every tick while the player insists,
    /// so it stops as soon as they let go or turn round.
    /// </summary>
    private void TickPush(float dt)
    {
        if (_controller == null || _inputHandler == null || !_controller.IsAlive || _controller.IsMovementLocked)
        {
            _pushInsist = 0f;
            return;
        }

        float move   = _inputHandler.CurrentInput.moveDirection;
        float facing = Mathf.Sign(transform.localScale.x);
        if (Mathf.Abs(move) < 0.5f || Mathf.Sign(move) != facing)
        {
            _pushInsist = 0f;
            return;
        }

        float reach = blockDetectDistance + (Pushing ? PushReachExtra : 0f);
        RaycastHit2D hit = Physics2D.Raycast(blockCheckPoint.position, Vector2.right * facing, reach, blockLayer);
        BlockScript piece = hit.collider != null ? hit.collider.GetComponentInParent<BlockScript>() : null;
        if (piece == null || !piece.IsPlacedPiece)
        {
            if (Pushing && (_pushMiss += dt) < PushMissGrace) return;
            _pushInsist = 0f;
            _pushMiss   = 0f;
            return;
        }
        _pushMiss = 0f;

        _pushInsist += dt;
        if (_pushInsist < pushThreshold) return;

        float speed = pushSpeed * ProgressionManager.Get(ProgressionVar.Push);
        BlockScript.PushGroup(piece, facing, speed, dt * 2.5f);
    }

    /// <summary>Returns the world position where a new block should be spawned.</summary>
    public Vector2 GetBlockSpawnPosition() => blockPosition.position;
}