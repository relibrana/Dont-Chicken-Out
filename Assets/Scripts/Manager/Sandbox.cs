using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Prototipo (sandbox): zona de pruebas al darle Play directo a un nivel en el editor. NO es comportamiento del juego.
/// Hay dos, y se elige en Tools > Don't Chicken Out > Zona de pruebas contra 3 CPU, antes de darle Play. En ninguna se suman rondas.
/// 1) Contra 3 CPU de nivel 5 (marcada): partida normal, con cámara, listón y huevos. Nada de esta clase actúa.
/// 2) Con el muñeco (desmarcada). PlayersManager la monta: P1 (teclado y mando a la vez) + un muñeco quieto, sin listón y con la cámara fija.
/// - Siempre hay un huevo abajo a la izquierda. Del 1 al 5 se elige qué da: papa caliente (el ovni), súper patada, sus alternativas 1 y 2, o moco.
/// - Con 6 el huevo cae sobre P1 y el ítem se sortea según la fila en la que está, como en el juego; 6 otra vez lo vuelve a soltar.
/// - El muñeco empieza normal; con G se vuelve gordo para siempre o se le quita.
/// - Cabezazo: dos piezas cuadradas pegadas, a tres bloques del suelo, que vuelven al romperse. H lanza a P1 hacia
///   arriba, como un golpe. Provisional: quitar al terminar de probarlo.
/// </summary>
public sealed class Sandbox : MonoBehaviour
{
    /// <summary>El único ítem que sueltan los huevos. Null = reparto normal.</summary>
    public static GameObject ForcedItem { get; private set; }

    private static readonly Vector2 EggOffset = new(-4f, 1.5f); // desde el centro / el borde inferior de la cámara

    private static readonly string[] ChoiceNames = { "ovni", "súper patada", "alternativa 1", "alternativa 2", "moco" };
    private readonly GameObject[] _choices = new GameObject[5];

    private PlayerController   _dummy;
    private MetalChickenPickup _fatPickup;
    private bool  _dummyFat;
    private float _nextRenew;
    private float _eggBackAt; // sorteo por fila: cuándo cae el siguiente

    // Cabezazo: x del borde izquierdo de cada pieza (2 de ancho). FloorCollider de Main_Level acaba en -4.51.
    private static readonly Vector2[] PieceSpots = { new(3f, -4.51f + 3.5f), new(5f, -4.51f + 3.5f) };
    private readonly BlockScript[] _pieces = new BlockScript[2];
    private readonly float[]       _pieceBackAt = new float[2];
    private PlayerController _p1;

#if UNITY_EDITOR
    private const string CpuMenu = "Tools/Don't Chicken Out/Zona de pruebas contra 3 CPU";

    public static bool WantsCpuMatch => UnityEditor.EditorPrefs.GetBool(CpuMenu, true);

    [UnityEditor.MenuItem(CpuMenu)]
    private static void ToggleCpuMatch() => UnityEditor.EditorPrefs.SetBool(CpuMenu, !WantsCpuMatch);

    [UnityEditor.MenuItem(CpuMenu, true)]
    private static bool CheckCpuMatch()
    {
        UnityEditor.Menu.SetChecked(CpuMenu, WantsCpuMatch);
        return true;
    }
#endif

    public void Setup(PlayerController dummy) => _dummy = dummy;

    private void Start()
    {
        _p1 = PlayerInput.all[0].GetComponent<PlayerController>();
        foreach (ItemData item in GameManager.instance.poolManager.itemsPool.items)
            if (item?.prefab != null && item.prefab.TryGetComponent(out _fatPickup)) break;
        foreach (ItemData item in GameManager.instance.poolManager.itemsPool.items)
        {
            if (item?.prefab == null) continue;
            if (item.prefab.TryGetComponent(out HotPotatoPickup _)) _choices[0] = item.prefab;
            if (item.prefab.TryGetComponent(out SuperKickPickup kick)) _choices[1 + (int)kick.Version] = item.prefab;
            if (item.prefab.TryGetComponent(out MocoProjectile _)) _choices[4] = item.prefab;
        }
        ForcedItem = _choices[1]; // con el que empieza

        GameObject square = GameManager.instance.poolManager.pooledBlocks
            .Find(b => b.pooledObjPrefab != null && b.pooledObjPrefab.name == "Block_Square").pooledObjPrefab;
        for (int i = 0; i < _pieces.Length; i++)
        {
            _pieces[i] = Instantiate(square, PieceSpots[i], Quaternion.identity).GetComponent<BlockScript>();
            HangPiece(i);
        }
    }

