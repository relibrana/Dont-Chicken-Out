using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One room of the hen house. Empty: closed door with the sleeping sheep and
/// a "press to join" hint. Taken: door gone, the chicken in its colour with a
/// P-badge, the locked customize option and the ready hint. Ready: stamp.
///
/// On top of that, two things the host uses to fill rooms (dic 2026): the
/// focus frame of their cursor, and the CPU's sign with its level.
///
/// Pure view: <see cref="CoopLobby"/> owns the seats and calls in here.
/// </summary>
public sealed class LobbyRoom : MonoBehaviour
{
    [Header("World")]
    [Tooltip("Closed door covering the room while nobody is in it.")]
    [SerializeField] private SpriteRenderer door;
    [Tooltip("Where the chicken stands (feet).")]
    [SerializeField] private Transform chickenAnchor;

    [Header("UI")]
    [SerializeField] private Image           badge;
    [SerializeField] private TextMeshProUGUI badgeLabel;
    [SerializeField] private TextMeshProUGUI hintLabel;
    [Tooltip("Shown/hidden with the hint (label + its backdrop). Empty = the label itself.")]
    [SerializeField] private GameObject      hintRoot;
    [SerializeField] private GameObject      readyStamp;
    [SerializeField] private Image           readyStampImage;
    [Tooltip("\"Personalizar\" with a lock: visible, not usable yet.")]
    [SerializeField] private GameObject      customizeLocked;
    [SerializeField] private GameObject      hostTag;

    private GameObject _chicken;
    private Tween      _doorTween;

    private bool       _hintReady;
    private Vector2    _hintHome;
    private bool       _inviting;

    public Transform ChickenAnchor => chickenAnchor;

    // ── States ────────────────────────────────────────────────────────────────

    public void ShowEmpty(string joinHint)
    {
        ClearChicken();
        SetDoor(closed: true);

        SetActive(badge, false);
        SetActive(readyStamp, false);
        SetActive(customizeLocked, false);
        SetActive(hostTag, false);
        HideCpuSign();
        SetHint(joinHint);
    }

    public void ShowTaken(int slot, Color color, bool isHost, string hint, GameObject chickenVisual)
    {
        SetDoor(closed: false);

        if (badge != null)
        {
            badge.gameObject.SetActive(true);
            badge.color = color;
            badge.transform.DOKill(complete: true);
            badge.transform.DOPunchScale(Vector3.one * 0.25f, 0.3f, 6, 0.5f);
        }
        if (badgeLabel != null) badgeLabel.text = $"P{slot + 1}";

        SetActive(customizeLocked, true);
        SetActive(hostTag, isHost);
        SetActive(readyStamp, false);
        HideCpuSign();
        SetHint(hint);

        if (chickenVisual != null && chickenVisual != _chicken)
        {
            ClearChicken();
            _chicken = chickenVisual;
            Transform t = _chicken.transform;
            Vector3 targetScale = t.localScale;
            t.localScale = Vector3.zero;
            t.DOScale(targetScale, 0.35f).SetEase(Ease.OutBack);
        }
    }

    public void SetReady(bool ready, Color color, string hint)
    {
        if (readyStamp != null)
        {
            readyStamp.SetActive(ready);
            if (ready)
            {
                if (readyStampImage != null) readyStampImage.color = color;
                readyStamp.transform.DOKill(complete: true);
                readyStamp.transform.localScale = Vector3.one * 1.6f;
                readyStamp.transform.DOScale(1f, 0.2f).SetEase(Ease.OutBack);
            }
        }

        if (ready && _chicken != null)
        {
            _chicken.transform.DOKill(complete: true);
            _chicken.transform.DOPunchPosition(Vector3.up * 0.35f, 0.3f, 4, 0.5f);
        }

        SetHint(hint);
    }

    public void SetHost(bool isHost) => SetActive(hostTag, isHost);

    /// <summary>After <see cref="ShowTaken"/>: this room is a CPU's (badge, nothing to customize).</summary>
    public void MarkAsCpu()
    {
        if (badgeLabel != null) badgeLabel.text = "CPU";
        SetActive(customizeLocked, false);
    }

    public void SetHint(string text)
    {
        if (hintLabel == null) return;
        PrepareHint();
        SetInviting(false);
        hintLabel.text = text;
        HintObject.SetActive(!string.IsNullOrEmpty(text));
    }

