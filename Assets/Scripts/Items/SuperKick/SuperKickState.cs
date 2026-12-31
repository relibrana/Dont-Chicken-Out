using DG.Tweening;
using UnityEngine;

/// <summary>
/// Prototipo: las tres versiones de la súper patada. La principal es la que va al juego; las otras dos quedan guardadas
/// para comparar, con peso 0 en ItemsPool.
/// </summary>
public enum SuperKickVersion
{
    Main   = 0, // mantener y soltar, sin barra, tres etapas según el fuego del puño: amarillo = patada normal, rojo = aturde, morado = mata
    Bar    = 1, // alternativa 1: barra de dos niveles (media noquea, llena mata)
    OneTap = 2, // alternativa 2: un toque y sale sola
}

/// <summary>
/// Timed "Súper patada" state (item catalog #1, GDD 0.7.0). While active,
/// holding Kick winds the punch up and letting go throws it; what each version
/// does is in SuperKickVersion. Added to the player at runtime by SuperKickPickup; queried by
/// KickCollider. Blinks during the last second as the reaction window (telegraph lever).
/// </summary>
public sealed class SuperKickState : PlayerItemState
{
    protected override string Label => Version switch
    {
        SuperKickVersion.Bar    => "Super Kick Alt 1",
        SuperKickVersion.OneTap => "Super Kick Alt 2",
        _                       => "Super Kick",
    };

    /// <summary>
    /// From half a bar one kick breaks the whole piece, whatever its life. Not a tuning knob on purpose.
    /// </summary>
    public const int BlockDamage = int.MaxValue;

    // Prototipo: en la principal el pollito conserva su color; el fuego del puño ya dice en qué etapa está.
    protected override bool UsesTint => Version != SuperKickVersion.Main;

    public float ImpulseMultiplier { get; private set; } = 1f;

    private const float BlinkWindow = 1f;
    private const float BlinkPeriod = 0.3f;

    // ── Versión principal ─────────────────────────────────────────────────────
    // Perillas: segundos de amarillo a rojo (ya aturde) y de rojo a morado (ya mata), cada tramo más lento que el anterior.
    // Después se puede aguantar hasta que se acabe el ítem.
    private const float ToRedSeconds = 2f, ToPurpleSeconds = 3f;

    public SuperKickVersion Version { get; private set; }

    // ── Alternativa 1: barra ──────────────────────────────────────────────────
    // Mantener Kick llena una barra sobre la cabeza en BarSeconds; llena se pone roja.
    // Al soltar: llena = patada que mata (y vuelve a cargar si el estado sigue); si no, patada normal.
    private const float BarSeconds = 3.5f;
    private const float ChargedWindow = 0.4f; // lo que dura "activa" la patada cargada tras soltar
    private static readonly Vector3 BarOffset = new(0f, 2f, 0f);
    private const float BarWidth = 1.2f, BarHeight = 0.16f;

    // Mientras carga (con barra, desde la mitad) el pollito corre más lento, para que los rivales tengan más chance de escapar.
    // Perilla: 0.67 = 33% más lento; 1 = sin freno.
    private const float ChargeSpeed = 0.67f;
    // En la principal, un freno por etapa, siempre contra correr normal: 30%, 40% y 50% más lento.
    private const float YellowSpeed = 0.7f, RedSpeed = 0.6f, PurpleSpeed = 0.5f;

    // Prototipo (alternativa 2, estilo Falcon Punch): un toque lanza sola la carga y el golpe, que siempre mata.
    // Es una alternativa para comparar con la de mantener el botón. 1,25 s de carga + 0,25 s de Anim_Punch = 1,5 s.
    private const float AutoWindUp = 1.25f;
    public bool AutoCharge => Version == SuperKickVersion.OneTap;

    // El tinte multiplica el color del pollito y sobre el amarillo nunca daría morado: se pinta sobre el rosa.
    private const int PinkSlot = 3;
    private int  _ownColor = -1;
    private bool _purple;
    private bool _lastPunch; // se acabó el tiempo a mitad de un golpe: lo termina, pero no empieza otro

