using UnityEngine;

/// <summary>
/// The chicken's item slot (GDD, usar ítem, nov 2026): one manual item at a
/// time, kept apart from the piece in hand and used with its own button
/// (UseItem). Everyone sees which one it is: its icon floats over the head
/// until it is spent.
///
/// Prototype (dec 2026): every item waits here, after a roulette; none is automatic.
/// Breaking a capsule with an item already in the slot keeps the old one and
/// loses the new one. The item is lost on death and at the round reset.
///
/// Using it takes the item from the pool: self-state items apply to the chicken,
/// the rest go in front of it and run their normal PlaceHoldable (throw,
/// teleport, POW countdown).
/// </summary>
public sealed class PlayerItemSlot : MonoBehaviour
{
    [Tooltip("Dónde va el icono respecto al pollo: sobre la cabeza, por encima de la etiqueta 'Player N'.")]
    [SerializeField] private Vector3 iconOffset = new(0f, 2.3f, 0f);

    [Tooltip("Alto del icono en unidades de mundo.")]
    [SerializeField, Min(0.1f)] private float iconHeight = 0.6f;

    private PlayerController _player;
    private SpriteRenderer   _icon;

    // ── Prototipo (ruleta de ítems) ──────────────────────────────────────────
    // Romper un huevo ya no da el ítem al momento: gira la ruleta (la dibuja ItemRouletteHUD) y al
    // parar queda guardado. TODOS se activan con el botón de ítem, también los que antes eran
    // automáticos (súper patada, doble salto, metálico, papa, yunque). Se guarda el prefab y el
    // objeto sale del pool al usarlo; antes un ítem guardado podía volver a salir del pool.
    private const float SpinSeconds = 1.8f;
    private const int   SpinSteps   = 18; // iconos que pasan antes de parar

    private GameObject _pending;
    private float      _spinTime;
    private readonly System.Collections.Generic.List<Sprite> _reel = new();

    /// <summary>Prefab of the item waiting to be used, null if the slot is empty or still spinning.</summary>
    public GameObject Held { get; private set; }
    public Sprite HeldIcon { get; private set; }
    public bool  IsSpinning   => _pending != null;
    public float SpinProgress => Mathf.Clamp01(_spinTime / SpinSeconds);
    public System.Collections.Generic.IReadOnlyList<Sprite> Reel => _reel;

    private void Awake() => _player = GetComponent<PlayerController>();

    private void OnDestroy()
    {
        if (_icon != null) Destroy(_icon.gameObject);
    }

    private void LateUpdate()
    {
        if (_icon == null) return;

        bool show = Held != null && _player != null && _player.IsAlive && !_player.InTransit;
        _icon.enabled = show;
        if (show) _icon.transform.position = transform.position + iconOffset;
    }

    private void FixedUpdate()
    {
        if (_pending == null) return;
        _spinTime += Time.fixedDeltaTime;
        if (_spinTime < SpinSeconds) return;

        Held     = _pending;
        _pending = null;
        HeldIcon = _reel[_reel.Count - 1];
        ShowIcon(HeldIcon);
    }

    /// <summary>Starts the roulette that ends in this item. False (item lost) if the slot is taken or spinning.</summary>
    public bool TryGive(GameObject prefab)
    {
        if (prefab == null || Held != null || _pending != null) return false;

        _pending  = prefab;
        _spinTime = 0f;

        ItemsPoolSO pool = GameManager.instance.poolManager.itemsPool;
        ChickenSkin skin = _player.Skin;
        _reel.Clear();
        var icons = new System.Collections.Generic.List<Sprite>();
        if (pool != null)
            foreach (ItemData item in pool.items)
                if (item?.prefab != null) icons.Add(item.IconFor(skin));
        int start = icons.Count > 0 ? Random.Range(0, icons.Count) : 0;
        for (int i = 0; i < SpinSteps && icons.Count > 0; i++) _reel.Add(icons[(start + i) % icons.Count]);
        _reel.Add(pool != null ? pool.IconOf(prefab, skin) : null);
        return true;
    }

    /// <summary>Uses the item in the slot from the chicken's hand. False if the slot is empty or still spinning.</summary>
    public bool TryUse(Vector3 handPosition, float facingSign)
    {
        if (Held == null) return false;

        GameObject obj = GameManager.instance.poolManager.GetPooledItem(Held, handPosition);
        Held = null;

        if (obj.TryGetComponent(out IInstantItem instant))
        {
            instant.Apply(_player);
            obj.SetActive(false);
            return true;
        }

        HoldableItem item = obj.GetComponent<HoldableItem>();
        item.transform.localScale = new Vector3(Mathf.Sign(facingSign == 0f ? 1f : facingSign), 1f, 1f);
        item.SetOwner(_player);
        item.StartHold();
        item.PlaceHoldable();
        return true;
    }

    /// <summary>Loses the item, or the one still spinning (death, round reset).</summary>
    public void Clear()
    {
        Held     = null;
        _pending = null;
    }

    private void ShowIcon(Sprite sprite)
    {
        if (_icon == null)
        {
            var go = new GameObject($"ItemIcon_{name}");
            _icon = go.AddComponent<SpriteRenderer>();
            _icon.sortingLayerName = "Characters";
            _icon.sortingOrder     = 450; // over the chickens, under nothing that matters
        }

        _icon.sprite = sprite;
        float size = VisibleSize(sprite);
        _icon.transform.localScale = Vector3.one * (size > 0.0001f ? iconHeight / size : 1f);
        _icon.transform.position   = transform.position + iconOffset;
    }

    /// <summary>
    /// The larger side of what is actually drawn (the tight mesh), not the
    /// frame: the bomb's frames are 512 px for the explosion but the bomb
    /// itself is ~93 px, so sizing by the frame left its icon tiny.
    /// </summary>
    private static float VisibleSize(Sprite sprite)
    {
        if (sprite == null) return 0f;

        Vector2[] vertices = sprite.vertices;
        if (vertices == null || vertices.Length == 0)
            return Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y);

        Vector2 min = vertices[0], max = vertices[0];
        foreach (Vector2 v in vertices)
        {
            min = Vector2.Min(min, v);
            max = Vector2.Max(max, v);
        }
        return Mathf.Max(max.x - min.x, max.y - min.y);
    }
}
