using UnityEngine;

/// <summary>
/// Capsule reward for the "Súper patada" item (catalog #1). Applied instantly on
/// pickup — the player keeps their held block. Every serialized value is a
/// tuning knob from the doc's "por validar en test" list.
/// </summary>
public sealed class SuperKickPickup : MonoBehaviour, IInstantItem
{
    [Header("Súper patada")]
    [SerializeField, Min(0.5f), Tooltip("Duración del estado. Rango del doc: 3 a 5 segundos.")]
    private float duration = 4f;

    [SerializeField, Min(1f), Tooltip("Multiplicador de fuerza de la patada contra objetos pateables (discos, bombas...).")]
    private float impulseMultiplier = 1.5f;

    [SerializeField, Tooltip("Tinte placeholder del portador mientras dura el estado (visual final por definir).")]
    private Color carrierTint = new Color(1f, 0.28f, 0.22f, 1f);

    [SerializeField, Tooltip("Prototipo: Main es la que va al juego; Bar y OneTap son las alternativas 1 y 2.")]
    private SuperKickVersion version;

    public SuperKickVersion Version => version;

    [SerializeField, Tooltip("Fuego del puño, solo en la versión Main: amarillo al empezar, rojo cuando ya aturde, morado cuando ya mata. El pivote es el centro del puño. Placeholder hecho con IA, no es de Arte.")]
    private Sprite[] chargingFlame;
    [SerializeField] private Sprite[] stunFlame;
    [SerializeField] private Sprite[] killFlame;
    [SerializeField, Tooltip("Humo que suelta el puño al acabarse el ítem.")] private Sprite smoke;
    [SerializeField, Tooltip("Guante que lleva en el puño mientras dure el ítem. Placeholder hecho con IA, no es de Arte.")] private Sprite glove;

    public void Apply(PlayerController player)
    {
        if (!player.TryGetComponent(out SuperKickState state))
            state = player.gameObject.AddComponent<SuperKickState>();

        state.Activate(duration, impulseMultiplier, carrierTint, version, chargingFlame, stunFlame, killFlame, smoke, glove);
    }
}