    private float ChargeTime => Version switch
    {
        SuperKickVersion.Bar    => BarSeconds,
        SuperKickVersion.OneTap => AutoWindUp,
        _                       => ToRedSeconds + ToPurpleSeconds,
    };

    /// <summary>ChargeT from which letting go is more than a normal kick, and the seconds it takes to get there.</summary>
    public float UsefulAt => Version switch
    {
        SuperKickVersion.Bar    => 0.5f,
        SuperKickVersion.OneTap => 1f,
        _                       => ToRedSeconds / (ToRedSeconds + ToPurpleSeconds),
    };
    public float UsefulSeconds => ChargeTime * UsefulAt;

    public bool Charging { get; private set; }
    private float _chargeStart;
    private float _chargedUntil = -1f;
    private int   _chargedLevel;
    private SpriteRenderer _barBack, _barFill, _barMark;

    // Media barra, o rojo en la principal: noquea como el POW (valores del prefab del POW) y rompe bloques de un golpe.
    public const float HalfStunSeconds = 1.25f; // la mitad del POW (2,5 s)
    public static readonly Color HalfStunTint = new(0.6f, 0.6f, 0.75f, 1f);

    /// <summary>Seconds of the state left.</summary>
    public float TimeLeft => IsActive ? Remaining : 0f;

    /// <summary>0 = patada normal, 1 = media barra o rojo (noquea, rompe bloques), 2 = llena o morado (mata).</summary>
    public int ChargedLevel => IsActive && Time.time <= _chargedUntil ? _chargedLevel : 0;

    /// <summary>How full the bar is, 0 to 1.</summary>
    public float ChargeT => Charging ? Mathf.Clamp01((Time.time - _chargeStart) / ChargeTime) : 0f;

    public void StartCharge()
    {
        if (!IsActive || _lastPunch) return;
        Charging     = true;
        _chargeStart = Time.time;
    }

    /// <summary>Suelta la carga y devuelve su nivel (0, 1 media barra, 2 llena).</summary>
    public int ReleaseCharge()
    {
        float t = ChargeT;
        int level = !IsActive ? 0 : t >= 1f ? 2 : t >= UsefulAt ? 1 : 0;
        Charging      = false;
        _chargedLevel = level;
        _chargedUntil = level > 0 ? Time.time + ChargedWindow : -1f;
        if (Movement != null) Movement.ChargeSpeedMultiplier = 1f;
        return level;
    }

    private void LateUpdate()
    {
        if (Time.deltaTime <= 0f) return; // en pausa el Animator no reescribe los huesos y el puño crecería sin parar

        if (IsActive && Charging && !Controller.IsMovementLocked && Controller.AnimController != null)
            Controller.AnimController.WindUp(Version == SuperKickVersion.Main ? Mathf.Sqrt(ChargeT) : ChargeT, // en rojo ya vibra bastante
                Mathf.Clamp01((Time.time - _chargeStart) / 0.12f)); // el brazo sube en 0,12 s

        DrawFlame();

        bool show = IsActive && Charging && Version == SuperKickVersion.Bar;
        if (!show)
        {
            if (_barBack != null) { _barBack.enabled = false; _barFill.enabled = false; _barMark.enabled = false; }
            return;
        }

        if (_barBack == null)
        {
            Sprite px = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            _barBack = MakeBar("SuperKickBarBack", px, new Color(0.12f, 0.08f, 0.2f, 1f), 460);
            _barFill = MakeBar("SuperKickBarFill", px, Color.white, 461);
            _barBack.transform.localScale = new Vector3(BarWidth + 0.12f, BarHeight + 0.12f, 1f);
            _barMark = MakeBar("SuperKickBarMark", px, Color.white, 462); // raya de la mitad
            _barMark.transform.localScale = new Vector3(0.05f, BarHeight + 0.12f, 1f);
        }

        float t = ChargeT;
        Vector3 p = transform.position + BarOffset;
        _barBack.enabled = _barFill.enabled = _barMark.enabled = true;
        _barBack.transform.position = p;
        _barMark.transform.position = p;
        _barFill.transform.localScale = new Vector3(BarWidth * t, BarHeight, 1f);
        _barFill.transform.position   = p + Vector3.left * (BarWidth * (1f - t) * 0.5f);
        // Prototipo: blanco, celeste y rojo sobre un marco oscuro. El amarillo y el naranja se perdían con el fondo beige.
        _barFill.color = t >= 1f ? Color.red : t >= 0.5f ? new Color(0.1f, 0.7f, 1f, 1f) : Color.white;
    }

