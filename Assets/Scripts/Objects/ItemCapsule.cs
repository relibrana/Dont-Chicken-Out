using UnityEngine;

/// <summary>
/// The egg capsule. Breaks on the first hit (design, oct 2026: no damage
/// states) and hands an item from the weighted pool to whoever broke it.
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
public class ItemCapsule : MonoBehaviour, IDamageable
{
    private Rigidbody2D _rb;
    private bool        _armInterpolation;

    // Prototipo: un huevo con una pieza encima se pone rojo en 1 s y se rompe sin dar ítem;
    // lo que tenía encima cae. Si le quitan la pieza antes, vuelve a la normalidad.
    private const float CrushTime = 1f;
    private Collider2D     _col;
    private SpriteRenderer _sprite;
    private Color          _baseColor = Color.white;
    private float          _crushTimer;
    private static readonly Collider2D[] CrushHits = new Collider2D[8];

    private void Awake()
    {
        _rb     = GetComponent<Rigidbody2D>();
        _col    = GetComponent<Collider2D>();
        _sprite = GetComponentInChildren<SpriteRenderer>();
        if (_sprite != null) _baseColor = _sprite.color;
    }

    // Pooled: HorizontalSpawner moves the capsule right after activating it.
    // Interpolation (smooth drawing between physics ticks) is armed one tick
    // later, or it would draw the egg sliding from where it was last disabled.
    private void OnEnable()
    {
        _rb.interpolation = RigidbodyInterpolation2D.None;
        _armInterpolation = true;
        _crushTimer       = 0f;
        if (_sprite != null) _sprite.color = _baseColor;
    }

    private bool HasPieceOnTop()
    {
        if (_col == null) return false;
        Bounds b = _col.bounds;
        var filter = new ContactFilter2D();
        filter.NoFilter();
        filter.useTriggers = false;
        int n = Physics2D.OverlapBox(new Vector2(b.center.x, b.max.y + 0.06f), new Vector2(b.size.x * 0.8f, 0.1f), 0f, filter, CrushHits);
        for (int i = 0; i < n; i++)
        {
            BlockScript piece = CrushHits[i].GetComponentInParent<BlockScript>();
            if (piece != null && piece.IsPlacedPiece) return true;
        }
        return false;
    }

    private void FixedUpdate()
    {
        _crushTimer = HasPieceOnTop() ? _crushTimer + Time.fixedDeltaTime : 0f;
        if (_sprite != null) _sprite.color = Color.Lerp(_baseColor, Color.red, Mathf.Clamp01(_crushTimer / CrushTime));
        if (_crushTimer >= CrushTime) { BreakLost(); return; }

        if (!_armInterpolation) return;

        _rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        _armInterpolation = false;
    }

    // Prototipo: si el huevo cae sobre la cabeza de un pollo (o se queda apoyado encima), se rompe
    // y el ítem es para ese pollo, igual que si lo hubiera golpeado saltando.
    private void OnCollisionEnter2D(Collision2D collision) => BreakOnHead(collision);
    private void OnCollisionStay2D(Collision2D collision)  => BreakOnHead(collision);

    private void BreakOnHead(Collision2D collision)
    {
        if (collision.rigidbody == null || !collision.rigidbody.TryGetComponent(out PlayerController player)) return;
        if (!player.isOnGame || collision.contactCount == 0) return;
        // Solo si el pollo está debajo (su cabeza a la altura de la base del huevo): de lado no cuenta.
        if (collision.collider.bounds.max.y > _col.bounds.min.y + 0.15f) return;
        TakeDamage(1, player);
    }

    public void TakeDamage(int amount, PlayerController player)
    {
        if (amount <= 0) return;

        // Two kicks landing in the same physics step both reach here; only the
        // first one may break the egg, or it would hand out two items.
        if (!gameObject.activeInHierarchy) return;

        SimEvents.Raise(SimEvent.CapsuleHit, transform.position, this);
        Break(player);
    }

    /// <summary>Broken by a blast or the anvil: nobody gets the item (GDD).</summary>
    public void BreakLost()
    {
        if (!gameObject.activeInHierarchy) return;
        SimEvents.Raise(SimEvent.CapsuleHit, transform.position, this);
        gameObject.SetActive(false);
    }

    private void Break(PlayerController player)
    {
        PoolingManager poolManager = GameManager.instance.poolManager;

        GameObject rolledPrefab = poolManager.itemsPool != null
            ? poolManager.itemsPool.GetWeightedPrefab(GameplayCamera.ViewThird(player.transform.position.y))
            : null;

        GameObject randomItem = rolledPrefab != null
            ? poolManager.GetPooledItem(rolledPrefab, player.GetBlockPosition())
            : poolManager.GetPooledItem(Random.Range(0, poolManager.pooledItems.Count), player.GetBlockPosition());

        if (randomItem.TryGetComponent(out IInstantItem instantItem))
        {
            instantItem.Apply(player);
            randomItem.SetActive(false);
        }
        else
        {
            // GDD: manual items go to the item slot, apart from the piece in
            // hand. With the slot taken the capsule still breaks and the new
            // item is lost.
            HoldableItem item = randomItem.GetComponent<HoldableItem>();
            player.StoreItem(item);
        }

        gameObject.SetActive(false);
    }
}
