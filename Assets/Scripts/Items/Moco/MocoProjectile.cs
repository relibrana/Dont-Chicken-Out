using UnityEngine;

/// <summary>
/// Moco (GDD, nov 2026). Thrown in the common arc, it splats on the first
/// thing it hits; below the view it is lost. A kick deflects it in flight (a
/// moco can be sent back).
///  - Hits a chicken: stuck on the spot, even in the air (MocoStuckState).
///  - Hits a piece: the whole piece turns mucous (MocoPiece) and catches the
///    first chicken that touches or kicks it, then goes back to normal.
///  - Prototipo: hits a wall or the floor: it no longer bounces, it leaves a
///    trap one block long there (MocoPatch).
///  - Prototipo: anything else that moves (egg, bomb, tire): it is lost.
/// Stuck chickens mash jump or kick to break free (about five presses); a kick
/// from someone else frees them at once.
///
/// Art (NewArt/Moco, all green): the item and the moco flying are Item_MocoSplash
/// (Arte) recoloured; the rest is an AI placeholder, not made by Arte: frames 0-1
/// splash, then loop.
/// </summary>
public sealed class MocoProjectile : ThrowableItem
{
    [Header("Moco")]
    [SerializeField, Min(1), Tooltip("Vida del moco: pulsaciones de salto o patada para liberarse (GDD: unas cinco).")]
    private int strugglePresses = 5;

    [SerializeField, Min(0f), Tooltip("Puntos que quita cada patada o salto.")]
    private float kickStrugglePoints = 1f;

    [SerializeField, Min(0f), Tooltip("Puntos que quita cada pulsación de movimiento (GDD: 0, solo salto o patada).")]
    private float moveStrugglePoints = 0f;

    [SerializeField, Min(0f), Tooltip("Puntos que se recuperan por segundo. 0 = sin descarga (GDD).")]
    private float struggleDrainPerSecond = 0f;

    [SerializeField, Min(0f), Tooltip("Cuánto se desplaza el pollo al forcejear con movimiento, en unidades.")]
    private float moveYank = 0.08f;

    [SerializeField, Min(0f), Tooltip("Lo mismo al forcejear con salto o patada: más amplio y marcado.")]
    private float kickYank = 0.18f;

    [SerializeField, Min(0.1f), Tooltip("Velocidad a la que el moco devuelve al pollo al centro (unidades/s).")]
    private float yankDecay = 1.2f;

    [SerializeField, Min(0.5f), Tooltip("Tope de tiempo pegado (accesibilidad): se libera solo al cumplirse.")]
    private float maxStuckSeconds = 3f;

    [Header("Vuelo")]
    [SerializeField, Min(0f), Tooltip("Tras desviarlo de una patada, segundos en los que no pega a nadie (para no pegar al que patea).")]
    private float deflectGraceSeconds = 0.15f;

    [Header("Arte")]
    [SerializeField, Tooltip("0 ítem, 1 en vuelo: los de Arte (Item_MocoSplash) pintados de verde.")]
    private Sprite[] splatFrames;

    [SerializeField, Min(0)] private int flyingFrame = 1;

    [SerializeField, Tooltip("Mancha en el suelo y en una pared izquierda (en la derecha se voltea), y capa sobre cada bloque: 0-1 salpica, el resto en bucle. Placeholders hechos con IA, no son de Arte.")]
    private Sprite[] floorFrames;
    [SerializeField] private Sprite[] wallFrames;
    [SerializeField] private Sprite[] pieceFrames;

    [SerializeField, Tooltip("Moco sobre el pollito atrapado, de entero a casi roto, y la gota que salta en cada golpe.")]
    private Sprite[] stuckStages;
    [SerializeField] private Sprite dropSprite;

    [SerializeField, Min(1f)] private float gooFps = 8f;
    private const int LoopFrom = 2;

    private bool    _done;
    private float   _deflectedAt = float.NegativeInfinity;
    private Sprite  _itemSprite;