    // ── Puño en llamas ────────────────────────────────────────────────────────
    // Prototipo: tres fuegos, uno por etapa. El guante de boxeo dice que tiene el ítem, cargue o no; el fuego sale
    // solo al cargar: va por delante y lo envuelve, transparente en el centro para que el guante se siga viendo. Al pasar a rojo y a morado, el guante y el fuego dan un salto de tamaño con un destello de
    // ese color. Al soltar, el golpe conserva el fuego de su etapa.
    private const float GloveSize = 0.72f;                          // tamaño del guante sin cargar; crece con el puño
    private const float FlameFit = 0.88f, FlameLow = 0.7f;          // fuego respecto al guante, y altura del amarillo al empezar
    private const float FistRed = 1.2f, FistPurple = 1.4f;          // cuánto crecen el guante y el fuego en rojo y en morado
    private const float JumpExtra = 0.5f, JumpSeconds = 0.18f;      // cuánto se pasa en el salto y lo que tarda en asentarse
    private const float FlashSize = 2.6f, FlameFps = 12f, FlameFadeSeconds = 0.15f;

    // Aviso de que se acaba el ítem: el guante y el fuego parpadean cada vez más rápido. Cambia el brillo y el tamaño, nunca el color,
    // para que se siga leyendo la etapa. Parpadeos por segundo al empezar el aviso y al terminar.
    private const float EndWarnSeconds = 3f, EndBlinkFrom = 2.5f, EndBlinkTo = 9f;
    private const float EndBlinkAlpha = 0.2f, EndBlinkSize = 0.75f;

    private Sprite[] _chargingFlame, _stunFlame, _killFlame;
    private Sprite   _smoke, _gloveSprite;
    private static Sprite _redFlash, _purpleFlash;
    private SpriteRenderer _flame, _flash, _glove;
    private int   _stage;   // 0 amarillo, 1 rojo, 2 morado
    private float _stageAt;

