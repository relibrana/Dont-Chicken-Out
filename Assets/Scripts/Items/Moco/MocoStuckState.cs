using DG.Tweening;
using UnityEngine;

/// <summary>
/// Stuck-in-moco state. Freezes the body in place (no gravity, no input) until
/// the victim fills the struggle bar, or the accessibility time cap releases
/// them. Kicking and moving both feed the bar (a kick is worth more than a
/// step) and the bar drains on its own, so mashing has to outpace the drain
/// instead of just repeating one button at any speed.
/// PlayerController routes kick and move presses here while active.
///
/// Every press yanks the chicken towards the side it pushed (diseño, sep 2026:
/// "forcejeo por movimiento y por patada resueltos por código") — small for a
/// movement press, wider for a kick. The yank moves the visual rig, never the
/// body: the body is frozen on purpose and driven by the Rigidbody2D.
///
/// Prototipo: the goo is drawn over the chicken, one mass around the body, no
/// wider than it. Every press or kick tears a bit off, from the top down, and
/// it stays put while the chicken jerks inside it. There is no life bar over the
/// head (the GDD has one): what is left of the goo already tells how much is left.
///
/// A short immunity after release keeps a lingering trap from re-catching the
/// victim on the same frame they escape.
/// </summary>
public sealed class MocoStuckState : PlayerItemState
{
    private const float ReleaseImmunitySeconds = 1f;
    private const float MetalStruggle = 2f; // fuerza del pollo metálico al forcejear

    private float _struggleNeeded;
    private float _struggleFilled;
    private float _drainPerSecond;
    private float _kickPoints;
    private float _movePoints;

    private float _releasedAt = float.NegativeInfinity;

    // Struggle yank.
    private float _moveYank;
    private float _kickYank;
    private float _yankDecay;
    private float _yankOffset;

    private Transform _visual;
    private Vector3   _visualBase;

    /// <summary>0 just caught, 1 free. Picks how torn the goo looks.</summary>
    public float StruggleNormalized =>
        _struggleNeeded <= 0f ? 1f : Mathf.Clamp01(_struggleFilled / _struggleNeeded);

    /// <summary>In play, not stuck already and not just freed.</summary>
    public static bool CanCatch(PlayerController chicken) =>
        chicken != null && chicken.isOnGame && chicken.IsAlive
        && !(chicken.TryGetComponent(out MocoStuckState stuck) && (stuck.IsActive || stuck.HasReleaseImmunity));

    protected override bool UsesTint => false; // el moco encima ya lo dice

    public bool HasReleaseImmunity =>
        !IsActive && Time.time - _releasedAt < ReleaseImmunitySeconds;

    public void Activate(
        int strugglePresses,
        float kickPoints,
        float movePoints,
        float drainPerSecond,
        float maxStuckSeconds,
        float moveYank,
        float kickYank,
        float yankDecay,
        Sprite[] stages,
        Sprite drop)
    {
        _struggleNeeded = Mathf.Max(1, strugglePresses);
        _struggleFilled = 0f;
        _kickPoints     = kickPoints;
        _movePoints     = movePoints;
        _drainPerSecond = drainPerSecond;
        _moveYank       = moveYank;
        _kickYank       = kickYank;
        _yankDecay      = Mathf.Max(0.01f, yankDecay);
        _stages         = stages;
        _drop           = drop;

        // Sin tope de tiempo; solo sale al gastar la vida del moco.
        BeginState(1e6f, Color.white);
    }

    /// <summary>
    /// Called by PlayerController on each struggle input while stuck.
    /// A kick is worth more than a movement press: the kick is the intended
    /// escape, movement is the fallback so the state never feels unresponsive.
    /// </summary>
    public void OnStrugglePress(bool fromKick, float direction, bool fromOther = false)
    {
        if (!IsActive) return;

        // Moverse, saltar o patear valen lo mismo (una pulsación = un punto de vida del moco).
        // El pollo metálico también queda pegado, pero cada pulsación suya quita dos (diseño, dic 2026).
        // La patada de otro pollo (fromOther) siempre quita uno.
        float points = Mathf.Max(_kickPoints, _movePoints);
        if (!fromOther && ExplosionBlast.IsMetal(Controller)) points *= MetalStruggle;
        _struggleFilled += points;

        float yank = fromKick ? _kickYank : _moveYank;
        float sign = direction != 0f ? Mathf.Sign(direction) : 1f;

        // Se acumula en vez de sobrescribirse: machacar rápido se siente como
        // un pollo tironeando, no como una sola sacudida que se reinicia.
        _yankOffset = Mathf.Clamp(_yankOffset + yank * sign, -yank * 2f, yank * 2f);

        bool free = _struggleFilled >= _struggleNeeded;
        _hit = 1f;
        ThrowDrops(free ? 9 : 4);
        if (free) EndState();
    }

