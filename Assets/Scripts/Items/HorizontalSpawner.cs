using DG.Tweening;
using UnityEngine;

public class HorizontalSpawner : MonoBehaviour
{
    [Header("Prototipo")]
    [Tooltip("Marcado: siempre hay un huevo abajo al centro de la cámara; al romperlo aparece otro. No caen más huevos.")]
    [SerializeField] private bool testCapsuleAtCenter = true;
    [SerializeField] private float testCapsuleHeight = 1.5f; // sobre el borde inferior de la cámara
    [SerializeField] private float testCapsuleOffsetX = -4f;  // a la izquierda del centro (el muñeco está al centro)
    [Tooltip("Marcado: cae un solo huevo (como en la partida normal) a los X segundos de empezar la ronda. Manda sobre el huevo de abajo.")]
    [SerializeField] private bool fallingCapsuleOnce = false; // renombrado para que la escena tome el nuevo valor
    [SerializeField] private float singleFallingDelay = 3f;

    [Header("Configuración de Spawn")]
    [SerializeField] private float spawnTime = 2f;
    [SerializeField] private float spawnTimeModifier = 0.5f;

    [Header("Rango Horizontal")]
    [SerializeField] private float xMin;
    [SerializeField] private float xMax;
    [SerializeField] private float xOffset;
    [SerializeField] private float yOffset;

    private Sequence spawnSequence;

    private void Start()
    {
        GameManager.instance.OnGame    += StartSpawn;
        GameManager.instance.OnGameEnd += StopSpawn;
    }

    private bool _running;

    // Prototipo: con el huevo de prueba, aparece al instante en cuanto no hay ninguno.
    private void FixedUpdate()
    {
        if (_running && testCapsuleAtCenter && !fallingCapsuleOnce) SpawnTestCapsule();
    }

    private void StartSpawn()
    {
        _running = true;
        spawnSequence?.Kill();
        if (fallingCapsuleOnce)
        {
            spawnSequence = DOTween.Sequence().AppendInterval(singleFallingDelay).AppendCallback(SpawnFalling);
            return;
        }
        ScheduleNextSpawn();
    }

    /// <summary>
    /// Builds a one-shot Sequence with a fresh random interval each cycle.
    /// When it fires it spawns and immediately schedules the next one,
    /// avoiding the SetLoops ambiguity that caused the double-spawn.
    /// </summary>
    private void ScheduleNextSpawn()
    {
        float interval = spawnTime + GetRandomModifier();

        spawnSequence = DOTween.Sequence();
        spawnSequence.AppendInterval(interval);
        spawnSequence.AppendCallback(() =>
        {
            Spawn();
            ScheduleNextSpawn();
        });
    }

    private void StopSpawn()
    {
        _running = false;
        spawnSequence?.Kill();
        spawnSequence = null;
    }

    private float GetRandomModifier() => Random.Range(0, spawnTimeModifier);

    private void Spawn()
    {
        if (testCapsuleAtCenter) { SpawnTestCapsule(); return; }
        SpawnFalling();
    }

    private void SpawnFalling()
    {
        if (GameManager.instance.playersPosX.Count == 0) return;

        int   randomPlayerIndex = Random.Range(0, GameManager.instance.playersPosX.Count);
        float playerXPos        = GameManager.instance.playersPosX[randomPlayerIndex];

        float xPos = playerXPos + Random.Range(-xOffset, xOffset);

        Vector3 localPos = new Vector3(Mathf.Clamp(xPos, xMin, xMax), yOffset, 0);
        Vector3 worldPos = transform.TransformPoint(localPos);

        GameObject capsuleObj = GameManager.instance.poolManager.GetCapsule();
        capsuleObj.transform.position = worldPos;
    }

    // Prototipo: un solo huevo a la vez, abajo al centro de la cámara.
    private void SpawnTestCapsule()
    {
        PoolingManager pool = GameManager.instance.poolManager;
        foreach (GameObject c in pool.capsuleList)
            if (c != null && c.activeSelf) return;

        Camera cam = Camera.main;
        if (cam == null) return;
        Vector3 c0 = cam.transform.position;
        pool.GetCapsule().transform.position = new Vector3(c0.x + testCapsuleOffsetX, c0.y - cam.orthographicSize + testCapsuleHeight, 0f);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color  = Color.yellow;
        Gizmos.matrix = transform.localToWorldMatrix;

        Vector3 start = new Vector3(xMin, yOffset, 0);
        Vector3 end   = new Vector3(xMax, yOffset, 0);

        Gizmos.DrawLine(start, end);
        Gizmos.DrawLine(start + Vector3.up * 0.2f, start + Vector3.down * 0.2f);
        Gizmos.DrawLine(end   + Vector3.up * 0.2f, end   + Vector3.down * 0.2f);
    }
}