    /// <summary>The host's cursor is on this empty room: the sign moves to the middle of the door and offers something.</summary>
    public void ShowInvite(string text)
    {
        if (hintLabel == null) return;
        PrepareHint();
        hintLabel.text = text;
        HintObject.SetActive(true);
        SetInviting(true);
    }

    private GameObject HintObject => hintRoot != null ? hintRoot : hintLabel.gameObject;

    /// <summary>Long texts shrink to fit their line instead of spilling over the plank.</summary>
    private void PrepareHint()
    {
        if (_hintReady) return;
        _hintReady = true;
        _hintHome  = ((RectTransform)HintObject.transform).anchoredPosition;
        FitText(hintLabel);
    }

    private void SetInviting(bool on)
    {
        if (_inviting == on) return;
        _inviting = on;

        var rt = (RectTransform)HintObject.transform;
        rt.DOKill();
        rt.anchoredPosition = on ? new Vector2(0f, _hintHome.y) : _hintHome;
        rt.localScale       = Vector3.one;
        if (on) rt.DOScale(InviteScale, 0.2f).SetEase(Ease.OutBack);
    }

    // ── Host cursor ───────────────────────────────────────────────────────────
    // The frame and the CPU sign are built the first time they are needed, out
    // of the room's own plank and font. CPUs are a test tool (editor and
    // development builds), so the scene does not carry them.

    private const float FrameThickness = 10f;
    private const float InviteScale    = 1.25f;

    private CanvasGroup _frame;
    private Image[]     _frameBars;
    private Tween       _framePulse;

    /// <summary>Frame around the room, in the colour of the player moving the cursor.</summary>
    public void SetFocus(bool on, Color color)
    {
        if (!on)
        {
            _framePulse?.Kill();
            if (_frame != null) _frame.gameObject.SetActive(false);
            return;
        }

        if (_frame == null) BuildFrame();
        if (_frame == null) return;

        foreach (Image bar in _frameBars) bar.color = color;
        if (_frame.gameObject.activeSelf) return;

        _frame.gameObject.SetActive(true);
        _frame.alpha = 1f;
        _framePulse?.Kill();
        _framePulse = _frame.DOFade(0.5f, 0.6f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine);
    }

    private void BuildFrame()
    {
        if (hintLabel == null || HintObject.transform.parent is not RectTransform hud) return;

        RectTransform root = NewRect("FocusFrame", hud);
        root.SetAsFirstSibling(); // behind the badge and the signs
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;
        _frame = root.gameObject.AddComponent<CanvasGroup>();
        root.gameObject.SetActive(false);

        // Just outside the room, over the wood: it reads on the lit wall and on the dark door.
        Vector2 size = hud.rect.size;
        float x = (size.x + FrameThickness) * 0.5f, y = (size.y + FrameThickness) * 0.5f;
        _frameBars = new[]
        {
            NewBar(root, new Vector2(0f,  y), new Vector2(size.x + FrameThickness * 2f, FrameThickness)),
            NewBar(root, new Vector2(0f, -y), new Vector2(size.x + FrameThickness * 2f, FrameThickness)),
            NewBar(root, new Vector2(-x, 0f), new Vector2(FrameThickness, size.y)),
            NewBar(root, new Vector2( x, 0f), new Vector2(FrameThickness, size.y)),
        };
    }

    // ── CPU sign ──────────────────────────────────────────────────────────────

    private static readonly Color PipOn  = new(1f, 0.78f, 0.2f, 1f);
    private static readonly Color PipOff = new(0f, 0f, 0f, 0.35f);

    private GameObject      _cpuSign;
    private TextMeshProUGUI _cpuTitle, _cpuActions;
    private Image[]         _pips;
    private int             _shownLevel;

