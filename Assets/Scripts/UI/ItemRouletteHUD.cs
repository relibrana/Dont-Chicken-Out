using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Prototipo (ruleta de ítems tipo Mario Kart): una casilla por jugador arriba de la pantalla
/// ("P1" + icono). Al romper un huevo los iconos giran y frenan en el que toca; se queda ahí hasta
/// que el jugador lo usa. Solo dibuja: qué toca y cuándo termina lo decide PlayerItemSlot.
/// Se crea sola al entrar el primer jugador; no hay nada que montar en la escena.
/// </summary>
public sealed class ItemRouletteHUD : MonoBehaviour
{
    // Medidas sobre una pantalla de 1920x1080.
    private const float SlotWidth = 150f, SlotHeight = 130f, IconSize = 84f, Spacing = 300f, TopMargin = 18f;
    private const float PopSeconds = 0.3f, PopScale = 0.45f;

    private sealed class Entry
    {
        public PlayerController player;
        public RectTransform root;
        public CanvasGroup group;
        public Image current, next;
        public bool wasSpinning;
        public float landedAt = -10f;
    }

    private static ItemRouletteHUD _instance;
    private readonly List<Entry> _entries = new();
    private Canvas _canvas;

    public static void Register(PlayerController player)
    {
        if (_instance == null)
        {
            var go = new GameObject("ItemRouletteHUD", typeof(Canvas), typeof(CanvasScaler));
            _instance = go.AddComponent<ItemRouletteHUD>();
            _instance._canvas = go.GetComponent<Canvas>();
            _instance._canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
            _instance._canvas.sortingOrder = 50;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight  = 0.5f;
        }

        foreach (Entry e in _instance._entries) if (e.player == player) return;
        _instance.Add(player);
    }

    private void Add(PlayerController player)
    {
        var entry = new Entry { player = player };
        entry.root = Rect("P" + (player.playerIndex + 1), transform, new Vector2(SlotWidth, SlotHeight));
        entry.root.anchorMin = entry.root.anchorMax = entry.root.pivot = new Vector2(0.5f, 1f);
        entry.group = entry.root.gameObject.AddComponent<CanvasGroup>();

        ItemsPoolSO pool = GameManager.instance.poolManager.itemsPool;
        Image frame = Picture("Frame", entry.root, new Vector2(SlotWidth, SlotHeight));
        frame.sprite = pool != null ? pool.slotFrame : null;
        frame.type   = Image.Type.Sliced;
        frame.pixelsPerUnitMultiplier = 2.4f; // la tabla es grande: así sus puntas caben en la casilla
        if (frame.sprite == null) frame.color = new Color(0.25f, 0.13f, 0.07f, 0.85f);

        // La ventana recorta los iconos que entran y salen mientras gira.
        RectTransform window = Rect("Window", entry.root, new Vector2(SlotWidth - 24f, SlotHeight - 26f));
        window.gameObject.AddComponent<RectMask2D>();
        entry.current = Picture("Icon", window, Vector2.zero);
        entry.next    = Picture("NextIcon", window, Vector2.zero);
        entry.current.useSpriteMesh = entry.next.useSpriteMesh = true;

        RectTransform labelRect = Rect("Label", entry.root, new Vector2(90f, SlotHeight));
        labelRect.anchoredPosition = new Vector2(-SlotWidth * 0.5f - 48f, 0f);
        var label = labelRect.gameObject.AddComponent<TextMeshProUGUI>();
        label.text          = "P" + (player.playerIndex + 1);
        label.fontSize      = 56f;
        label.alignment     = TextAlignmentOptions.Right;
        label.color         = player.TagColor;
        label.raycastTarget = false;
        label.outlineWidth  = 0.25f;
        label.outlineColor  = new Color32(45, 22, 10, 255);

        _entries.Add(entry);
        Layout();
    }

    private void Layout()
    {
        _entries.Sort((a, b) => a.player.playerIndex.CompareTo(b.player.playerIndex));
        for (int i = 0; i < _entries.Count; i++)
            // +45: la etiqueta va a la izquierda, así el conjunto queda centrado.
            _entries[i].root.anchoredPosition = new Vector2((i - (_entries.Count - 1) * 0.5f) * Spacing + 45f, -TopMargin);
    }

    private void LateUpdate()
    {
        if (_entries.RemoveAll(e =>
            {
                if (e.player != null) return false;
                Destroy(e.root.gameObject);
                return true;
            }) > 0) Layout();

        GameManager game = GameManager.instance;
        bool paused = PauseManager.instance != null && PauseManager.instance.isPaused;
        _canvas.enabled = game != null && !paused && (game.gameState == GameState.Prepare || game.gameState == GameState.Game);
        if (!_canvas.enabled) return;

        foreach (Entry e in _entries) Draw(e);
    }

    private static void Draw(Entry e)
    {
        PlayerItemSlot slot = e.player.ItemSlot;
        bool full = slot.IsSpinning || slot.Held != null;
        e.group.alpha = !e.player.IsAlive ? 0.35f : full ? 1f : 0.7f;

        if (e.wasSpinning && !slot.IsSpinning && slot.Held != null) e.landedAt = Time.time;
        e.wasSpinning = slot.IsSpinning;

        if (!full)
        {
            e.current.enabled = e.next.enabled = false;
            return;
        }

        if (!slot.IsSpinning)
        {
            // Ya cayó: un saltito para que se note cuál tocó.
            float pop = Mathf.Clamp01(1f - (Time.time - e.landedAt) / PopSeconds);
            Place(e.current, slot.HeldIcon, 0f, 1f + PopScale * pop * pop);
            e.next.enabled = false;
            return;
        }

        // La tira de iconos baja rápido y frena hasta quedar justo en el último.
        IReadOnlyList<Sprite> reel = slot.Reel;
        float left = 1f - slot.SpinProgress;
        float pos  = (reel.Count - 1) * (1f - left * left * left);
        int   i    = Mathf.Min(Mathf.FloorToInt(pos), reel.Count - 1);
        float frac = pos - i;
        Place(e.current, reel[i], -frac * SlotHeight, 1f);
        if (i + 1 < reel.Count) Place(e.next, reel[i + 1], (1f - frac) * SlotHeight, 1f);
        else e.next.enabled = false;
    }

    /// <summary>
    /// Ajusta el icono por lo que se ve de verdad (la malla), no por el tamaño del frame: el de la
    /// bomba mide 512 px por la explosión y la bomba en sí ocupa unos 93.
    /// </summary>
    private static void Place(Image image, Sprite sprite, float y, float scale)
    {
        image.enabled = sprite != null;
        if (sprite == null) return;
        image.sprite = sprite;

        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        foreach (Vector2 v in sprite.vertices) { min = Vector2.Min(min, v); max = Vector2.Max(max, v); }
        float k = IconSize * scale / Mathf.Max(max.x - min.x, max.y - min.y, 0.001f);

        RectTransform rt = image.rectTransform;
        rt.pivot            = sprite.pivot / sprite.rect.size;
        rt.sizeDelta        = (Vector2)sprite.bounds.size * k;
        rt.anchoredPosition = -(min + max) * 0.5f * k + new Vector2(0f, y);
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 size)
    {
        var rt = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = size;
        return rt;
    }

    private static Image Picture(string name, Transform parent, Vector2 size)
    {
        var image = Rect(name, parent, size).gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        return image;
    }
}
