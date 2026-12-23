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

    [SerializeField, Min(1f), Tooltip("El pollo metálico empuja piezas más rápido (GDD).")]
    private float metalPushMultiplier = 1.5f;

    private float _pushInsist;
    // Prototipo: la pieza empujada se adelanta unos milímetros y el sensor de 0,1 la perdía a ratos:
    // el empuje se reiniciaba y la animación de empujar parpadeaba. Mientras empuja, el sensor llega
    // más lejos y tolera perderla un instante; la animación se mantiene un momento tras el contacto.
    private const float PushReachExtra = 0.3f, PushMissGrace = 0.15f, PushAnimHold = 0.15f;
    private float _pushMiss, _pushAnimHold;
    private const float MetalPushedFactor = 0.7f; // prototipo: empujar a un pollo metálico va al 70%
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

    private Rigidbody2D _rb;

    private void Update()
    {
        // Prototipo: empujar (animación incluida) funciona igual durante la cuenta 3-2-1 que en la partida.
        // The push animation keeps updating during the placement cooldown —
        // the player is still leaning on the block either way.
        if (_controller != null && _controller.IsAlive) CheckPushing();

        if (!IsInGame) return;

        if (!IsAvailable) return;

        HandleBlockLogic();
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;

        TickPush(dt);

        // Prototipo: empujar a otro pollo va tan lento como empujar una pieza.
        if (_inputHandler != null && _movement != null && _controller != null && _controller.IsAlive)
        {
            float move = _inputHandler.CurrentInput.moveDirection;
            Rigidbody2D other = Mathf.Abs(move) >= 0.5f && Mathf.Sign(move) == Mathf.Sign(transform.localScale.x) ? ChickenInFront() : null;
            if (other != null)
            {
                // Un pollo metálico cuesta un poco más de empujar.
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
            // Prototipo (colocar corriendo): el dibujo del pollo va hasta un tick por detrás de su
            // física; al correr, la pieza se pondría encima del propio pollo. Se recoloca desde la
            // posición real del cuerpo y se vuelve a comprobar el solape justo antes de soltarla.
            if (_rb != null)
            {
                CurrentBlock.transform.position = (Vector3)_rb.position + (blockPosition.position - transform.position);
                UpdateBlockAvailability();
                if (CurrentBlock.Body != null) CurrentBlock.Body.position = CurrentBlock.transform.position;
            }
        }

        // Prototipo (colocar siempre): estando apoyado, la pieza se puede poner siempre. Los cuadros
        // que chocan no se ponen; solo se rechaza si chocan todos (no quedaría nada que poner).
        if (!CurrentBlock.BypassPlacementChecks)
        {
            if (!_movement.IsGrounded || !CanPlaceBlock) return;

            if (IsBlockUnavailable)
            {
                SimEvents.Raise(SimEvent.BlockPlaceRejected, transform.position, this);
                return;
            }

            foreach (Collider2D cell in CurrentBlock.blockedCells)
                if (cell.TryGetComponent(out BlockDamageable block)) block.RemoveFromPlay();
        }

        _animController.PlayPlace();
        CurrentBlock.PlaceHoldable();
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
        {
            block.SetBlockSprite(_controller.BlockSprite);
            block.SetOutlineColor(_controller.TagColor);
        }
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

    private void UpdateBlockTransform()
    {
        CurrentBlock.transform.position   = blockPosition.position;
        CurrentBlock.transform.localScale  = new Vector3(transform.lossyScale.x, 1f, 1f);
    }

    private void UpdateBlockAvailability()
    {
        if (CurrentBlock.BypassPlacementChecks)
        {
            IsBlockUnavailable = false;
            return;
        }

        // Prototipo (colocar siempre): cada cuadro se mira por separado y solo el que choca
        // (pieza, pared, pollo...) sale en rojo: es el que no se va a poner. Lo pinta HoldableItem.
        // El solape se mide donde está el cuerpo real (física), no donde se dibuja el pollo
        // (interpolado, hasta un tick atrás): medirlo en el dibujo hacía parpadear la vista previa.
        // Se mueve solo el cuerpo físico de la pieza (inmediato para las consultas), sin
        // SyncTransforms: eso devolvería a los pollos interpolados a su pose dibujada.
        Rigidbody2D body = CurrentBlock.Body;
        Vector2 drawn = body != null ? body.position : Vector2.zero;
        if (_rb != null && body != null)
            body.position = _rb.position + (Vector2)(blockPosition.position - transform.position);

        CurrentBlock.blockedCells.Clear();
        List<Collider2D> cells = CurrentBlock.GetColliders();
        foreach (Collider2D cell in cells)
        {
            if (CheckOverlapping(cell)) CurrentBlock.blockedCells.Add(cell);
        }

        if (_rb != null && body != null) body.position = drawn;

        IsBlockUnavailable = CurrentBlock.blockedCells.Count == cells.Count;
    }

    // Runs every frame for every sub-block of the held piece: one reused buffer
    // instead of a new List per call (that was ~16 lists a frame with 4 players).
    private readonly List<Collider2D> _overlapResults = new();

    /// <summary>Horizontal speed under which the chicken counts as still for placing.</summary>
    private const float StillSpeed = 0.25f;

    private bool CheckOverlapping(Collider2D collider)
    {
        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(layersToDetect);
        filter.useTriggers = false;

        int count = collider.Overlap(filter, _overlapResults);

        for (int i = 0; i < count; i++)
        {
            if (_overlapResults[i] != collider)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Drives the push animation bool. There is no push force by design:
    /// pushing is the player walking into a block, so it already scales with
    /// the lateral speed progression variable.
    /// </summary>
    // Prototipo: otro pollo delante también cuenta como algo que se empuja (animación de empujar).
    private static readonly RaycastHit2D[] ChickenHits = new RaycastHit2D[4];
    private bool TouchingChicken() => ChickenInFront() != null;

    private Rigidbody2D ChickenInFront()
    {
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(1 << LayerMask.NameToLayer("Player"));
        int n = Physics2D.Raycast(blockCheckPoint.position, transform.right * transform.localScale.x, filter, ChickenHits, blockDetectDistance + 0.05f);
        for (int i = 0; i < n; i++)
            if (ChickenHits[i].rigidbody != null && ChickenHits[i].rigidbody != _rb) return ChickenHits[i].rigidbody;
        return null;
    }

    private void CheckPushing()
    {
        RaycastHit2D hit = Physics2D.Raycast(
            blockCheckPoint.position,
            transform.right * transform.localScale.x,
            blockDetectDistance,
            blockLayer
        );

        _pushAnimHold = hit.collider != null || Pushing || TouchingChicken() ? PushAnimHold : _pushAnimHold - Time.deltaTime;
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
        // Prototipo: el pollo metálico empuja piezas igual que uno normal (antes x1,5).

        BlockScript.PushGroup(piece, facing, speed, dt * 2.5f);
    }

    /// <summary>Returns the world position where a new block should be spawned.</summary>
    public Vector2 GetBlockSpawnPosition() => blockPosition.position;
}