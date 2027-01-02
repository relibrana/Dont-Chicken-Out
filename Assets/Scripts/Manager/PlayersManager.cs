using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Seats the players chosen in the Lobby (<see cref="MatchSetup"/>) when a
/// level loads, each in the slot of their lobby room: same colour, same spawn,
/// same "Player N". Then starts the first countdown.
///
/// A level is only playable through the Lobby: opened on its own it sends
/// you there (joining in the arena was the old flow and is gone).
/// </summary>
public class PlayersManager : MonoBehaviour
{
    [SerializeField] private Transform[]  spawnPoints;
    [SerializeField] private MaterialsSO  materialsSO;
    [SerializeField] private GameObject   playerPrefab;
    [Tooltip("Opcional: niveles de la CPU (Create > Don't Chicken Out > CPU Tuning). Vacío = tabla por defecto.")]
    [SerializeField] private CpuTuningSO  cpuTuning;

    [Tooltip("Seconds between the scene transition finishing and the 3-2-1, "
             + "so the chickens are seen arriving before the countdown.")]
    [SerializeField, Min(0f)] private float lobbyCountdownDelay = 0.5f;

    [Tooltip("Where to go when the level is opened without players (e.g. Play pressed on the level in the editor).")]
    [SerializeField] private string lobbyScene = "Lobby";

    private static int MinPlayers => MatchSetup.MinPlayers;

    private int _seated;

    /// <summary>Prototipo (sandbox): Play directo en el nivel, en el editor. Ver <see cref="Sandbox"/>.</summary>
    public static bool IsSandbox { get; private set; }

    /// <summary>Prototipo (sandbox): la del muñeco quieto: cámara fija, sin listón y con huevo propio. La de 3 CPU juega normal.</summary>
    public static bool IsDummySandbox { get; private set; }

    private void Awake()
    {
        // Leftover from the old in-arena join: if a PlayerInputManager is still
        // in the scene it would spawn extra chickens on any button press.
        if (TryGetComponent(out PlayerInputManager legacyJoin))
            legacyJoin.DisableJoining();
    }

    private void Start()
    {
        IsSandbox = IsDummySandbox = false;
#if UNITY_EDITOR
        if (!MatchSetup.HasSeats && Keyboard.current != null)
        {
            IsSandbox = true;
            IsDummySandbox = !Sandbox.WantsCpuMatch;
            SeatSandbox();
            StartCoroutine(StartMatchWhenVisible());
            return;
        }
#endif
        foreach (LobbySeat seat in MatchSetup.Seats)
        {
            if (seat.IsCpu)
            {
                SeatCpu(seat.Slot, seat.CpuLevel);
                continue;
            }
            if (seat.Device == null || !seat.Device.added)
            {
                Debug.LogWarning($"[PlayersManager] P{seat.Slot + 1}'s device is gone; seat skipped.");
                continue;
            }
            Seat(seat.Device, seat.Scheme, seat.Slot);
        }
        MatchSetup.ClearSeats();

        if (_seated < MinPlayers)
        {
            // Opened directly, or a pad was unplugged during the transition.
            Debug.LogWarning($"[PlayersManager] {_seated} player(s) seated: a level needs {MinPlayers}. Going to the Lobby.");
            SceneManager.LoadScene(lobbyScene);
            return;
        }

        StartCoroutine(StartMatchWhenVisible());
    }

    private IEnumerator StartMatchWhenVisible()
    {
        yield return null; // every Start() has run

        // Wait for the circle transition to open fully, then give the
        // chickens their moment on screen.
        while (SceneTransitionService.Instance != null && SceneTransitionService.Instance.IsTransitioning)
            yield return null;

        if (lobbyCountdownDelay > 0f)
            yield return new WaitForSeconds(lobbyCountdownDelay);

        GameManager.instance.TriggerStartSequence();
    }

#if UNITY_EDITOR
    /// <summary>Prototipo (sandbox): P1 con teclado y mando a la vez, y un muñeco quieto al centro o tres CPU de nivel 5.</summary>
    private void SeatSandbox()
    {
        Seat(Keyboard.current, "Keyboard1", 0);
        PlayerInput p1 = PlayerInput.all[0];
        foreach (Gamepad pad in Gamepad.all)
            UnityEngine.InputSystem.Users.InputUser.PerformPairingWithDevice(pad, p1.user);
        p1.actions.bindingMask = null; // sin esto solo escucha el esquema del teclado

        if (IsDummySandbox)
        {
            SeatCpu(1, 0);
            return;
        }
        for (int slot = 1; slot <= 3; slot++) SeatCpu(slot, 5);
    }
#endif

    /// <param name="slot">Lobby room (0..3): fixes spawn, colour and player index.</param>
    private void Seat(InputDevice device, string schemeName, int slot)
    {
        if (slot < 0 || slot >= spawnPoints.Length || slot >= materialsSO.playerMaterials.Count)
        {
            Debug.LogWarning($"[PlayersManager] No spawn point / material for slot {slot}.");
            return;
        }

        PlayerInput newPlayer = PlayerInput.Instantiate(
            prefab:          playerPrefab,
            playerIndex:     -1,
            controlScheme:   schemeName,
            pairWithDevice:  device
        );

        PlayerController playerController = newPlayer.GetComponent<PlayerController>();
        playerController.TeleportTo(spawnPoints[slot].position);
        GameManager.instance.AddPlayer(
            playerController,
            spawnPoints[slot].position,
            materialsSO.playerMaterials[slot],
            slot
        );
        _seated++;

        newPlayer.SendMessage("OnAssignedScheme", schemeName, SendMessageOptions.DontRequireReceiver);
    }

    /// <summary>
    /// Same prefab as a human, driven by a <see cref="CpuBrain"/> instead of a
    /// device. Built inside an inactive holder so neither PlayerInput (would
    /// grab a free pad or the keyboard) nor the input handler (would bind
    /// actions that hear every device) wake up as a human first.
    /// </summary>
    private void SeatCpu(int slot, int level)
    {
        if (slot < 0 || slot >= spawnPoints.Length || slot >= materialsSO.playerMaterials.Count)
        {
            Debug.LogWarning($"[PlayersManager] No spawn point / material for CPU slot {slot}.");
            return;
        }

        var holder = new GameObject("CpuHolder");
        holder.SetActive(false);

        GameObject cpu = Instantiate(playerPrefab, holder.transform);
        cpu.name = $"CPU_P{slot + 1}";
        if (cpu.TryGetComponent(out PlayerInput playerInput)) playerInput.enabled = false;
        cpu.GetComponent<PlayerInputHandler>().DriveByCpu();
        bool dummy = level == 0; // Prototipo (sandbox): sin cerebro no hace nada
        if (!dummy) cpu.AddComponent<CpuBrain>().Configure(level, CpuLevels.Get(level, cpuTuning));

        cpu.transform.SetParent(null, true); // wakes up here, already a CPU
        Destroy(holder);

        PlayerController playerController = cpu.GetComponent<PlayerController>();
        Vector3 spawn = spawnPoints[slot].position;
        if (dummy && Camera.main != null) spawn.x = Camera.main.transform.position.x;
        playerController.TeleportTo(spawn);
        GameManager.instance.AddPlayer(
            playerController,
            spawn,
            materialsSO.playerMaterials[slot],
            slot
        );
        playerController.SetDisplayName(dummy ? "Muñeco" : $"CPU {slot + 1} · Nv{CpuLevels.Clamp(level)}");
        if (dummy) gameObject.AddComponent<Sandbox>().Setup(playerController);
        _seated++;
    }
}