    private void DrawFlame()
    {
        bool  main  = IsActive && Version == SuperKickVersion.Main && !Controller.IsMovementLocked && Controller.AnimController != null;
        float t     = ChargeT;
        bool  punch = main && !Charging && ChargedLevel > 0;

        int stage = punch ? ChargedLevel : !main || !Charging ? 0 : t >= 1f ? 2 : t >= UsefulAt ? 1 : 0;
        if (stage != _stage) { _stage = stage; _stageAt = Time.time; }

        // El salto: 1 al entrar a la etapa y baja a 0. Al golpear, todo se achica al final.
        float jump = stage > 0 ? 1f - Mathf.Clamp01((Time.time - _stageAt) / JumpSeconds) : 0f;
        float fade = punch ? Mathf.Clamp01((_chargedUntil - Time.time) / FlameFadeSeconds) : 1f;
        if (stage > 0)
            Controller.AnimController.EnlargeFist(Mathf.Lerp(1f, (stage == 2 ? FistPurple : FistRed) + JumpExtra * jump, fade));

        float warned = EndWarnSeconds - RenderRemaining; // segundos desde que empezó el aviso
        bool  dim    = !punch && warned > 0f
                    && Mathf.Repeat(warned * (EndBlinkFrom + (EndBlinkTo - EndBlinkFrom) * 0.5f * warned / EndWarnSeconds), 1f) > 0.5f;
        var   tone   = new Color(1f, 1f, 1f, dim ? EndBlinkAlpha : 1f);

        // El guante también se ve aturdido o pegado en el moco: sigue teniendo el ítem.
        bool gloved = IsActive && Version == SuperKickVersion.Main && Controller.AnimController != null && !Controller.InTransit;
        if (_glove == null && gloved) _glove = MakeBar("SuperKickGlove", _gloveSprite, Color.white, 455);
        if (_glove != null)
        {
            _glove.enabled = gloved;
            _glove.color   = tone;
            if (gloved) Controller.AnimController.FitToFist(_glove.transform, GloveSize);
        }

        Vector3? fist = main ? Controller.AnimController.FistPosition : null;
        Sprite[] frames = stage == 2 ? _killFlame : stage == 1 ? _stunFlame : _chargingFlame;
        bool burning  = fist != null && gloved && frames != null && frames.Length > 0 && (Charging || punch);
        if (!burning)
        {
            if (_flame != null) _flame.enabled = _flash.enabled = false;
            return;
        }

        if (_flame == null)
        {
            _flame = MakeBar("SuperKickFlame", null, Color.white, 457);
            _flash = MakeBar("SuperKickFlash", null, Color.white, 456);
        }
        if (_redFlash == null)
        {
            _redFlash    = MakeFlashSprite(new Color(1f, 0.12f, 0.05f));
            _purpleFlash = MakeFlashSprite(new Color(0.5f, 0.1f, 1f));
        }

        // El fuego mide siempre lo que el guante: así lo sigue en los saltos de tamaño y nunca lo tapa ni se le queda chico.
        float size = Mathf.Abs(_glove.transform.localScale.x) * FlameFit * fade;
        float tall = stage == 0 ? Mathf.Lerp(FlameLow, 1f, t / UsefulAt) : 1f;
        if (dim) size *= EndBlinkSize;
        _flame.color   = tone;
        _flame.enabled = true;
        _flame.sprite  = frames[(int)(Time.time * FlameFps) % frames.Length];
        _flame.transform.position   = fist.Value;
        _flame.transform.localScale = new Vector3(size, size * tall, 1f);

        _flash.enabled = jump > 0f;
        _flash.sprite  = stage == 2 ? _purpleFlash : _redFlash;
        _flash.transform.position   = fist.Value;
        _flash.transform.localScale = Vector3.one * (FlashSize * jump);
    }

    /// <summary>Se acabó el ítem: el guante desaparece con tres bocanadas de humo que suben.</summary>
    private void PuffSmoke()
    {
        Vector3? fist = Controller.AnimController != null ? Controller.AnimController.FistPosition : null;
        if (_smoke == null || fist == null) return;
        for (int i = 0; i < 3; i++)
        {
            SpriteRenderer puff = SpriteFlipbook.SpawnSprite("SuperKickSmoke", _smoke, fist.Value + new Vector3((i - 1) * 0.15f, 0f, 0f),
                                                             0.2f, SortingLayer.NameToID("Characters"), 458);
            float seconds = 0.5f + 0.12f * i;
            puff.transform.DOScale(0.5f + 0.1f * i, seconds).SetEase(Ease.OutQuad).SetLink(puff.gameObject);
            puff.transform.DOMove(puff.transform.position + new Vector3((i - 1) * 0.25f, 0.6f + 0.25f * i, 0f), seconds).SetEase(Ease.OutQuad).SetLink(puff.gameObject);
            puff.DOFade(0f, seconds).SetEase(Ease.InQuad).SetLink(puff.gameObject).OnComplete(() => Destroy(puff.gameObject));
        }
    }