    /// <summary>
    /// The CPU's level, as text and as five marks. <paramref name="editing"/>
    /// adds the arrows (left/right change it); <paramref name="actions"/> are
    /// the buttons, empty while the cursor is elsewhere.
    /// </summary>
    public void ShowCpuSign(int level, bool editing, string actions)
    {
        if (hintLabel == null) return;
        if (hintRoot == null) { SetHint($"Nivel {level}\n{actions}"); return; }

        SetHint("");
        if (_cpuSign == null) BuildCpuSign();

        // Arrows fade out at either end of the scale.
        string title = $"Nivel {level}";
        if (editing)
            title = $"{Arrow("<", level > CpuLevels.Min)}  {title}  {Arrow(">", level < CpuLevels.Max)}";
        _cpuTitle.text   = title;
        _cpuActions.text = actions;

        bool withActions = !string.IsNullOrEmpty(actions);
        _cpuActions.gameObject.SetActive(withActions);
        ((RectTransform)_cpuSign.transform).sizeDelta = new Vector2(300f, withActions ? 220f : 150f);
        _cpuTitle.rectTransform.anchoredPosition      = new Vector2(0f, withActions ? 46f : 14f);
        for (int i = 0; i < _pips.Length; i++)
        {
            _pips[i].rectTransform.anchoredPosition = new Vector2((i - (_pips.Length - 1) * 0.5f) * 38f, withActions ? 10f : -26f);
            _pips[i].color = i < level ? PipOn : PipOff;
        }

        if (_cpuSign.activeSelf && _shownLevel != level)
        {
            Transform pip = _pips[Mathf.Clamp(Mathf.Max(level, _shownLevel) - 1, 0, _pips.Length - 1)].transform;
            pip.DOKill(complete: true);
            pip.DOPunchScale(Vector3.one * 0.5f, 0.2f, 4, 0.5f);
        }
        _shownLevel = level;
        _cpuSign.SetActive(true);
    }

    private static string Arrow(string glyph, bool usable) =>
        $"<alpha=#{(usable ? "FF" : "40")}><noparse>{glyph}</noparse><alpha=#FF>";

    private void HideCpuSign()
    {
        if (_cpuSign != null) _cpuSign.SetActive(false);
    }

    private void BuildCpuSign()
    {
        _cpuSign = Instantiate(hintRoot, hintRoot.transform.parent);
        _cpuSign.name = "CpuSign";
        _cpuSign.SetActive(false);
        var rt = (RectTransform)_cpuSign.transform;
        rt.anchoredPosition = _hintHome;
        rt.localScale       = Vector3.one;

        _cpuActions = _cpuSign.GetComponentInChildren<TextMeshProUGUI>(true);
        _cpuTitle   = Instantiate(_cpuActions, _cpuSign.transform);
        _cpuTitle.name = "Level";
        _cpuTitle.fontSizeMax = 34f;
        _cpuTitle.rectTransform.sizeDelta        = new Vector2(240f, 46f);
        _cpuActions.rectTransform.sizeDelta        = new Vector2(240f, 70f);
        _cpuActions.rectTransform.anchoredPosition = new Vector2(0f, -44f);

        _pips = new Image[CpuLevels.Max];
        for (int i = 0; i < _pips.Length; i++)
        {
            _pips[i] = NewBar(rt, Vector2.zero, new Vector2(18f, 18f));
            _pips[i].name = $"Pip_{i + 1}";
            _pips[i].transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static Image NewBar(Transform parent, Vector2 position, Vector2 size)
    {
        RectTransform rt = NewRect("Bar", parent);
        rt.anchoredPosition = position;
        rt.sizeDelta        = size;
        var image = rt.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    private static void FitText(TextMeshProUGUI label)
    {
        label.margin           = new Vector4(16f, 0f, 16f, 0f); // the plank's ends are slanted
        label.fontSizeMax      = label.fontSize;
        label.fontSizeMin      = 14f;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.enableAutoSizing = true;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private void SetDoor(bool closed)
    {
        if (door == null) return;

        _doorTween?.Kill();
        door.gameObject.SetActive(true);
        _doorTween = door.DOFade(closed ? 1f : 0f, 0.25f)
                         .OnComplete(() => door.gameObject.SetActive(closed));
    }

    private void ClearChicken()
    {
        if (_chicken == null) return;
        _chicken.transform.DOKill();
        Destroy(_chicken);
        _chicken = null;
    }

    private static void SetActive(Component c, bool on)
    {
        if (c != null) c.gameObject.SetActive(on);
    }

    private static void SetActive(GameObject go, bool on)
    {
        if (go != null) go.SetActive(on);
    }

    private void OnDestroy()
    {
        _doorTween?.Kill();
        _framePulse?.Kill();
        if (badge != null)      badge.transform.DOKill();
        if (readyStamp != null) readyStamp.transform.DOKill();
        if (hintRoot != null)   hintRoot.transform.DOKill();
        if (_pips != null)
            foreach (Image pip in _pips)
                if (pip != null) pip.transform.DOKill();
    }
}
