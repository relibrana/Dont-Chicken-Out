using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static MenuPanelBuilderKit;

/// <summary>
/// Builds Prefabs/UI/ControllerLostMenu, the "someone's pad went away" screen
/// (see <see cref="ControllerLostMenu"/>), with the same planks and font as the
/// rest of the menus. Running it again rebuilds the prefab from scratch (asks
/// first): Arte's changes to it would be lost. A new level needs the prefab in
/// its PauseManager; Main_Level, the template, already has it.
/// </summary>
internal static class ControllerLostMenuBuilder
{
    private const string PrefabPath = "Assets/Prefabs/UI/ControllerLostMenu.prefab";
    private const int    MaxCards   = 4;

    // Over everything in the level, under the scene transition (5).
    private const int SortingOrder = 4;

    private static readonly Vector2 WindowSize   = new(1240f, 880f);
    private static readonly Vector2 CardSize     = new(260f, 350f);
    private static readonly Vector2 PortraitSize = new(250f, 250f);
    private static readonly Vector2 ButtonSize   = new(420f, 96f);

    [MenuItem("Tools/Don't Chicken Out/Crear menú de mando desconectado")]
    private static void BuildFromMenu()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null
            && !EditorUtility.DisplayDialog("Menú de mando desconectado",
                                            "Ya existe. ¿Rehacerlo desde cero? Se pierden los cambios hechos a mano.",
                                            "Rehacer", "Cancelar"))
            return;

        Selection.activeObject = Build();
    }

    /// <summary>Entry point for -batchmode -executeMethod too.</summary>
    public static GameObject Build()
    {
        TMP_DefaultControls.Resources r = DefaultResources();
        TMP_FontAsset font = GameFont();

        var root = new GameObject("ControllerLostMenu", typeof(RectTransform), typeof(Canvas),
                                  typeof(CanvasScaler), typeof(GraphicRaycaster)) { layer = LayerMask.NameToLayer("UI") };
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 1f; // by height: the window is as tall on an ultrawide screen as on 16:9

        GameObject panel = NewWindowPanel("Panel", root.transform, WindowSize, r, out GameObject window);

        TextMeshProUGUI title = Label(window, "Title", "¡Mando desconectado!", font, 64f,
                                      new Vector2(0f, 295f), new Vector2(1080f, 90f), TextAlignmentOptions.Center);
        title.color = PlankText;

        GameObject row = NewRect("Cards", window.transform);
        Place(row, new Vector2(0f, 75f), new Vector2(1120f, CardSize.y));
        var layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.spacing = 16f;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        TextMeshProUGUI hint = Label(window, "Hint", "Conecta un mando para continuar", font, 34f,
                                     new Vector2(0f, -140f), new Vector2(1080f, 50f), TextAlignmentOptions.Center);
        hint.color = PlankText;

        Button resume = NewButton(window, "ContinueButton", "Continuar", font, r, new Vector2(0f, -225f), ButtonSize);
        resume.gameObject.AddComponent<CanvasGroup>();
        Button exit = NewButton(window, "ExitButton", "Salir de la partida", font, r, new Vector2(0f, -330f), ButtonSize);
        SetNavigation(resume, exit, exit);
        SetNavigation(exit, resume, resume);

        var menu = root.AddComponent<ControllerLostMenu>();
        var so   = new SerializedObject(menu);
        so.FindProperty("panel").objectReferenceValue          = panel;
        so.FindProperty("title").objectReferenceValue          = title;
        so.FindProperty("hint").objectReferenceValue           = hint;
        so.FindProperty("continueButton").objectReferenceValue = resume;
        so.FindProperty("exitButton").objectReferenceValue     = exit;

        SerializedProperty cards = so.FindProperty("cards");
        cards.arraySize = MaxCards;
        for (int i = 0; i < MaxCards; i++) BuildCard(row.transform, i, font, cards.GetArrayElementAtIndex(i));
        so.ApplyModifiedPropertiesWithoutUndo();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        Debug.Log($"[ControllerLostMenuBuilder] {PrefabPath} creado.");
        return prefab;
    }

    private static void BuildCard(Transform row, int index, TMP_FontAsset font, SerializedProperty target)
    {
        GameObject card = NewRect($"Card{index + 1}", row);
        ((RectTransform)card.transform).sizeDelta = CardSize;

        GameObject picture = NewRect("Portrait", card.transform);
        Place(picture, new Vector2(0f, 45f), PortraitSize);
        var portrait = picture.AddComponent<RawImage>();
        portrait.raycastTarget = false;

        TextMeshProUGUI playerName = Label(card, "PlayerName", $"Player {index + 1}", font, 38f,
                                           new Vector2(0f, -100f), new Vector2(CardSize.x, 48f), TextAlignmentOptions.Center);
        TextMeshProUGUI status = Label(card, "Status", "Desconectado", font, 28f,
                                       new Vector2(0f, -145f), new Vector2(CardSize.x, 40f), TextAlignmentOptions.Center);

        target.FindPropertyRelative("root").objectReferenceValue       = card;
        target.FindPropertyRelative("portrait").objectReferenceValue   = portrait;
        target.FindPropertyRelative("playerName").objectReferenceValue = playerName;
        target.FindPropertyRelative("status").objectReferenceValue     = status;
    }
}