    // Estrella de cuatro puntas: centro blanco y borde del color de la etapa.
    private static Sprite MakeFlashSprite(Color edge)
    {
        const int size = 128;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = Mathf.Abs((x + 0.5f) / size * 2f - 1f), v = Mathf.Abs((y + 0.5f) / size * 2f - 1f);
                float heat = 1f - (Mathf.Sqrt(u) + Mathf.Sqrt(v));                         // las puntas
                heat = Mathf.Max(heat, 1f - Mathf.Sqrt(u * u + v * v) / 0.45f);            // el centro redondo
                Color c = Color.Lerp(edge, Color.white, Mathf.InverseLerp(0.15f, 0.45f, heat));
                c.a = Mathf.InverseLerp(0f, 0.12f, heat);
                pixels[y * size + x] = c;
            }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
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
        if (_glove != null) Destroy(_glove.gameObject);
        if (_flame != null) Destroy(_flame.gameObject);
        if (_flash != null) Destroy(_flash.gameObject);
        if (_barBack != null) Destroy(_barBack.gameObject);
        if (_barFill != null) Destroy(_barFill.gameObject);
        if (_barMark != null) Destroy(_barMark.gameObject);
    }

    /// <summary>Starts (or refreshes) the state. Values come from SuperKickPickup.</summary>
    public void Activate(float duration, float impulseMultiplier, Color tint, SuperKickVersion version, Sprite[] chargingFlame, Sprite[] stunFlame, Sprite[] killFlame, Sprite smoke, Sprite glove)
    {
        // A charge left over from a round it died in must not come back full.
        if (Version != version) EndState(); // de una versión a la otra: sin restos de la anterior
        if (!IsActive) Charging = false;
        Version        = version;
        _chargingFlame = chargingFlame;
        _stunFlame     = stunFlame;
        _killFlame     = killFlame;
        _smoke         = smoke;
        _gloveSprite   = glove;
        _lastPunch = false;

        ImpulseMultiplier = impulseMultiplier;

        BeginState(duration, tint);
    }

    protected override void OnTick()
    {
        float t = ChargeT;
        Movement.ChargeSpeedMultiplier = !Charging ? 1f : Version switch
        {
            SuperKickVersion.Bar    => t >= 0.5f ? ChargeSpeed : 1f,
            SuperKickVersion.OneTap => ChargeSpeed,
            _                       => t >= 1f ? PurpleSpeed : t >= UsefulAt ? RedSpeed : YellowSpeed,
        };

        if (AutoCharge && Charging && ChargeT >= 1f) Controller.ThrowChargedKick(this);
    }

    protected override void OnStateExpired()
    {
        float busy = !AutoCharge ? 0f
                   : Charging    ? AutoWindUp - (Time.time - _chargeStart) + ChargedWindow
                                 : _chargedUntil - Time.time;
        if (busy > 0f && !_lastPunch)
        {
            _lastPunch = true;
            Remaining  = busy;
            return;
        }
        if (Version == SuperKickVersion.Main) PuffSmoke();
        EndState();
    }

    protected override void OnStateStarted()
    {
        if (!AutoCharge || Controller.Skin == null || Controller.Skin.ColorSlot < 0) return;
        _ownColor = Controller.Skin.ColorSlot;
        SetPurple(true);
    }

    protected override void OnStateEnded()
    {
        Movement.ChargeSpeedMultiplier = 1f;
        if (_glove != null) _glove.enabled = false; // al morir no espera al siguiente LateUpdate
        if (_flame != null) _flame.enabled = _flash.enabled = false;
        if (_purple) SetPurple(false);
        _ownColor = -1;
    }

    private void SetPurple(bool on)
    {
        if (_ownColor < 0 || on == _purple) return;
        _purple = on;
        Controller.Skin.SetColor(on ? PinkSlot : _ownColor);
    }

    protected override void OnRender()
    {
        float remaining = RenderRemaining;
        if (remaining <= BlinkWindow)
        {
            bool on = Mathf.Repeat(remaining, BlinkPeriod) > BlinkPeriod * 0.5f;
            SetTintVisible(on);
            SetPurple(on);
        }
    }
}
