using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;

/// <summary>
/// The hen house: one room per player (up to 4). Each player drives their
/// own room with their own controls; the host (Player 1, who came from the
/// menu) starts the match once everyone in is ready.
///
/// Controls, per player (UI map of InputSystem.inputactions, filtered to the
/// player's device and scheme, so two keyboard players never cross):
///   · outside → Select (or Start on a pad) to take the first free room
///   · in      → Select: ready · Back: leave (host: back to the rules screen)
///   · ready   → Back: not ready · host only: Select again to start
///   · host, ready (editor/dev builds) → a frame they can move to the other
///     rooms: Select on an empty one adds a CPU, on a CPU's changes it
///     (left/right = level, Select = done, Back = remove). Back returns the
///     frame to their own room; Start on a pad starts from anywhere.
///
/// The chickens stand still in their rooms on purpose (design, nov 2026).
/// </summary>
public sealed class CoopLobby : LobbyScreen
{
    [Header("Rooms (slot order: P1, P2, P3, P4)")]
    [SerializeField] private LobbyRoom[] rooms = new LobbyRoom[MatchSetup.MaxSeats];

    [Header("Players")]
    [Tooltip("InputSystem.inputactions — the same asset the chickens use, so remaps carry over.")]
    [SerializeField] private InputActionAsset playerActions;
    [SerializeField] private MaterialsSO      materials;
    [Tooltip("The chicken's visual (the Rig child of PlayerPrefab). Copied into each room without gameplay scripts.")]
    [SerializeField] private GameObject       chickenVisualSource;
    [Tooltip("Height of the chicken in the room, world units (the room is ~4.2 tall). 0 = prefab scale.")]
    [SerializeField, Min(0f)]   private float chickenHeight = 2.3f;
    [Tooltip("Chickens needed to start. Editor and Development builds drop it to 1 (MatchSetup.SoloTestAllowed).")]
    [SerializeField, Min(1)]    private int   minPlayers   = 2;

    private int MinPlayers => MatchSetup.SoloTestAllowed ? 1 : minPlayers;

    [Header("Global UI")]
    [SerializeField] private TextMeshProUGUI readyCounter;
    [SerializeField] private TextMeshProUGUI startPrompt;

    [Header("Texts ({0} = button name)")]
    [SerializeField] private string joinHint        = "Pulsa  A  ·  E  ·  Shift Der.\npara entrar";
    [SerializeField] private string notReadyHint    = "{0}  ¡Listo!\n{1}  Salir";
    [SerializeField] private string hostNotReadyHint = "{0}  ¡Listo!\n{1}  Volver";
    [SerializeField] private string readyHint       = "{1}  Cancelar";
    [SerializeField] private string readyCounterFmt = "LISTOS  {0}/{1}";
    [SerializeField] private string needPlayersFmt  = "Faltan pollos: mínimo {0}";
    [SerializeField] private string hostStartFmt    = "P{0}:  {1}  ¡A jugar!";
    [SerializeField] private string waitingText     = "Esperando a que todos estén listos…";

    [Header("Cursor del anfitrión y CPU. {0} Seleccionar, {1} Volver, {2} moverse")]
    [Tooltip("En su cuarto, listo.")]
    [SerializeField] private string hostReadyHint   = "{1}  Cancelar\n{2}  Moverte";
    [Tooltip("En su cuarto, con el marco en otro.")]
    [SerializeField] private string hostAwayHint    = "{1}  Volver aquí";
    [Tooltip("Cuarto vacío con el marco encima.")]
    [SerializeField] private string addCpuHint      = "{0}  Añadir CPU";
    [Tooltip("Cuarto de una CPU con el marco encima.")]
    [SerializeField] private string cpuFocusedHint  = "{0}  Cambiar";
    [Tooltip("Cuarto de una CPU mientras se elige su nivel.")]
    [SerializeField] private string cpuEditingHint  = "{0}  ¡Listo!\n{1}  Quitar";
    [Tooltip("Texto de abajo cuando se podría empezar pero el marco está en otro cuarto.")]
    [SerializeField] private string hostAwayPrompt  = "{1}  Vuelve a tu cuarto para jugar";
    [SerializeField] private string cpuEditingPrompt = "Elige el nivel de la CPU";
    [Tooltip("Texto de abajo cuando el anfitrión está listo y faltan pollos: puede jugar contra una CPU.")]
    [SerializeField] private string addCpuPrompt     = "Muévete para añadir una CPU";

