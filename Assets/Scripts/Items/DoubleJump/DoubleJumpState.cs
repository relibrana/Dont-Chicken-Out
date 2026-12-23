using UnityEngine;

/// <summary>
/// Doble salto (item catalog #10). While active the player can jump once in
/// mid-air. In repeatable mode the air jump recharges on every landing; in
/// single-use mode the state grants exactly one air jump (doc leaves this open,
/// so both are supported via the pickup toggle).
/// </summary>
public sealed class DoubleJumpState : PlayerItemState
{
    protected override string Label => "Double Jump";

    // Prototipo: el estado se ve como un contorno brillante, no como un tinte (el celeste se confundía con otro jugador).
    protected override bool UsesTint => false;

    private float _airJumpMultiplier = 1f;
    private bool  _repeatable;
    private bool  _subscribed;

    public void Activate(float duration, float airJumpMultiplier, bool repeatable, Color tint)
    {
        _airJumpMultiplier = airJumpMultiplier;
        _repeatable        = repeatable;
        _blinkOff          = false;

        BeginState(duration, tint);
    }

    protected override void OnStateStarted()
    {
        Movement.AirJumpsRemaining = 1;
        Movement.AirJumpMultiplier = _airJumpMultiplier;
        SetOutline(true);

        if (_repeatable && !_subscribed)
        {
            Movement.OnGroundedChanged += HandleGroundedChanged;
            _subscribed = true;
        }
    }

    protected override void OnStateEnded()
    {
        Movement.AirJumpsRemaining = 0;
        Movement.AirJumpMultiplier = 1f;
        SetOutline(false);

        if (_subscribed)
        {
            Movement.OnGroundedChanged -= HandleGroundedChanged;
            _subscribed = false;
        }
    }

    // Prototipo: los últimos 2 s el contorno parpadea, para que se vea que se acaba (como el pollo metálico).
    private const float BlinkWindow = 2f;
    private const float BlinkPeriod = 0.15f;
    private bool _blinkOff;

    protected override void OnRender()
    {
        bool off = RenderRemaining < BlinkWindow && Mathf.FloorToInt(RenderRemaining / BlinkPeriod) % 2 == 1;
        if (off == _blinkOff) return;
        _blinkOff = off;
        SetOutline(!off);
    }

    // Prototipo: óvalo alrededor del pollo, una línea ancha y suave (el brillo) y otra fina encima. No es arte final.
    private static readonly Color OutlineColor = new(0.78f, 1f, 0.35f, 1f);
    private static readonly Vector2 OutlineRadius = new(0.78f, 1.15f);
    private const int OutlinePoints = 40;
    private static Material _outlineMaterial;
    private LineRenderer[] _outline;

    private void SetOutline(bool visible)
    {
        if (_outline == null)
        {
            if (!visible) return;
            _outline = new[] { MakeOutline(0.26f, 0.35f, 455), MakeOutline(0.08f, 1f, 456) };
        }
        foreach (LineRenderer line in _outline)
            if (line != null) line.enabled = visible;
    }

    private LineRenderer MakeOutline(float width, float alpha, int order)
    {
        if (_outlineMaterial == null) _outlineMaterial = new Material(Shader.Find("Sprites/Default"));

        var line = new GameObject("DoubleJumpOutline").AddComponent<LineRenderer>();
        line.transform.SetParent(transform, false);
        line.useWorldSpace    = false;
        line.loop             = true;
        line.positionCount    = OutlinePoints;
        line.startWidth       = line.endWidth = width;
        line.sharedMaterial   = _outlineMaterial;
        line.sortingLayerName = "Characters";
        line.sortingOrder     = order;
        line.startColor       = line.endColor = new Color(OutlineColor.r, OutlineColor.g, OutlineColor.b, alpha);
        for (int i = 0; i < OutlinePoints; i++)
        {
            float a = 2f * Mathf.PI * i / OutlinePoints;
            line.SetPosition(i, new Vector3(Mathf.Cos(a) * OutlineRadius.x, Mathf.Sin(a) * OutlineRadius.y - 0.05f));
        }
        return line;
    }

    private void HandleGroundedChanged(bool grounded)
    {
        if (grounded && IsActive)
            Movement.AirJumpsRemaining = 1;
    }
}
