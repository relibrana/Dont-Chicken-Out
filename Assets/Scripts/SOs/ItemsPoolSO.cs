using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Weighted item pool for capsule rewards — the "Distribución" balance lever
/// from the item catalog. Weights per third of the view (GDD, asignación de
/// ítem, nov 2026): the item is decided when the capsule breaks, by the third
/// the breaker is in. Items with no per-third weights use the flat chance.
/// </summary>
[CreateAssetMenu(fileName = "ItemsPool")]
public class ItemsPoolSO : ScriptableObject
{
    public List<ItemData> items;

    [Tooltip("Prototipo: tabla de fondo de cada casilla de la ruleta (ItemRouletteHUD).")]
    public Sprite slotFrame;

    /// <summary>Prototipo: icono de un ítem del pool para la ruleta.</summary>
    public Sprite IconOf(GameObject prefab, ChickenSkin skin)
    {
        foreach (ItemData item in items)
            if (item != null && item.prefab == prefab) return item.IconFor(skin);
        return null;
    }

    /// <summary>Rolls a prefab using the flat weights. Null if the pool is empty.</summary>
    public GameObject GetWeightedPrefab() => GetWeightedPrefab(-1);

    /// <summary>
    /// Rolls a prefab for a third of the view (0 bottom, 1 middle, 2 top;
    /// GameplayCamera.ViewThird). -1 = flat weights. Null if the pool is empty.
    /// </summary>
    private static readonly string[] SandboxItems = { };
    private static int _sandboxTurn;

    public GameObject GetWeightedPrefab(int viewThird)
    {
        if (items == null || items.Count == 0) return null;

        // Prototipo (sandbox): si la lista SandboxItems tiene nombres de prefab, salen por turnos solo esos. Vacía = reparto normal.
        string forced = SandboxItems.Length > 0 ? SandboxItems[_sandboxTurn++ % SandboxItems.Length] : null;
        foreach (ItemData item in items)
            if (item?.prefab != null && item.prefab.name == forced) return item.prefab;

        if (ItemTestFilter.Active)
        {
            GameObject filtered = GetFiltered(viewThird);
            if (filtered != null) return filtered;
        }

        float totalWeight = 0f;
        foreach (ItemData item in items) totalWeight += item.Weight(viewThird);

        if (totalWeight <= 0f) return items[0].prefab;

        float randomValue = Random.Range(0f, totalWeight);
        float processedWeight = 0f;

        foreach (ItemData item in items)
        {
            processedWeight += item.Weight(viewThird);
            if (randomValue <= processedWeight)
                return item.prefab;
        }

        return items[items.Count - 1].prefab;
    }

    /// <summary>
    /// Editor testing (ItemTestFilter): only the allowed items, by their weight
    /// in this third, or evenly if none of them has weight here. Null = no
    /// allowed item at all (the normal roll goes on).
    /// </summary>
    private GameObject GetFiltered(int viewThird)
    {
        int allowed = 0;
        float total = 0f;
        foreach (ItemData item in items)
        {
            if (item?.prefab == null || !ItemTestFilter.Allows(item.prefab)) continue;
            allowed++;
            total += item.Weight(viewThird);
        }
        if (allowed == 0) return null;

        bool even  = total <= 0f;
        float roll = Random.Range(0f, even ? allowed : total);
        float sum  = 0f;
        GameObject last = null;
        foreach (ItemData item in items)
        {
            if (item?.prefab == null || !ItemTestFilter.Allows(item.prefab)) continue;
            last = item.prefab;
            sum += even ? 1f : item.Weight(viewThird);
            if (roll <= sum) return item.prefab;
        }
        return last;
    }
}

[System.Serializable]
public class ItemData
{
    public GameObject prefab;

    [Tooltip("Prototipo: icono en la ruleta. Vacío = la parte del pollito de abajo o, si no hay, el sprite del ítem.")]
    public Sprite icon;
    [Tooltip("Prototipo: ítems sin arte propio usan una parte del pollito (categoría y etiqueta de Player_Colors).")]
    public string skinCategory, skinLabel;

    public Sprite IconFor(ChickenSkin skin)
    {
        if (icon != null) return icon;
        Sprite part = skin != null && !string.IsNullOrEmpty(skinCategory) ? skin.PartSprite(skinCategory, skinLabel) : null;
        if (part != null) return part;
        return prefab.TryGetComponent(out HoldableItem holdable) ? holdable.Icon : null;
    }

    [Range(0, 100), Tooltip("Peso plano (sin tercios). Solo se usa si los tres pesos por tercio están a 0.")]
    public float chance;

    [Header("Peso por tercio de la cámara")]
    [Range(0, 100)] public float bottomChance;
    [Range(0, 100)] public float middleChance;
    [Range(0, 100)] public float topChance;

    private bool HasThirds => bottomChance > 0f || middleChance > 0f || topChance > 0f;

    public float Weight(int viewThird)
    {
        if (viewThird < 0 || !HasThirds) return chance;
        return viewThird == 0 ? bottomChance : viewThird == 1 ? middleChance : topChance;
    }
}
