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

    [Tooltip("Seconds between the scene transition finishing and the 3-2-1, "
             + "so the chickens are seen arriving before the countdown.")]
    [SerializeField, Min(0f)] private float lobbyCountdownDelay = 0.5f;

    [Tooltip("Where to go when the level is opened without players (e.g. Play pressed on the level in the editor).")]
    [SerializeField] private string lobbyScene = "Lobby";

    private static int MinPlayers => MatchSetup.MinPlayers;

    private int _seated;
    private InputDevice _dummyPad;

    private void OnDestroy()
    {
        if (_dummyPad != null) InputSystem.RemoveDevice(_dummyPad);
    }

    private void Awake()
    {
        // Leftover from the old in-arena join: if a PlayerInputManager is still
        // in the scene it would spawn extra chickens on any button press.
        if (TryGetComponent(out PlayerInputManager legacyJoin))
            legacyJoin.DisableJoining();
    }

    private void Start()
    {
#if UNITY_EDITOR
        // Prototipo: Play directo en el nivel = P1 con mando si hay uno conectado, si no teclado (WASD), sin pasar por el Lobby.
        if (!MatchSetup.HasSeats)
        {
            // Limpia muñecos de sesiones anteriores y elige un mando REAL (nunca el virtual del muñeco).
            foreach (InputDevice d in new System.Collections.Generic.List<InputDevice>(InputSystem.devices))
                if (d.name.StartsWith("DummyPad")) InputSystem.RemoveDevice(d);
            Gamepad realPad = null;
            foreach (Gamepad g in Gamepad.all)
                if (!g.name.StartsWith("DummyPad") && (realPad == null || g == Gamepad.current)) realPad = g;

            if (realPad != null)
                MatchSetup.SetSeats(new[] { new LobbySeat { Slot = 0, Device = realPad, Scheme = "Gamepad" } });
            else if (Keyboard.current != null)
                MatchSetup.SetSeats(new[] { new LobbySeat { Slot = 0, Device = Keyboard.current, Scheme = "Keyboard1" } });

            // Muñeco de pruebas: un segundo pollo quieto al centro, para patearlo. Va emparejado a un
            // mando virtual que nunca manda nada, así no le roba el input a P1.
            if (MatchSetup.HasSeats)
            {
                _dummyPad = InputSystem.AddDevice<Gamepad>("DummyPad");
                var seats = new System.Collections.Generic.List<LobbySeat>(MatchSetup.Seats)
                    { new LobbySeat { Slot = 1, Device = _dummyPad, Scheme = "Gamepad" } };
                MatchSetup.SetSeats(seats);
            }
        }
#endif
        foreach (LobbySeat seat in MatchSetup.Seats)
        {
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
        Vector3 spawn = spawnPoints[slot].position;
        // Prototipo: el muñeco aparece al centro de la cámara.
        if (device != null && device == _dummyPad && Camera.main != null)
            spawn.x = Camera.main.transform.position.x;
        playerController.TeleportTo(spawn);
        GameManager.instance.AddPlayer(
            playerController,
            spawn,
            materialsSO.playerMaterials[slot],
            slot
        );
        _seated++;

        newPlayer.SendMessage("OnAssignedScheme", schemeName, SendMessageOptions.DontRequireReceiver);
    }
}
