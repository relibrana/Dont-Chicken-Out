using UnityEngine;

/// <summary>
/// Papa caliente capsule reward (item catalog #6). All values
/// are tuning knobs from the doc's "por validar en test" list.
/// </summary>
public sealed class HotPotatoPickup : MonoBehaviour, IInstantItem
{
    [Header("Papa caliente")]
    [SerializeField, Min(2f), Tooltip("Duración del temporizador. Se conserva al transferirse.")]
    private float fuseSeconds = 8f;

    [SerializeField, Min(1f), Tooltip("Multiplicador de velocidad lateral del portador.")]
    private float speedMultiplier = 1.3f;

    [Header("Visual")]
    [SerializeField, Tooltip("El ovni que persigue al portador y se lo lleva.")]
    private HotPotatoVisual visualPrefab;

    [SerializeField, Tooltip("Dónde va el ovni respecto al portador. Por encima de la etiqueta 'Player N' (+1,6).")]
    private Vector3 visualOffset = new Vector3(0f, 2.25f, 0f);

    public void Apply(PlayerController player)
    {
        if (!player.TryGetComponent(out HotPotatoState state))
            state = player.gameObject.AddComponent<HotPotatoState>();

        state.Activate(
            fuseSeconds,
            speedMultiplier,
            visualPrefab,
            visualOffset);
    }
}
