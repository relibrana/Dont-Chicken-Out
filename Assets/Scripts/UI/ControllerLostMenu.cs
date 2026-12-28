using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.InputSystem.Users;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.UI;

/// <summary>
/// Someone's pad went away in the middle of a match: the game stops and this
/// menu says whose (dic 2026, same idea as Smash Ultimate). "Continuar" stays
/// locked until everybody has a pad again; then anyone can press it. It never
/// resumes on its own, so nobody dies while still picking up the pad.
///
/// Ways back in, for the player who lost it:
///  · their own pad returns: it is theirs again, even if they were on another;
///  · a pad connected after the loss: goes to the first player without one;
///  · a pad that was already connected and nobody uses: press A or Start on it.
///
/// Lives in Prefabs/UI/ControllerLostMenu, created by PauseManager when a
/// level starts. The root stays active (it is the one listening); only
/// <see cref="panel"/> shows and hides.
/// </summary>
public sealed class ControllerLostMenu : MonoBehaviour
{
    [Serializable]
    public sealed class Card
    {
        public GameObject      root;
        public RawImage        portrait;
        public TextMeshProUGUI playerName;
        public TextMeshProUGUI status;
    }

    [SerializeField] private GameObject      panel;
    [SerializeField] private TextMeshProUGUI title;
    [SerializeField] private TextMeshProUGUI hint;
    [Tooltip("Una por jugador. Se usan tantas como mandos se hayan perdido.")]
    [SerializeField] private Card[] cards = new Card[4];
    [SerializeField] private Button continueButton;
    [SerializeField] private Button exitButton;

    [Header("Textos")]
    [SerializeField] private string titleOne  = "¡Mando desconectado!";
    [SerializeField] private string titleMany = "¡Mandos desconectados!";
    [SerializeField] private string lostText  = "Desconectado";
    [SerializeField] private string backText  = "¡Listo!";
    [SerializeField] private string hintConnect = "Conecta un mando para continuar";
    [Tooltip("Cuando hay un mando conectado que nadie usa.")]
    [SerializeField] private string hintSpare = "Conecta un mando o pulsa  A  en uno libre";
    [SerializeField] private string hintReady = "Ya se puede continuar";

    [Header("Aspecto")]
    [SerializeField] private Color lostColor = new(1f, 0.45f, 0.35f, 1f);
    [SerializeField] private Color backColor = new(0.65f, 1f, 0.45f, 1f);
    [SerializeField, Range(0f, 1f)] private float lockedAlpha = 0.45f;

    private const string GamepadScheme = "Gamepad"; // InputSystem.inputactions
    private const string LostSound     = "lobby_leave";
    private const string BackSound     = "lobby_join";

    /// <summary>The A that takes a spare pad must not also press the button under the focus.</summary>
    private const float ClaimGrace = 0.3f;

    private sealed class Loss
    {
        public PlayerController Player;
        public InputDevice      Original;
        public string           Scheme;
        public bool             WasBack;
    }

    private readonly List<Loss>    _losses = new();
    private readonly List<Gamepad> _fresh  = new(); // connected since the last loss

    private bool  _open;
    private bool  _leaving;
    private bool  _dirty;
    private float _ignorePressesUntil;

    private IDisposable             _anyButton;
    private InputSystemUIInputModule _uiModule;
    private InputActionAsset        _previousActions;
    private InputActionAsset        _everyoneActions;
    private bool                    _previousUIEnabled;

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    private void Awake()
    {
        panel.SetActive(false);
        continueButton.onClick.AddListener(Continue);
        exitButton.onClick.AddListener(Exit);
    }

    private void OnEnable()  => InputSystem.onDeviceChange += OnDeviceChange;
    private void OnDisable() => InputSystem.onDeviceChange -= OnDeviceChange;

    private void OnDestroy()
    {
        _anyButton?.Dispose();
        if (_everyoneActions != null) Destroy(_everyoneActions);
    }

    private void Update()
    {
        if (_leaving) return;

        // A loss outside of play (level still opening, 3-2-1 not started) waits.
        if (_dirty && (_open || CanOpen))
        {
            _dirty = false;
            Refresh();
        }

        // Locking a button drops the focus: nobody may be left without one.
        if (_open && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null)
            EventSystem.current.SetSelectedGameObject(continueButton.gameObject);
    }

    private static bool CanOpen =>
        GameManager.instance != null && GameManager.instance.CanPause && PauseManager.instance != null
        && (SceneTransitionService.Instance == null || !SceneTransitionService.Instance.IsTransitioning);

    // ── Who has a pad ─────────────────────────────────────────────────────────

