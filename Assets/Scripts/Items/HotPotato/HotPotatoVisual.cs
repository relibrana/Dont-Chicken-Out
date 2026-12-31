using System.Collections;
using UnityEngine;

/// <summary>
/// Prototipo (dic 2026): el ovni de la papa caliente. Reemplaza a la papa-bomba con número, que se confundía con la
/// bomba. PLACEHOLDER dibujado en SVG con IA (Sprites/NewArt/Ovni), no es de Arte.
///
/// Flota sobre el portador y avisa por etapas: una luz verde, dos amarillas, tres rojas con el rayo asomando. Al
/// patear a otro vuela hacia él. Al final abre el rayo, se lleva al portador (el cuerpo lo sube ChickenSkin) y se va.
///
/// Presentation only: HotPotatoState owns the fuse, the transfer and the death. It follows the carrier instead of
/// being parented to it so the chicken's facing flip (negative scale) never mirrors it.
/// </summary>
public sealed class HotPotatoVisual : MonoBehaviour
{
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Tooltip("Una cara por etapa: tranquilo, curioso, hambriento.")]
    private Sprite[] stages;
    [SerializeField] private Sprite lightSprite;
    [SerializeField, Tooltip("Pivote arriba al centro.")]
    private Sprite beamSprite;

    // Perillas. Parte gastada del tiempo en la que empiezan las etapas 2 y 3 (de 8 s: a los 3,2 y a los 6).
    private const float Stage2At = 0.4f, Stage3At = 0.75f;
    private const float LeaveSeconds = 0.45f;

    // El secuestro: el rayo lo atrapa, lo sube, el ovni se hunde con el peso y se va con él colgando.
    public  const float CatchSeconds = 0.3f, LiftSeconds = 0.7f;
    private const float WeighSeconds = 0.2f, CarrySeconds = 1f;
    /// <summary>From the beam opening until it is gone with the chicken.</summary>
    public  const float AbductionSeconds = CatchSeconds + LiftSeconds + WeighSeconds + CarrySeconds;
    private const float RiseToLift   = 1.15f; // el ovni se aparta hacia arriba, para que se vea subir al pollito
    private const int   BehindAll    = -1000; // el rayo, detrás de los pollitos: el atrapado se tiene que ver limpio

    /// <summary>Under the hull: where the head of whoever it carries hangs from.</summary>
    public Vector3 HangPoint => transform.TransformPoint(0f, -0.35f, 0f);
    private const float WarnHz = 2.5f;       // parpadeo de la última etapa: por debajo de 3 por segundo, por fotosensibilidad

    private static readonly Color[]   StageColors = { new(0.35f, 1f, 0.42f), new(1f, 0.82f, 0.24f), new(1f, 0.2f, 0.16f) };
    private static readonly Vector3[] LightSpots  = { new(-0.47f, -0.2f), new(0f, -0.24f), new(0.47f, -0.2f) };
    private static readonly Vector3   BeamSpot    = new(0f, -0.4f);

    private readonly SpriteRenderer[] _lights = new SpriteRenderer[3];
    private SpriteRenderer _beam;
    private Transform _carrier;
    private Vector3   _offset, _anchor, _velocity;
    private float     _smooth = FollowSmooth, _pop, _warn;
    private int       _stage;
    private bool      _leaving;

    private const float FollowSmooth = 0.03f, HandOffSmooth = 0.1f;

    public static HotPotatoVisual Spawn(HotPotatoVisual prefab, Transform carrier, Vector3 offset)
    {
        if (prefab == null || carrier == null) return null;

        HotPotatoVisual visual = Instantiate(prefab);
        visual._carrier = carrier;
        visual._offset  = offset;
        visual._anchor  = carrier.position + offset + Vector3.up * 1.5f; // llega bajando
        visual.transform.position = visual._anchor;
        visual._smooth  = HandOffSmooth;
        return visual;
    }

    private void Awake()
    {
        for (int i = 0; i < _lights.Length; i++)
        {
            _lights[i] = MakePart("Light", lightSprite, LightSpots[i], 1);
            _lights[i].enabled = i == 0;
            _lights[i].color   = StageColors[0];
        }
        _beam = MakePart("Beam", beamSprite, BeamSpot, -1);
        _beam.enabled = false;
    }

    private SpriteRenderer MakePart(string partName, Sprite sprite, Vector3 at, int order)
    {
        var part = new GameObject(partName).AddComponent<SpriteRenderer>();
        part.transform.SetParent(transform, false);
        part.transform.localPosition = at;
        part.sprite         = sprite;
        part.sortingLayerID = spriteRenderer.sortingLayerID;
        part.sortingOrder   = spriteRenderer.sortingOrder + order;
        return part;
    }

    /// <summary>It was passed with a kick: it flies over to the new carrier.</summary>
    public void Follow(Transform carrier)
    {
        _carrier = carrier;
        _smooth  = HandOffSmooth;
    }

    /// <summary><paramref name="urgency"/> goes 0 to 1 over the whole fuse window, so a hand-off keeps the stage.</summary>
    public void SetUrgency(float urgency)
    {
        if (_leaving) return;

        int stage = urgency >= Stage3At ? 2 : urgency >= Stage2At ? 1 : 0;
        if (stage != _stage)
        {
            _stage = stage;
            _pop   = 1f;
            _warn  = 0f;
            if (stage < stages.Length) spriteRenderer.sprite = stages[stage];
        }

        _warn += Time.deltaTime;
        float glow = stage == 2 ? 0.5f + 0.5f * Mathf.Cos(_warn * 2f * Mathf.PI * WarnHz) : 1f;
        for (int i = 0; i < _lights.Length; i++)
        {
            _lights[i].enabled = i <= stage;
            _lights[i].color   = Fade(StageColors[stage], Mathf.Lerp(0.35f, 1f, glow));
        }
        _beam.enabled = stage == 2;
        _beam.color   = Fade(Color.white, Mathf.Lerp(0.1f, 0.4f, glow));
    }

    private void LateUpdate()
    {
        if (_leaving || _carrier == null || Time.deltaTime <= 0f) return;

        _smooth = Mathf.MoveTowards(_smooth, FollowSmooth, Time.deltaTime * 0.2f);
        _anchor = Vector3.SmoothDamp(_anchor, _carrier.position + _offset, ref _velocity, _smooth);
        _pop    = Mathf.MoveTowards(_pop, 0f, Time.deltaTime * 5f);

        float t      = Time.time * 2f * Mathf.PI;
        float shake  = _stage == 2 ? 0.035f : _stage == 1 ? 0.01f : 0f;
        Vector3 bob  = new(Mathf.Sin(t * 17f) * shake, Mathf.Sin(t * 0.8f) * 0.07f + Mathf.Sin(t * 21f) * shake);
        float   tilt = Mathf.Clamp(-_velocity.x * 1.2f, -14f, 14f) + Mathf.Sin(t * 0.6f) * 3f;

        transform.SetPositionAndRotation(_anchor + bob, Quaternion.Euler(0f, 0f, tilt));
        transform.localScale = Vector3.one * (1f + 0.3f * _pop);
    }

    /// <summary>
    /// Time is up: the beam catches the carrier and the UFO leaves with them hanging (ChickenSkin moves the body).
    /// <paramref name="takesCarrier"/> false = too fat: it pulls, cannot, and leaves empty.
    /// </summary>
    public void Abduct(bool takesCarrier)
    {
        if (_leaving) return;
        StartCoroutine(AbductRoutine(_carrier != null ? _carrier.position + _offset : _anchor, takesCarrier));
    }

    private IEnumerator AbductRoutine(Vector3 above, bool takesCarrier)
    {
        _leaving = true;
        transform.localScale = Vector3.one;
        _beam.enabled      = true;
        _beam.color        = Color.white;
        _beam.sortingOrder = BehindAll;

        Vector3 from = transform.position, hover = above + Vector3.up * RiseToLift;
        const float pullEnds = CatchSeconds + LiftSeconds, end = pullEnds + WeighSeconds;
        for (float t = 0f; t < end; t += Time.deltaTime)
        {
            float lift  = Mathf.Clamp01((t - CatchSeconds) / LiftSeconds);
            float dip   = Mathf.Sin(Mathf.Clamp01((t - pullEnds) / WeighSeconds) * Mathf.PI) * 0.3f;
            float shake = Mathf.Sin(t * 2f * Mathf.PI * 14f) * (takesCarrier ? 0.03f : 0.09f);

            transform.position = Vector3.Lerp(from, hover, Mathf.SmoothStep(0f, 1f, t / CatchSeconds)) + new Vector3(shake, -dip);
            transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 2f * Mathf.PI * 1.5f) * 4f);
            _beam.transform.localScale = new Vector3(Mathf.Clamp01(t / 0.08f), takesCarrier ? Mathf.Lerp(1.55f, 0.8f, lift) : 1.55f, 1f);
            yield return null;
        }

        if (!takesCarrier)
        {
            yield return Leave();
            yield break;
        }

        // Toma impulso hacia abajo y sale disparado, con el pollito colgando.
        from = transform.position;
        for (float t = 0f; t < CarrySeconds; t += Time.deltaTime)
        {
            float k = t / CarrySeconds;
            transform.position = from + new Vector3(6f, 14f) * (k * k * (1.9f * k - 0.9f));
            transform.rotation = Quaternion.Euler(0f, 0f, -20f * k);
            yield return null;
        }
        Destroy(gameObject);
    }

    /// <summary>It leaves without taking anybody: the carrier died some other way, or the round was reset.</summary>
    public void Discard()
    {
        if (_leaving) return;
        if (isActiveAndEnabled) StartCoroutine(Leave());
        else Destroy(gameObject);
    }

    private IEnumerator Leave()
    {
        _leaving      = true;
        _beam.enabled = false;
        transform.rotation   = Quaternion.identity;
        transform.localScale = Vector3.one;

        Vector3 from = transform.position;
        for (float t = 0f; t < LeaveSeconds; t += Time.deltaTime)
        {
            float k = t / LeaveSeconds;
            transform.position   = from + new Vector3(3f, 14f) * (k * k);
            transform.localScale = new Vector3(1f - 0.4f * k, 1f + 0.3f * k, 1f);
            yield return null;
        }
        Destroy(gameObject);
    }

    private static Color Fade(Color c, float alpha) => new(c.r, c.g, c.b, alpha);
}