    public event Action                  BackRequested;
    public event Action<List<LobbySeat>> StartRequested;

    public override bool UsesMenuCancel => false;

    // ── Seat state ────────────────────────────────────────────────────────────

    private sealed class Seat
    {
        public LobbySeat        Data;
        public InputActionAsset Actions;
        public InputAction      Select;
        public InputAction      Back;
        public bool             Ready;
        public int              JoinedFrame;
        public string           SelectName;
        public string           BackName;
        public Color            Color;

        // CPU seats have no device and no actions. Move is only read from the host.
        public bool             IsCpu;
        public InputAction      Move;
        public Vector2Int       LastMove;
    }

    private readonly Seat[] _seats = new Seat[MatchSetup.MaxSeats];
    private int             _hostSlot = -1;
    private int             _cursor  = -1; // room under the host's frame (-1: no frame)
    private int             _editing = -1; // CPU room whose level is being chosen
    private bool            _starting;
    private IDisposable     _anyButton;

    // ── Screen lifecycle ──────────────────────────────────────────────────────

    public override void Enter()
    {
        base.Enter();
        _starting = false;

        // Nothing in this screen is a UI button: keep the EventSystem from
        // "submitting" whatever was focused on the previous screen.
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);

        for (int i = 0; i < rooms.Length; i++)
            rooms[i].ShowEmpty(joinHint);

        // Player 1 is whoever drove the menus: seated straight away, as host.
        if (SessionData.HasPrimaryDevice && SessionData.PrimaryDevice.added)
            TryJoin(SessionData.PrimaryDevice, SessionData.PrimaryScheme);