    // Only takes note. The pairing itself (InputUser gives a returning pad back
    // to its owner) listens to this same event, so it is read later, in Update.
    private void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        switch (change)
        {
            case InputDeviceChange.Removed:
                if (!_open) _fresh.Clear();
                _dirty = true;
                break;

            case InputDeviceChange.Added:
                if (device is Gamepad pad && !_fresh.Contains(pad)) _fresh.Add(pad);
                _dirty = true;
                break;
        }
    }

    private void Refresh()
    {
        foreach (PlayerController player in GameManager.instance.InGamePlayers)
        {
            if (player == null || !player.IsHuman || player.HasDevice) continue;
            if (_losses.Exists(l => l.Player == player)) continue;

            ReadOnlyArray<InputDevice> lost = player.playerInput.user.lostDevices;
            _losses.Add(new Loss
            {
                Player   = player,
                Original = lost.Count > 0 ? lost[0] : null,
                Scheme   = player.playerInput.currentControlScheme,
            });
        }
        if (_losses.Count == 0) return;

        if (!_open) Open();

        foreach (Loss loss in _losses) TakeBackOwn(loss);
        foreach (Gamepad pad in _fresh) GiveToFirstWithout(pad);

        Redraw();
    }

    /// <summary>Their own pad wins over a borrowed one, and only one of the two stays paired.</summary>
    private static void TakeBackOwn(Loss loss)
    {
        if (loss.Original == null || !loss.Original.added) return;

        ReadOnlyArray<InputDevice> mine = loss.Player.playerInput.devices;
        bool hasIt = mine.ContainsReference(loss.Original);
        if (hasIt && mine.Count == 1) return;
        // Two players may share a keyboard, never a pad.
        if (!hasIt && loss.Original is Gamepad pad && !IsSpare(pad)) return;

        loss.Player.AssignDevice(loss.Original, loss.Scheme);
    }

    private bool GiveToFirstWithout(Gamepad pad)
    {
        if (!IsSpare(pad)) return false;

        Loss loss = _losses.Find(l => !l.Player.HasDevice);
        if (loss == null) return false;

        loss.Player.AssignDevice(pad, GamepadScheme);
        return true;
    }

    private static bool IsSpare(Gamepad pad) => pad.added && InputUser.FindUserPairedToDevice(pad) == null;

    private bool EveryoneHasPad => _losses.TrueForAll(l => l.Player.HasDevice);

    private void OnAnyButton(InputControl control)
    {
        if (!_open || _leaving) return;
        if (control.device is not Gamepad pad || (control != pad.buttonSouth && control != pad.startButton)) return;
        if (!GiveToFirstWithout(pad)) return;

        _ignorePressesUntil = Time.unscaledTime + ClaimGrace;
        Redraw();
    }

    // ── Open / close ──────────────────────────────────────────────────────────

    private void Open()
    {
        _open = true;
        PauseManager.instance.Hold();

        panel.SetActive(true);
        LetEveryoneNavigate();
        _anyButton = InputSystem.onAnyButtonPress.Call(OnAnyButton);
        AudioManager.Instance.PlaySound(LostSound);
    }

    private void Continue()
    {
        if (!_open || _leaving || !EveryoneHasPad || Time.unscaledTime < _ignorePressesUntil) return;

        _open = false;
        _losses.Clear();
        _fresh.Clear();
        _anyButton?.Dispose();
        _anyButton = null;

        RestoreNavigation();
        panel.SetActive(false);
        ChickenPortraitStudio.SetLive(this, false);
        PauseManager.instance.ReleaseHold();
    }

    private void Exit()
    {
        if (!_open || _leaving || Time.unscaledTime < _ignorePressesUntil) return;

        _leaving = true; // stays on screen while the transition covers it
        PauseManager.instance.GoToMenu();
    }

    /// <summary>
    /// The level's UI answers to whoever paused last. Here that may be the very
    /// pad that is gone, so the menu listens to a copy open to every device.
    /// </summary>
    private void LetEveryoneNavigate()
    {
        EventSystem events = EventSystem.current;
        if (events == null) return;

        if (events.TryGetComponent(out _uiModule) && _uiModule.actionsAsset != null)
        {
            _previousActions   = _uiModule.actionsAsset;
            _previousUIEnabled = _previousActions.FindActionMap("UI")?.enabled ?? false;
            _everyoneActions = Instantiate(_previousActions);
            _everyoneActions.devices     = null;
            _everyoneActions.bindingMask = null;
            _uiModule.actionsAsset = _everyoneActions;
            _everyoneActions.FindActionMap("UI")?.Enable();
        }

        events.SetSelectedGameObject(null);
    }

    private void RestoreNavigation()
    {
        if (_uiModule != null && _previousActions != null)
        {
            // Handing them back switches them on: a player's own menu buttons
            // must stay off while they play.
            _uiModule.actionsAsset = _previousActions;
            if (!_previousUIEnabled) _previousActions.FindActionMap("UI")?.Disable();
        }
        if (_everyoneActions != null)
        {
            _everyoneActions.Disable();
            Destroy(_everyoneActions);
        }
        _everyoneActions = _previousActions = null;

        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    // ── Drawing ───────────────────────────────────────────────────────────────

    private void Redraw()
    {
        for (int i = 0; i < cards.Length; i++)
        {
            Card card  = cards[i];
            bool shown = i < _losses.Count;
            card.root.SetActive(shown);
            if (!shown) continue;

            Loss loss = _losses[i];
            PlayerController player = loss.Player;
            bool back = player.HasDevice;
            if (back && !loss.WasBack) AudioManager.Instance.PlaySound(BackSound);
            loss.WasBack = back;

            card.portrait.texture = ChickenPortraitStudio.PortraitOf(player, player.playerIndex);
            card.portrait.enabled = card.portrait.texture != null;
            card.playerName.text  = $"Player {player.playerIndex + 1}";
            card.playerName.color = PlayerNameTag.ResolveColor(player.LabelColor, player.playerIndex);
            card.status.text      = back ? backText : lostText;
            card.status.color     = back ? backColor : lostColor;
        }
        ChickenPortraitStudio.SetLive(this, true);

        bool ready = EveryoneHasPad;
        title.text = _losses.Count > 1 ? titleMany : titleOne;
        hint.text  = ready ? hintReady : AnySparePad() ? hintSpare : hintConnect;

        continueButton.interactable = ready;
        if (continueButton.TryGetComponent(out CanvasGroup look)) look.alpha = ready ? 1f : lockedAlpha;
        if (ready && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(continueButton.gameObject);
    }

    private static bool AnySparePad()
    {
        foreach (Gamepad pad in Gamepad.all)
            if (IsSpare(pad)) return true;
        return false;
    }
}