    private bool HasArt => splatFrames != null && splatFrames.Length > 0;

    private void Awake()
    {
        if (spriteRenderers.Count > 0 && spriteRenderers[0] != null)
            _itemSprite = spriteRenderers[0].sprite;

        if (TryGetComponent(out KickResponse kick))
            kick.KickOverride = OnKicked;
    }

    private void FixedUpdate()
    {
        // Fell below the view without hitting anything: lost.
        if (Launched && !_done && transform.position.y < GameplayCamera.BottomY(float.NegativeInfinity) - 2f)
            Finish();
    }

    protected override void Launch()
    {
        base.Launch();
        if (HasArt && flyingFrame < splatFrames.Length && spriteRenderers.Count > 0)
            spriteRenderers[0].sprite = splatFrames[flyingFrame];
    }

    protected override void OnProjectileHit(Collision2D collision)
    {
        if (_done) return;

        Rigidbody2D hitBody = collision.collider.attachedRigidbody;

        if (hitBody != null && hitBody.TryGetComponent(out PlayerController victim))
        {
            if (Time.time - _deflectedAt < deflectGraceSeconds) return;
            if (!victim.isOnGame) return;

            StickPlayer(victim);
            Finish();
            return;
        }

        BlockScript piece = collision.collider.GetComponentInParent<BlockScript>();
        if (piece != null && piece.gameObject.activeInHierarchy)
        {
            CoverPiece(piece);
            Finish();
            return;
        }

        // Prototipo: paredes y suelo ya no lo rebotan; se queda pegado ahí. Lo que se mueve (huevo, bomba, llanta) no se mancha.
        if ((hitBody == null || hitBody.bodyType == RigidbodyType2D.Static) && collision.contactCount > 0)
        {
            ContactPoint2D contact = collision.GetContact(0);
            SpriteRenderer look = spriteRenderers[0];
            MocoPatch.Spawn(contact.point, contact.normal, floorFrames, wallFrames, gooFps, LoopFrom,
                            look.sortingLayerID, look.sortingOrder + 1, StickPlayer);
        }
        Finish();
    }

    /// <summary>A kick in flight sends it the other way, at full throw speed.</summary>
    private bool OnKicked(Vector2 impulse)
    {
        if (!Launched || _done) return true;

        float sign = impulse.x != 0f ? Mathf.Sign(impulse.x) : 1f;
        float rad  = launchAngle * Mathf.Deg2Rad;
        rb2d.linearVelocity = new Vector2(Mathf.Cos(rad) * sign, Mathf.Sin(rad)) * throwSpeed;
        _deflectedAt = Time.time;
        return true;
    }

    private void CoverPiece(BlockScript piece)
    {
        if (!piece.TryGetComponent(out MocoPiece moco))
            moco = piece.gameObject.AddComponent<MocoPiece>();

        moco.Apply(pieceFrames, gooFps, LoopFrom, StickPlayer);
    }

    /// <summary>Glues a chicken in place with this moco's values. Also called later by a mucous piece or a patch.</summary>
    private void StickPlayer(PlayerController victim)
    {
        if (victim == null) return;
        if (!victim.TryGetComponent(out MocoStuckState state))
            state = victim.gameObject.AddComponent<MocoStuckState>();
        if (state.IsActive || state.HasReleaseImmunity) return;

        state.Activate(
            strugglePresses,
            kickStrugglePoints,
            moveStrugglePoints,
            struggleDrainPerSecond,
            maxStuckSeconds,
            moveYank,
            kickYank,
            yankDecay,
            stuckStages,
            dropSprite);
    }

    private void Finish()
    {
        _done = true;
        gameObject.SetActive(false);
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        _done        = false;
        _deflectedAt = float.NegativeInfinity;
        if (spriteRenderers.Count > 0 && spriteRenderers[0] != null && _itemSprite != null)
            spriteRenderers[0].sprite = _itemSprite;
    }
}
