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

    /// <summary>Prototipo: Play directo en el nivel con muñeco de pruebas (sandbox). Ahí no se suman rondas.</summary>
    public static bool IsSandbox { get; private set; }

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
        IsSandbox = _dummyPad != null;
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
    // Prototipo (sandbox): torrecita fija bajo el muñeco, para probar cosas en altura (teletransporte).
    [Header("Prototipo (sandbox)")]
    [SerializeField] private bool sandboxTower = true;
    [SerializeField] private int  sandboxTowerHeight = 3;   // en bloques
    [SerializeField] private float sandboxTowerWide = 6f;   // ancho (renombrado para que la escena tome el valor nuevo)
    [SerializeField] private bool sandboxDummyPatrol = true; // el muñeco va y viene sobre la torre
    private float _towerX, _towerHalf;

    /// <summary>Levanta la torre sobre el suelo bajo <paramref name="at"/> y devuelve dónde aparece el muñeco (encima).</summary>
    private Vector3 BuildSandboxTower(Vector3 at)
    {
        RaycastHit2D hit = Physics2D.Raycast(at + Vector3.up * 5f, Vector2.down, 60f, 1 << LayerMask.NameToLayer("Ground"));
        float floor = hit.collider != null ? hit.point.y : at.y - 1f;

        var tower = new GameObject("SandboxTower") { layer = LayerMask.NameToLayer("Ground") };
        tower.transform.position = new Vector3(at.x, floor + sandboxTowerHeight * 0.5f, 0f);
        var sr = tower.AddComponent<SpriteRenderer>();
        sr.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        sr.color  = new Color(0.55f, 0.38f, 0.22f, 1f);
        tower.transform.localScale = new Vector3(sandboxTowerWide, sandboxTowerHeight, 1f);
        _towerX = at.x; _towerHalf = sandboxTowerWide * 0.5f;
        tower.AddComponent<BoxCollider2D>(); // tamaño 1x1 escalado = la torre entera

        return new Vector3(at.x, floor + sandboxTowerHeight + 1.5f, at.z);
    }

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
        {
            spawn.x = Camera.main.transform.position.x;
            // Prototipo (sandbox): torre + muñeco que patrulla, apagados. Quitar el comentario para volver a usarlos.
            // if (sandboxTower) spawn = BuildSandboxTower(spawn);
        }
        playerController.TeleportTo(spawn);
        GameManager.instance.AddPlayer(
            playerController,
            spawn,
            materialsSO.playerMaterials[slot],
            slot
        );
        _seated++;

        newPlayer.SendMessage("OnAssignedScheme", schemeName, SendMessageOptions.DontRequireReceiver);

        // Prototipo (sandbox): el muñeco camina de un borde a otro de la torre.
        if (false && device != null && device == _dummyPad && sandboxTower && sandboxDummyPatrol) // apagado
        {
            var patrol = newPlayer.gameObject.AddComponent<SandboxDummyPatrol>();
            patrol.Setup(_towerX - _towerHalf + 1.6f, _towerX + _towerHalf - 1.6f); // gira con margen para no caerse por la inercia
        }

        // Prototipo: el muñeco de pruebas es pollo metálico para siempre.
        // if (device != null && device == _dummyPad) newPlayer.gameObject.AddComponent<ForeverMetal>();
    }
}


/// <summary>
/// Prototipo (sandbox): mueve al muñeco de izquierda a derecha entre dos x. Escribe el
/// movimiento en su PlayerInputHandler, así camina, gira y se anima como un jugador.
/// </summary>
public sealed class SandboxDummyPatrol : MonoBehaviour
{
    private PlayerInputHandler _input;
    private float _minX, _maxX, _dir = 1f;

    public void Setup(float minX, float maxX) { _minX = minX; _maxX = maxX; }

    private void Awake() => _input = GetComponent<PlayerInputHandler>();

    private void FixedUpdate()
    {
        if (_input == null) return;
        float x = transform.position.x;
        if (x >= _maxX) _dir = -1f;
        else if (x <= _minX) _dir = 1f;
        _input.ScriptedMove = _dir;
    }

    private void OnDestroy() { if (_input != null) _input.ScriptedMove = null; }
}
