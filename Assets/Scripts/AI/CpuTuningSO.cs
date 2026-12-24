using UnityEngine;

/// <summary>
/// Optional: the 5 CPU levels as an asset, to tune without touching code.
/// Assign it to PlayersManager; without one the CPU uses CpuLevels.Defaults.
/// A new asset starts as a copy of that table.
/// </summary>
[CreateAssetMenu(fileName = "CpuTuning", menuName = "Don't Chicken Out/CPU Tuning")]
public sealed class CpuTuningSO : ScriptableObject
{
    [Tooltip("Nivel 1 a 5, en orden.")]
    public CpuLevelSettings[] levels = (CpuLevelSettings[])CpuLevels.Defaults.Clone();

    private void Reset() => levels = (CpuLevelSettings[])CpuLevels.Defaults.Clone();
}
