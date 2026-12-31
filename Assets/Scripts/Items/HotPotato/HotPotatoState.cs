using UnityEngine;

/// <summary>
/// Papa caliente (item catalog #6). The carrier gets a speed buff and a fuse;
/// KICKING another player transfers potato and remaining fuse to them — contact
/// alone does nothing (diseño, sep 2026: pasarla tiene que ser deliberado).
///
/// The fuse is an ABSOLUTE window (diseño, sep 2026): it starts when the potato
/// appears and keeps running across every hand-off — a transfer never resets it
/// nor restarts the warning. Whoever holds it when it hits zero dies, no matter
/// how recently they got it. That is why the transfer carries BOTH the time left
/// and the original window: the pulse accelerates against the whole window, not
/// against each carrier's slice of it.
///
/// Prototipo (dic 2026): se ve como un OVNI (HotPotatoVisual) que prende tres luces, sin número. Al terminar se lleva
/// SOLO a quien persigue: no hay explosión, ni daño a otros pollitos, piezas, cajas o llantas. Al pollo gordo le
/// quita la panza. Si el portador muere antes por otra causa, el ovni se va. El código conserva el nombre "HotPotato".
/// </summary>
public sealed class HotPotatoState : PlayerItemState
{
    /// <summary>Full window the potato was created with. Survives every transfer.</summary>
    private float _fuseWindow;

    private float _speedMultiplier = 1f;

    private HotPotatoVisual _visualPrefab;
    private Vector3         _visualOffset;
    private HotPotatoVisual _visual;
    private HotPotatoVisual _incoming; // the UFO that comes flying from whoever passed it

    private float _noTransferUntil;

    // Solo un par de ticks, para que dos patadas en el
    // mismo instante no la hagan rebotar. Antes, 0,5 s.
    public const float TransferImmunitySeconds = 0.05f;

    // Kick pressed → hitbox open (animation event at 0.083 s) plus margin. If the
    // fuse runs out inside it, the potato waits for that kick to land: a pass
    // made in the last instant must count (bug report, nov 2026: the passer
    // exploded although the kick had gone out in time).
    private const float KickResolveWindow = 0.2f;
    private bool _kickGraceUsed;

    protected override bool UsesTint => false;

    /// <summary>Seconds left on the shared timer. For the HUD once real UI exists.</summary>
    public float FuseRemaining => IsActive ? Remaining : 0f;

    /// <summary>Fresh potato out of a capsule: the window starts now.</summary>
    public void Activate(
        float fuseSeconds,
        float speedMultiplier,
        HotPotatoVisual visualPrefab,
        Vector3 visualOffset)
    {
        Begin(fuseSeconds, fuseSeconds, speedMultiplier, visualPrefab, visualOffset, null);
    }

    private void Begin(
        float remaining,
        float window,
        float speedMultiplier,
        HotPotatoVisual visualPrefab,
        Vector3 visualOffset,
        HotPotatoVisual incoming)
    {
        _fuseWindow           = Mathf.Max(remaining, window);
        _speedMultiplier      = speedMultiplier;
        _visualPrefab         = visualPrefab;
        _visualOffset         = visualOffset;
        _incoming             = incoming;
        _noTransferUntil      = Time.time + TransferImmunitySeconds;
        _kickGraceUsed        = false;

        BeginState(remaining, Color.white);
    }

    protected override void OnStateStarted()
    {
        Movement.SpeedMultiplier = _speedMultiplier;
        _visual   = _incoming != null ? _incoming : HotPotatoVisual.Spawn(_visualPrefab, transform, _visualOffset);
        if (_incoming != null) _visual.Follow(transform);
        _incoming = null;
    }

    protected override void OnStateEnded()
    {
        Movement.SpeedMultiplier = 1f;

        // Carrier dead or round reset: the UFO flies away empty. On a hand-off or an
        // abduction, TakeVisual already moved it out of here before EndState.
        if (_visual != null) _visual.Discard();
        _visual = null;
    }

    protected override void OnRender()
    {
        // Measured against _fuseWindow, so a hand-off does not reset the
        // warning — the new carrier picks it up already pulsing fast.
        float urgency = 1f - Mathf.Clamp01(RenderRemaining / Mathf.Max(0.01f, _fuseWindow));
        if (_visual != null) _visual.SetUrgency(urgency);
    }

    // EndState goes first so that, when Controller.OnDeath reaches
    // GameManager.OnPlayersDeath, this state is already over.
    protected override void OnStateExpired()
    {
        // A kick already pressed but whose hitbox has not opened yet: give it
        // the time to land. If it passes the potato, this state ends there and
        // the receiver gets the (almost spent) clock; if not, it is taken after.
        float sinceKick = Time.time - Controller.LastKickTime;
        if (!_kickGraceUsed && sinceKick >= 0f && sinceKick < KickResolveWindow)
        {
            _kickGraceUsed = true;
            Remaining      = KickResolveWindow - sinceKick;
            return;
        }

        HotPotatoVisual ufo  = TakeVisual();
        ChickenSkin     skin = Controller.Skin;
        EndState();

        SimEvents.Raise(SimEvent.HotPotatoExploded, transform.position, this);

        // Nada elimina al pollo gordo: el ovni solo le quita la panza.
        bool isFat = TryGetComponent(out MetalChickenState fat) && fat.IsActive;
        if (ufo != null) ufo.Abduct(takesCarrier: !isFat);
        if (isFat)
        {
            fat.EndState();
            return;
        }

        if (skin != null) skin.AbductedBy = ufo;
        Controller.OnDeath();
        if (skin != null) skin.AbductedBy = null;
    }

    /// <summary>
    /// Called by KickCollider when the carrier lands a kick on another player.
    /// The short grace after receiving it stops the potato from ping-ponging
    /// between two players trading kicks in the same instant.
    /// </summary>
    public bool TryTransferByKick(PlayerController victim)
    {
        if (!IsActive) return false;
        if (Time.time < _noTransferUntil) return false;
        if (victim == null || victim == Controller || !victim.isOnGame) return false;

        TransferTo(victim);
        return true;
    }

    private void TransferTo(PlayerController receiver)
    {
        if (!receiver.TryGetComponent(out HotPotatoState theirs))
            theirs = receiver.gameObject.AddComponent<HotPotatoState>();

        // Time left AND the original window travel together: the countdown is
        // one continuous clock owned by the potato, not by whoever holds it.
        theirs.Begin(Remaining, _fuseWindow, _speedMultiplier, _visualPrefab, _visualOffset, TakeVisual());

        EndState();
    }

    /// <summary>Lets the UFO out of this state so EndState does not send it away.</summary>
    private HotPotatoVisual TakeVisual()
    {
        HotPotatoVisual visual = _visual;
        _visual = null;
        return visual;
    }
}