    /// <summary>Una pieza de verdad, colocada como la de un jugador, pero quieta en el aire.</summary>
    private void HangPiece(int i)
    {
        BlockScript piece = _pieces[i];
        piece.gameObject.SetActive(false); // vida completa y sin golpes, como al volver del pool
        piece.transform.position = PieceSpots[i];
        piece.gameObject.SetActive(true);
        piece.SetBlockSprite((i == 0 ? _p1 : _dummy).BlockSprite); // un color cada una, para ver cuál recibe el golpe
        piece.StartHold();
        piece.PlacementChecked = true;
        piece.PlaceHoldable();
        piece.Body.constraints = RigidbodyConstraints2D.FreezeAll;
        _pieceBackAt[i] = 0f;
    }

    private void OnDestroy() => ForcedItem = null;

    private void Update()
    {
        for (int i = 0; i < _pieces.Length; i++)
        {
            bool gone = !_pieces[i].gameObject.activeSelf || ((Vector2)_pieces[i].transform.position - PieceSpots[i]).sqrMagnitude > 0.25f;
            if (!gone) continue;
            if (_pieceBackAt[i] == 0f) _pieceBackAt[i] = Time.time + 1f;
            else if (Time.time >= _pieceBackAt[i]) HangPiece(i);
        }

        for (int i = 0; Keyboard.current != null && i < _choices.Length; i++)
            if (Keyboard.current[Key.Digit1 + i].wasPressedThisFrame && _choices[i] != null) ForcedItem = _choices[i];

        if (Keyboard.current != null && Keyboard.current.digit6Key.wasPressedThisFrame)
        {
            ForcedItem = null;
            _eggBackAt = Time.time;
            foreach (GameObject egg in GameManager.instance.poolManager.capsuleList)
                if (egg != null) egg.SetActive(false);
        }

        if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
            _p1.AddImpulse(new Vector2(0f, 14f), isKick: true, resetSpeed: true); // 14 = kickForce.y de MateoSet1

        if (Keyboard.current == null || !Keyboard.current.gKey.wasPressedThisFrame) return;
        _dummyFat  = !_dummyFat;
        _nextRenew = 0f;
        if (!_dummyFat && _dummy.TryGetComponent(out MetalChickenState fat)) fat.EndState();
    }

    private void FixedUpdate()
    {
        if (!GameManager.instance.IsRoundLive) return;

        if (_dummyFat && _fatPickup != null && _dummy.isOnGame && Time.time >= _nextRenew)
        {
            _nextRenew = Time.time + 1f;
            _fatPickup.Apply(_dummy); // ya activo, solo renueva el tiempo
        }

        PoolingManager pool = GameManager.instance.poolManager;
        foreach (GameObject egg in pool.capsuleList)
            if (egg != null && egg.activeSelf) { _eggBackAt = Time.time + 3f; return; }

        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 c = cam.transform.position;
        if (ForcedItem == null)
        {
            if (Time.time >= _eggBackAt)
                pool.GetCapsule().transform.position = new Vector3(_p1.transform.position.x, c.y + cam.orthographicSize + 1f, 0f);
            return;
        }
        pool.GetCapsule().transform.position = new Vector3(c.x + EggOffset.x, c.y - cam.orthographicSize + EggOffset.y, 0f);
    }

    private void OnGUI()
    {
        GUI.Label(new Rect(10f, 10f, 900f, 24f), $"Zona de pruebas · 1 ovni, 2 súper patada, 3 alternativa 1, 4 alternativa 2, 5 moco, 6 según la fila (ahora: {(ForcedItem == null ? "según la fila" : ChoiceNames[Mathf.Max(0, System.Array.IndexOf(_choices, ForcedItem))])}) · G: muñeco {(_dummyFat ? "gordo" : "normal")} · H: lánzate hacia arriba");
    }
}