        _anyButton = InputSystem.onAnyButtonPress.Call(OnAnyButton);
        InputSystem.onDeviceChange += OnDeviceChange;
        RefreshGlobal();
    }

    public override void Exit()
    {
        _anyButton?.Dispose();
        _anyButton = null;
        InputSystem.onDeviceChange -= OnDeviceChange;

        for (int i = 0; i < _seats.Length; i++)
            ReleaseSeat(i);
        for (int i = 0; i < rooms.Length; i++)
            rooms[i].SetFocus(false, default);
        _hostSlot = _cursor = _editing = -1;

        base.Exit();
    }

    private void OnDestroy()
    {
        _anyButton?.Dispose();
        InputSystem.onDeviceChange -= OnDeviceChange;
        for (int i = 0; i < _seats.Length; i++)
            ReleaseSeat(i);
    }

    // ── Per-frame input ───────────────────────────────────────────────────────

    private void Update()
    {
        if (_starting) return;

        for (int slot = 0; slot < _seats.Length; slot++)
        {
            Seat seat = _seats[slot];
            if (seat == null || seat.IsCpu || Time.frameCount <= seat.JoinedFrame) continue;

            bool select = seat.Select.WasPressedThisFrame();
            bool back   = !select && seat.Back.WasPressedThisFrame();

            // Start lives in the Back action of the pad's UI map. In the
            // lobby it reads as "go": mashing Start must not kick you out.
            bool start = back && seat.Back.activeControl?.device is Gamepad pad && seat.Back.activeControl == pad.startButton;
            if (start) back = false;

            if (slot == _hostSlot)
            {
                // Read every frame, used or not: it only reports fresh presses.
                Vector2Int step = ReadStep(seat);
                if (CursorActive)
                {
                    DriveCursor(select, back, start, step);
                    if (_starting) return;
                    continue;
                }
            }

            if (select || start) OnSelect(slot);
            else if (back)       OnBack(slot);

            if (_starting) return;
        }
    }

    private void OnSelect(int slot)
    {
        Seat seat = _seats[slot];
        if (seat == null) return;

        if (!seat.Ready)
        {
            SetReady(slot, true);
            return;
        }

        if (slot == _hostSlot && CanStart())
            BeginMatch();
    }

    private void OnBack(int slot)
    {
        Seat seat = _seats[slot];
        if (seat == null) return;

        if (seat.Ready)
        {
            SetReady(slot, false);
            return;
        }

        if (slot == _hostSlot)
        {
            PlayUISound("lobby_leave");
            BackRequested?.Invoke();
            return;
        }

        Leave(slot);
    }

    // ── Joining ───────────────────────────────────────────────────────────────

    private void OnAnyButton(InputControl control)
    {
        if (_starting || !isActiveAndEnabled) return;

        if (control.device is Gamepad pad)
        {
            if (control == pad.buttonSouth || control == pad.startButton)
                TryJoin(pad, "Gamepad");
        }
        else if (control.device is Keyboard keyboard && control is KeyControl key)
        {
            // The Select key of each keyboard half also takes a seat.
            if (key.keyCode == Key.E)               TryJoin(keyboard, "Keyboard1");
            else if (key.keyCode == Key.RightShift) TryJoin(keyboard, "Keyboard2");
        }
    }

    private void TryJoin(InputDevice device, string scheme)
    {
        if (device == null || string.IsNullOrEmpty(scheme)) return;
        if (IsSeated(device, scheme)) return;

        int slot = FirstFreeSlot();
        if (slot < 0) return;

        InputActionAsset actions = Instantiate(playerActions);
        actions.devices     = new[] { device };
        actions.bindingMask = InputBinding.MaskByGroup(scheme);
        InputActionMap ui   = actions.FindActionMap("UI", throwIfNotFound: true);
        ui.Enable();

        var seat = new Seat
        {
            Data        = new LobbySeat { Slot = slot, Device = device, Scheme = scheme },
            Actions     = actions,
            Select      = ui.FindAction("Select", throwIfNotFound: true),
            Back        = ui.FindAction("Back",   throwIfNotFound: true),
            JoinedFrame = Time.frameCount,
            Color       = ColorFor(slot),
            Move        = ui.FindAction("MoveUI"),
        };
        seat.SelectName = ButtonName(seat.Select, scheme, null);
        seat.BackName   = ButtonName(seat.Back,   scheme, "<Gamepad>/start");
        _seats[slot] = seat;

        if (_hostSlot < 0) _hostSlot = slot;

        rooms[slot].ShowTaken(slot, seat.Color, slot == _hostSlot, HintFor(slot), SpawnChicken(slot));
        PlayUISound("lobby_join");
        RefreshGlobal();
    }

    private void Leave(int slot)
    {
        if (_seats[slot] == null) return;

        ReleaseSeat(slot);
        rooms[slot].ShowEmpty(joinHint);
        PlayUISound("lobby_leave");

        if (slot == _hostSlot)
        {
            // Only reachable through a disconnect: the next player in line hosts.
            // A CPU left half chosen stays as it was.
            _hostSlot = FirstTakenSlot();
            _cursor   = _hostSlot >= 0 && _seats[_hostSlot].Ready ? _hostSlot : -1;
            if (_hostSlot >= 0) rooms[_hostSlot].SetHost(true);
            if (_editing >= 0) FinishCpu();
        }

        RefreshGlobal();
    }

    private void ReleaseSeat(int slot)
    {
        Seat seat = _seats[slot];
        if (seat == null) return;

        if (seat.Actions != null)
        {
            seat.Actions.Disable();
            Destroy(seat.Actions);
        }
        _seats[slot] = null;
    }

    // ── Host cursor and CPU players (dic 2026) ────────────────────────────────
    // Once the host is ready, a frame in their colour marks their room and they
    // can move it to the others. What Select does depends on the room under it,
    // with the same three controls everyone already uses. Without CPUs
    // (MatchSetup.CpuAllowed) there is nothing to do in another room yet
    // (inviting someone could live here later).

    private bool CursorActive => MatchSetup.CpuAllowed && _cursor >= 0;

    /// <summary>Fresh press of a direction: one step per push of the stick, never diagonal.</summary>
    private static Vector2Int ReadStep(Seat host)
    {
        if (host.Move == null) return Vector2Int.zero;

        Vector2 v = host.Move.ReadValue<Vector2>();
        var now  = new Vector2Int(AxisStep(v.x), AxisStep(v.y));
        var step = new Vector2Int(now.x != host.LastMove.x ? now.x : 0, now.y != host.LastMove.y ? now.y : 0);
        host.LastMove = now;
        return step.x != 0 ? new Vector2Int(step.x, 0) : step;
    }

    private static int AxisStep(float v) => v > 0.5f ? 1 : v < -0.5f ? -1 : 0;

    private void DriveCursor(bool select, bool back, bool start, Vector2Int step)
    {
        if (_editing >= 0)
        {
            if (select || start)  FinishCpu();
            else if (back)        RemoveCpu(_editing);
            else if (step.x != 0) ChangeCpuLevel(_editing, step.x);
            return;
        }

        if (start)
        {
            if (CanStart()) BeginMatch();
            return;
        }

        if (step != Vector2Int.zero)
        {
            int next = RoomTowards(_cursor, step);
            if (next >= 0) MoveCursor(next, step);
            return;
        }

        if (_cursor == _hostSlot)
        {
            if (select)    OnSelect(_hostSlot);
            else if (back) OnBack(_hostSlot);
            return;
        }

        if (back)
        {
            MoveCursor(_hostSlot, Vector2.down);
        }
        else if (select)
        {
            Seat seat = _seats[_cursor];
            if (seat == null)    AddCpu(_cursor);
            else if (seat.IsCpu) EditCpu(_cursor);
        }
    }

    private void MoveCursor(int slot, Vector2 direction)
    {
        _cursor = slot;
        PlayMoveSound(direction);
        RefreshGlobal();
    }

    /// <summary>The nearest room that way on screen, or -1. By position, so the hen house can change shape.</summary>
    private int RoomTowards(int from, Vector2Int direction)
    {
        Vector2 origin = rooms[from].ChickenAnchor.position;
        int   best = -1;
        float bestScore = float.PositiveInfinity;
        for (int i = 0; i < rooms.Length; i++)
        {
            if (i == from) continue;
            Vector2 offset = (Vector2)rooms[i].ChickenAnchor.position - origin;
            float along  = Vector2.Dot(offset, direction);
            float across = Mathf.Abs(offset.x * direction.y - offset.y * direction.x);
            if (along <= 0.5f || across > along * 2.5f) continue;

            float score = along + across * 2f;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    /// <summary>A CPU takes the room, not ready yet: the host picks its level first.</summary>
    private void AddCpu(int slot)
    {
        var seat = new Seat
        {
            Data  = new LobbySeat { Slot = slot, IsCpu = true, CpuLevel = CpuLevels.Default },
            IsCpu = true,
            Color = ColorFor(slot),
        };
        _seats[slot] = seat;

        rooms[slot].ShowTaken(slot, seat.Color, false, "", SpawnChicken(slot));
        rooms[slot].MarkAsCpu();
        PlayUISound("lobby_join");
        EditCpu(slot);
    }

    private void EditCpu(int slot)
    {
        _editing = slot;
        if (_seats[slot].Ready) SetReady(slot, false);
        else RefreshGlobal();
    }

    private void FinishCpu()
    {
        int slot = _editing;
        _editing = -1;
        SetReady(slot, true);
    }

    private void RemoveCpu(int slot)
    {
        _editing = -1;
        ReleaseSeat(slot);
        rooms[slot].ShowEmpty(joinHint);
        PlayUISound("lobby_leave");
        RefreshGlobal();
    }

    private void ChangeCpuLevel(int slot, int delta)
    {
        LobbySeat data = _seats[slot].Data;
        int level = CpuLevels.Clamp(data.CpuLevel + delta);
        if (level == data.CpuLevel) return;

        data.CpuLevel = level;
        PlayMoveSound(new Vector2(delta, 0f));
        RefreshRooms();
    }

    private void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (change != InputDeviceChange.Removed && change != InputDeviceChange.Disconnected) return;

        for (int slot = 0; slot < _seats.Length; slot++)
        {
            if (_seats[slot] != null && _seats[slot].Data.Device == device)
                Leave(slot);
        }
    }

    // ── Ready / start ─────────────────────────────────────────────────────────

    private void SetReady(int slot, bool ready)
    {
        Seat seat = _seats[slot];
        seat.Ready = ready;
        if (slot == _hostSlot) _cursor = ready ? slot : -1; // configured: now they can look at the other rooms
        rooms[slot].SetReady(ready, seat.Color, HintFor(slot));
        PlayUISound(ready ? "lobby_ready" : "lobby_unready");
        RefreshGlobal();
    }

    private bool CanStart()
    {
        int taken = 0;
        foreach (Seat seat in _seats)
        {
            if (seat == null) continue;
            if (!seat.Ready) return false;
            taken++;
        }
        return taken >= MinPlayers;
    }

    private void BeginMatch()
    {
        _starting = true;

        var seats = new List<LobbySeat>();
        foreach (Seat seat in _seats)
            if (seat != null) seats.Add(seat.Data);

        PlayUISound("lobby_start");
        StartRequested?.Invoke(seats);
    }

    // ── View ──────────────────────────────────────────────────────────────────

    private void RefreshGlobal()
    {
        int taken = 0, ready = 0;
        foreach (Seat seat in _seats)
        {
            if (seat == null) continue;
            taken++;
            if (seat.Ready) ready++;
        }

        if (readyCounter != null)
            readyCounter.text = taken < MinPlayers
                ? string.Format(needPlayersFmt, MinPlayers)
                : string.Format(readyCounterFmt, ready, taken);

        if (startPrompt != null)
        {
            bool canStart = CanStart() && _hostSlot >= 0;
            startPrompt.text = canStart ? StartPrompt(_seats[_hostSlot])
                : _editing >= 0         ? cpuEditingPrompt
                : taken >= MinPlayers   ? waitingText
                : CursorActive          ? addCpuPrompt : "";
        }

        RefreshRooms();
    }

    /// <summary>What starts the match right now: with the frame in another room, Select does something else.</summary>
    private string StartPrompt(Seat host)
    {
        if (!CursorActive || _cursor == _hostSlot)
            return string.Format(hostStartFmt, _hostSlot + 1, host.SelectName);
        if (host.Data.Device is Gamepad pad)
            return string.Format(hostStartFmt, _hostSlot + 1, pad.startButton.displayName);
        return string.Format(hostAwayPrompt, host.SelectName, host.BackName);
    }

    /// <summary>Every room's sign and the host's frame, from the seats as they are now.</summary>
    private void RefreshRooms()
    {
        Color hostColor = _hostSlot >= 0 && _seats[_hostSlot] != null ? _seats[_hostSlot].Color : Color.white;
        for (int slot = 0; slot < rooms.Length; slot++)
        {
            bool focused = CursorActive && slot == _cursor;
            rooms[slot].SetFocus(focused, hostColor);

            Seat seat = _seats[slot];
            if (seat != null && seat.IsCpu)
                rooms[slot].ShowCpuSign(seat.Data.CpuLevel, slot == _editing, focused ? CpuActions(slot) : "");
            else if (seat == null && focused)
                rooms[slot].ShowInvite(HostText(addCpuHint));
            else
                rooms[slot].SetHint(HintFor(slot));
        }
    }

    private string CpuActions(int slot) => HostText(slot == _editing ? cpuEditingHint : cpuFocusedHint);

    private string HostText(string format)
    {
        Seat host = _seats[_hostSlot];
        string move = host.Data.Scheme == "Keyboard1" ? "WASD" : host.Data.Scheme == "Keyboard2" ? "Flechas" : "Stick";
        return string.Format(format, host.SelectName, host.BackName, move);
    }

    private string HintFor(int slot)
    {
        Seat seat = _seats[slot];
        if (seat == null) return joinHint;
        if (seat.IsCpu) return ""; // it has its own sign (RefreshRooms)

        if (!seat.Ready)
            return string.Format(slot == _hostSlot ? hostNotReadyHint : notReadyHint, seat.SelectName, seat.BackName);
        if (slot == _hostSlot && CursorActive)
            return HostText(_cursor == slot ? hostReadyHint : hostAwayHint);
        return string.Format(readyHint, seat.SelectName, seat.BackName);
    }

    private Color ColorFor(int slot)
    {
        PlayerMaterial mats = materials != null && slot < materials.playerMaterials.Count
            ? materials.playerMaterials[slot] : null;
        bool usesSkin  = chickenVisualSource != null
                         && chickenVisualSource.GetComponentInChildren<ChickenSkin>(true) != null;
        Color authored = PlayerController.ResolveLabelColor(mats, slot, usesSkin);
        return PlayerNameTag.ResolveColor(authored, slot);
    }

    /// <summary>
    /// Copies the chicken's visual into the room: sprites, bones, animator.
    /// Built inactive so none of our gameplay scripts wake up, then stripped
    /// of them before it is switched on.
    /// </summary>
    private GameObject SpawnChicken(int slot)
    {
        if (chickenVisualSource == null) return null;

        Transform anchor = rooms[slot].ChickenAnchor;
        var holder = new GameObject("ChickenHolder");
        holder.SetActive(false);
        holder.transform.SetParent(anchor, false);

        GameObject chicken = Instantiate(chickenVisualSource, holder.transform);
        chicken.name = $"Chicken_P{slot + 1}";

        System.Reflection.Assembly ours = typeof(CoopLobby).Assembly;
        foreach (MonoBehaviour mb in chicken.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb != null && mb.GetType().Assembly == ours && mb is not ChickenSkin) DestroyImmediate(mb);
        // ChickenSkin stays: it only draws (colour, hidden wear) and has no owner here.
        ChickenSkin skin = chicken.GetComponentInChildren<ChickenSkin>(true);

        // The clips' animation events need a receiver next to each Animator.
        foreach (Animator animator in chicken.GetComponentsInChildren<Animator>(true))
            animator.gameObject.AddComponent<LobbyAnimEventSink>();

        if (skin == null && materials != null && slot < materials.playerMaterials.Count)
        {
            Material mat = materials.playerMaterials[slot].playerMat;
            if (mat != null)
                foreach (SpriteRenderer sr in chicken.GetComponentsInChildren<SpriteRenderer>(true))
                    sr.sharedMaterial = mat;
        }

        Transform t = chicken.transform;
        t.SetParent(anchor, false);
        t.localPosition = Vector3.zero;
        t.localRotation = Quaternion.identity;
        t.localScale    = chickenVisualSource.transform.localScale;
        Destroy(holder);

        if (skin != null) skin.SetColor(slot);

        // The anchor marks the floor: size the chicken and stand it on it,
        // whatever pivot and scale the rig has in the prefab.
        if (TryGetBounds(chicken, out Bounds b))
        {
            if (chickenHeight > 0f && b.size.y > 0.01f)
            {
                t.localScale *= chickenHeight / b.size.y;
                TryGetBounds(chicken, out b);
            }
            // The new rig draws through its bones, which Arte raised so the rig
            // root sits at the feet; sprite bounds only know the import pose.
            float feetY = skin != null ? skin.FeetPosition.y : b.min.y;
            t.position += new Vector3(anchor.position.x - b.center.x, anchor.position.y - feetY, 0f);
        }
        return chicken;
    }

    private static bool TryGetBounds(GameObject go, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (SpriteRenderer sr in go.GetComponentsInChildren<SpriteRenderer>())
        {
            if (sr.sprite == null || sr.forceRenderingOff) continue;
            // From the sprite and transform, not sr.bounds: skinned sprites
            // only update their bounds after the first render.
            Bounds local = sr.sprite.bounds;
            Vector3 min = sr.transform.TransformPoint(local.min);
            Vector3 max = sr.transform.TransformPoint(local.max);
            var world = new Bounds((min + max) * 0.5f, Vector3.zero);
            world.Encapsulate(min);
            world.Encapsulate(max);
            if (!any) { bounds = world; any = true; }
            else bounds.Encapsulate(world);
        }
        return any;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private bool IsSeated(InputDevice device, string scheme)
    {
        foreach (Seat seat in _seats)
        {
            if (seat == null || seat.IsCpu) continue;
            if (device is Keyboard ? seat.Data.Scheme == scheme : seat.Data.Device == device)
                return true;
        }
        return false;
    }

    private int FirstFreeSlot()
    {
        int count = Mathf.Min(rooms.Length, _seats.Length);
        for (int i = 0; i < count; i++)
            if (_seats[i] == null) return i;
        return -1;
    }

    /// <summary>First room with a human in it (a CPU can't host).</summary>
    private int FirstTakenSlot()
    {
        for (int i = 0; i < _seats.Length; i++)
            if (_seats[i] != null && !_seats[i].IsCpu) return i;
        return -1;
    }

    /// <summary>Name of the button bound to <paramref name="action"/> for this scheme, e.g. "E", "A", "Cross".</summary>
    private static string ButtonName(InputAction action, string scheme, string skipPath)
    {
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding b = action.bindings[i];
            if (b.isComposite || b.isPartOfComposite) continue;
            if (string.IsNullOrEmpty(b.groups) || !b.groups.Contains(scheme)) continue;
            if (skipPath != null && b.effectivePath == skipPath) continue;

            string name = action.GetBindingDisplayString(i);
            if (!string.IsNullOrEmpty(name)) return name;
        }
        return "?";
    }
}