    /// <summary>Freed at once from outside: another chicken kicked them (GDD). The kick does not move them.</summary>
    public void Release()
    {
        if (IsActive) EndState();
    }

    protected override void OnStateStarted()
    {
        Movement.HoldPosition = true;
        Controller.PushMovementLock();

        _visual     = Controller.VisualRoot;
        _visualBase = _visual != null ? _visual.localPosition : Vector3.zero;
        _yankOffset = 0f;
        _hit        = 1f;
    }

    protected override void OnTick()
    {
        // The bar drains: stop mashing and you lose ground.
        if (_drainPerSecond > 0f && _struggleFilled > 0f)
            _struggleFilled = Mathf.Max(0f, _struggleFilled - _drainPerSecond * Time.fixedDeltaTime);
    }

    protected override void OnRender() => TickYank();

    private void TickYank()
    {
        if (_visual == null) return;

        // Vuelve al centro sola: cada pulsación la aleja, el moco la devuelve.
        _yankOffset = Mathf.MoveTowards(_yankOffset, 0f, _yankDecay * Time.deltaTime);

        _visual.localPosition = _visualBase + new Vector3(_yankOffset, 0f, 0f);
    }

    // ── El moco encima del pollito ───────────────────────────────────────────
    // El dibujo no pasa del ancho del pollito: así nadie cree que tocarlo también lo pega.
    private const float GooDrop = 0.48f; // cuánto baja del centro: cubre el cuerpo y deja ver la cara
    private const float HitPop = 0.1f, HitSeconds = 0.15f; // cuánto se hincha con cada golpe y lo que tarda en volver
    private const float DropReach = 1.3f, DropSeconds = 0.45f;

    private Sprite[] _stages; // de entero a casi roto
    private Sprite   _drop;
    private SpriteRenderer _goo;
    private float _hit;

    private void DrawGoo()
    {
        if (_stages == null || _stages.Length == 0) return;
        if (_goo == null) _goo = SpriteFlipbook.SpawnSprite("MocoStuck", _stages[0], transform.position, 1f, SortingLayer.NameToID("Characters"), 454);

        _hit = Mathf.MoveTowards(_hit, 0f, Time.deltaTime / HitSeconds);
        float wobble = Mathf.Sin(Time.time * 7f) * 0.03f;
        _goo.enabled = true;
        _goo.sprite  = _stages[Mathf.Min(_stages.Length - 1, Mathf.FloorToInt(StruggleNormalized * _stages.Length + 0.001f))];
        _goo.transform.position   = transform.position + Vector3.down * GooDrop;
        _goo.transform.localScale = new Vector3(1f + wobble, 1f - wobble, 1f) * (1f + HitPop * _hit);
    }

    /// <summary>Bits of goo that fly off and fall.</summary>
    private void ThrowDrops(int count)
    {
        if (_drop == null) return;
        for (int i = 0; i < count; i++)
        {
            Vector2 from = (Vector2)transform.position + Random.insideUnitCircle * 0.4f + Vector2.down * 0.4f;
            SpriteRenderer drop = SpriteFlipbook.SpawnSprite("MocoDrop", _drop, from, Random.Range(0.5f, 0.9f), SortingLayer.NameToID("Characters"), 455);
            Vector2 to = from + new Vector2(Random.Range(-DropReach, DropReach), Random.Range(-1.2f, -0.4f));
            drop.transform.DOScale(0f, DropSeconds * 0.4f).SetDelay(DropSeconds * 0.6f).SetLink(drop.gameObject);
            drop.transform.DOJump(to, Random.Range(0.5f, 1.1f), 1, DropSeconds).SetLink(drop.gameObject)
                .OnComplete(() => Destroy(drop.gameObject));
        }
    }

    private void LateUpdate()
    {
        if (IsActive) DrawGoo();
    }

    private void OnDestroy()
    {
        if (_goo != null) Destroy(_goo.gameObject);
    }

    protected override void OnStateEnded()
    {
        if (_goo != null) _goo.enabled = false;
        Movement.HoldPosition = false;
        Controller.PopMovementLock();

        if (_visual != null)
            _visual.localPosition = _visualBase;

        _yankOffset = 0f;
        _releasedAt = Time.time;
    }
}
