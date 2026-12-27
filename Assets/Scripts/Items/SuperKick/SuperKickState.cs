using UnityEngine;

/// <summary>
/// Timed "Súper patada" state (item catalog #1, GDD 0.7.0). While active,
/// holding Kick fills a bar and letting go kicks: under half, a normal kick;
/// from half, it knocks the rival out and breaks a piece in one hit; full, it
/// kills. From half a bar the chicken runs slower. Added to the player at runtime by SuperKickPickup; queried by
/// KickCollider. Blinks during the last second as the reaction window (telegraph lever).
/// </summary>
public sealed class SuperKickState : PlayerItemState
{
    protected override string Label => "Super Kick";

    /// <summary>
    /// From half a bar one kick breaks the whole piece, whatever its life. Not a tuning knob on purpose.
    /// </summary>
    public const int BlockDamage = int.MaxValue;

    public float ImpulseMultiplier { get; private set; } = 1f;

    private const float BlinkWindow = 1f;
    private const float BlinkPeriod = 0.3f;

    // ── Carga manteniendo la patada ───────────────────────────────────────────
    // Mantener Kick llena una barra sobre la cabeza en ChargeSeconds; llena se pone roja.
    // Al soltar: llena = patada que mata (y vuelve a cargar si el estado sigue); si no, patada normal.
    public const float ChargeSeconds = 3.5f;
    private const float ChargedWindow = 0.4f; // lo que dura "activa" la patada cargada tras soltar
    private static readonly Vector3 BarOffset = new(0f, 2f, 0f);
    private const float BarWidth = 1.2f, BarHeight = 0.16f;

    // Desde media barra el pollito corre más lento, para que los rivales tengan más chance de escapar.
    // Perilla: 0.67 = 33% más lento; 1 = sin freno.
    private const float HalfChargeSpeed = 0.67f;

    public bool Charging { get; private set; }
    private float _chargeStart;
    private float _chargedUntil = -1f;
    private int   _chargedLevel;
    private SpriteRenderer _barBack, _barFill, _barMark;

    // Media barra: noquea como el POW (valores del prefab del POW) y rompe bloques de un golpe.
    public const float HalfStunSeconds = 1.25f; // la mitad del POW (2,5 s)
    public static readonly Color HalfStunTint = new(0.6f, 0.6f, 0.75f, 1f);

    /// <summary>Seconds of the state left.</summary>
    public float TimeLeft => IsActive ? Remaining : 0f;

    /// <summary>0 = patada normal, 1 = media barra (noquea, rompe bloques), 2 = llena (mata).</summary>
    public int ChargedLevel => IsActive && Time.time <= _chargedUntil ? _chargedLevel : 0;

    /// <summary>How full the bar is, 0 to 1.</summary>
    public float ChargeT => Charging ? Mathf.Clamp01((Time.time - _chargeStart) / ChargeSeconds) : 0f;

    public void StartCharge()
    {
        if (!IsActive) return;
        Charging     = true;
        _chargeStart = Time.time;
    }

    /// <summary>Suelta la carga y devuelve su nivel (0, 1 media barra, 2 llena).</summary>
    public int ReleaseCharge()
    {
        float t = ChargeT;
        int level = !IsActive ? 0 : t >= 1f ? 2 : t >= 0.5f ? 1 : 0;
        Charging      = false;
        _chargedLevel = level;
        _chargedUntil = level > 0 ? Time.time + ChargedWindow : -1f;
        if (Movement != null) Movement.ChargeSpeedMultiplier = 1f;
        return level;
    }

    private void LateUpdate()
    {
        bool show = IsActive && Charging;
        if (!show)
        {
            if (_barBack != null) { _barBack.enabled = false; _barFill.enabled = false; _barMark.enabled = false; }
            return;
        }

        if (_barBack == null)
        {
            Sprite px = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            _barBack = MakeBar("SuperKickBarBack", px, new Color(0f, 0f, 0f, 0.6f), 460);
            _barFill = MakeBar("SuperKickBarFill", px, Color.white, 461);
            _barBack.transform.localScale = new Vector3(BarWidth + 0.08f, BarHeight + 0.08f, 1f);
            _barMark = MakeBar("SuperKickBarMark", px, Color.black, 462); // raya de la mitad
            _barMark.transform.localScale = new Vector3(0.05f, BarHeight + 0.12f, 1f);
        }

        float t = ChargeT;
        Vector3 p = transform.position + BarOffset;
        _barBack.enabled = _barFill.enabled = _barMark.enabled = true;
        _barBack.transform.position = p;
        _barMark.transform.position = p;
        _barFill.transform.localScale = new Vector3(BarWidth * t, BarHeight, 1f);
        _barFill.transform.position   = p + Vector3.left * (BarWidth * (1f - t) * 0.5f);
        _barFill.color = t >= 1f ? Color.red : t >= 0.5f ? new Color(1f, 0.5f, 0.1f, 1f) : new Color(1f, 0.85f, 0.3f, 1f);
    }

    private static SpriteRenderer MakeBar(string name, Sprite sprite, Color color, int order)
    {
        var sr = new GameObject(name).AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color  = color;
        sr.sortingLayerName = "Characters";
        sr.sortingOrder     = order;
        return sr;
    }

    private void OnDestroy()
    {
        if (_barBack != null) Destroy(_barBack.gameObject);
        if (_barFill != null) Destroy(_barFill.gameObject);
        if (_barMark != null) Destroy(_barMark.gameObject);
    }

    /// <summary>Starts (or refreshes) the state. Values come from SuperKickPickup.</summary>
    public void Activate(float duration, float impulseMultiplier, Color tint)
    {
        // A charge left over from a round it died in must not come back full.
        if (!IsActive) Charging = false;

        ImpulseMultiplier = impulseMultiplier;

        BeginState(duration, tint);
    }

    protected override void OnTick() => Movement.ChargeSpeedMultiplier = ChargeT >= 0.5f ? HalfChargeSpeed : 1f;

    protected override void OnStateEnded() => Movement.ChargeSpeedMultiplier = 1f;

    protected override void OnRender()
    {
        float remaining = RenderRemaining;
        if (remaining <= BlinkWindow)
            SetTintVisible(Mathf.Repeat(remaining, BlinkPeriod) > BlinkPeriod * 0.5f);
    }
}
