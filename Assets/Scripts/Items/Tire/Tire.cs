using DG.Tweening;
using UnityEngine;

/// <summary>
/// Llanta (item catalog #5). Replaces the old placeable spring disc (design
/// decision, ago 2026): carried like any holdable but thrown on the place
/// input. It sticks where it first lands — pushing the player it hits, if
/// any — and stays there for the whole round as a trampoline that works for
/// everyone. Keeps the original disc's bounce feel and squash animation.
/// GDD (nov 2026): about 2x2 blocks; whoever hits it is sent back the way
/// they came (their whole velocity is reversed); pieces just rest on it. A
/// kick slides it (it bounces off walls and pieces, pushes chickens, and what
/// sat on it loses its support) and it sticks again where it stops. Only a
/// blast or the anvil break it.
/// Named SpringDisc until oct 2026.
/// </summary>
public class Tire : ThrowableItem
{
    [SerializeField] private SpriteRenderer spriteRenderer;

    [Header("Bounce Forces")]
    [SerializeField] private Vector2 bounceForce;

    [SerializeField, Tooltip("Prototipo: velocidad fija del rebote (solo cambia la dirección). Un salto es 16; el tope de lanzamiento es 20.")]
    private float bounceSpeed = 20f;

    [SerializeField, Tooltip("Prototipo: tope de la velocidad hacia arriba del rebote (15 ≈ 4 bloques; un salto es 3,5).")]
    private float bounceMaxUpSpeed = 15f;

    [SerializeField, Tooltip("Prototipo: elevación mínima del rebote de lado, para que salga en arco y no pegado al suelo.")]
    private float bounceSideLift = 6f;

    [SerializeField, Tooltip("Prototipo: al chocarla desde abajo, velocidad máxima hacia abajo (menos = más tiempo en el aire y más recorrido de lado).")]
    private float bounceUnderDown = 8f;

    private const float BounceCooldown = 0.15f; // prototipo: un rebote por contacto, sin encadenar
    private PlayerController _lastBounced;
    private float _lastBounceTime = -1f;

    [SerializeField, Tooltip("Empuje al jugador si el proyectil lo golpea en vuelo (doc: 'lo empuja y queda suspendida').")]
    private Vector2 hitPushForce = new Vector2(8f, 6f);

    [Header("Collission Settings")]
    [SerializeField] private LayerMask detectLayer;

    [Header("Animation Settings")]
    [SerializeField] private float animationDuration;
    [SerializeField] private float animationScaleAmount;
    [SerializeField] private Ease animationEasing;

    private Sequence squashAnimation;
    private Vector3 spriteBaseScale;

    [Header("Patada (GDD)")]
    [SerializeField, Min(0f), Tooltip("Fracción de la patada que la desliza.")]
    private float kickPushScale = 0.45f;

    [SerializeField, Min(0f), Tooltip("Rozamiento mientras se desliza.")]
    private float slideDamping = 3f;

    [SerializeField, Min(0.01f), Tooltip("Por debajo de esta velocidad se vuelve a quedar fija.")]
    private float refixSpeed = 0.35f;

    private bool _stuck;
    private bool _sliding;
    private PhysicsMaterial2D _slideMaterial;

    void Awake()
    {
        spriteBaseScale = spriteRenderer.transform.localScale;

        if (TryGetComponent(out KickResponse kick))
            kick.KickOverride = OnKicked;

        _slideMaterial = new PhysicsMaterial2D("TireSlide") { bounciness = 0.6f, friction = 0f };
    }

    private void FixedUpdate()
    {
        if (_sliding && rb2d.linearVelocity.magnitude < refixSpeed)
            Stick();
    }

    /// <summary>Broken by a blast or the anvil (the only things that can, GDD).</summary>
    public void Break()
    {
        if (!Launched && !_stuck) return; // still waiting in a slot
        gameObject.SetActive(false);
    }

    private bool OnKicked(Vector2 impulse)
    {
        if (!_stuck && !_sliding) return false; // in flight: as usual

        _stuck   = false;
        _sliding = true;

        rb2d.bodyType      = RigidbodyType2D.Dynamic;
        rb2d.gravityScale  = 0f;
        rb2d.linearDamping = slideDamping;
        foreach (Collider2D col in colliders)
            if (col != null) col.sharedMaterial = _slideMaterial;

        // Prototipo: sale en la dirección de la patada (también hacia arriba o abajo), no solo de lado.
        rb2d.linearVelocity = impulse * kickPushScale;
        return true;
    }

    protected override void OnCollisionEnter2D(Collision2D collision)
    {
        // Sliding after a kick: the physics bounces it off walls and pieces and
        // shoves chickens; it sticks again when it slows down (FixedUpdate).
        if (_sliding) return;

        if (!_stuck)
        {
            base.OnCollisionEnter2D(collision);
            return;
        }

        Bounce(collision);
    }

    // Prototipo: también rebota si ya estabas apoyado (antes solo al primer contacto).
    private void OnCollisionStay2D(Collision2D collision)
    {
        if (_stuck) Bounce(collision);
    }

    protected override void OnProjectileHit(Collision2D collision)
    {
        Rigidbody2D hitBody = collision.collider.attachedRigidbody;

        if (hitBody != null && hitBody.TryGetComponent(out PlayerController victim))
        {
            Vector2 direction = ((Vector2)(victim.transform.position - transform.position)).normalized;
            victim.AddImpulse(Vector2.Scale(direction, hitPushForce), isKick: true, resetSpeed: true);
        }

        Stick();
    }

    private void Stick()
    {
        _stuck   = true;
        _sliding = false;

        rb2d.linearVelocity = Vector2.zero;
        rb2d.bodyType       = RigidbodyType2D.Static;
        foreach (Collider2D col in colliders)
            if (col != null) col.sharedMaterial = null;
    }

    private void Bounce(Collision2D collision)
    {
        if (((1 << collision.gameObject.layer) & detectLayer) == 0) return;

        Rigidbody2D rb = collision.gameObject.GetComponent<Rigidbody2D>();
        PlayerController player = collision.gameObject.GetComponent<PlayerController>();
        if (rb == null || player == null) return;
        if (player == _lastBounced && Time.fixedTime - _lastBounceTime < BounceCooldown) return;
        _lastBounced    = player;
        _lastBounceTime = Time.fixedTime;

        // Prototipo: sale por la línea centro de la llanta → punto de contacto (como una pelota).
        Vector2 contact = collision.contactCount > 0 ? collision.GetContact(0).point : (Vector2)collision.transform.position;
        player.AddImpulse(BounceVelocity(contact), resetSpeed: true);

        SimEvents.Raise(SimEvent.TireBounced, transform.position, this);

        TriggerAnimation();
    }

    /// <summary>
    /// Prototipo (dic 2026): la dirección sale de dónde se toca la llanta (centro → contacto),
    /// siempre con la misma fuerza. Reemplaza "por donde viniste" del GDD.
    /// </summary>
    public Vector2 BounceVelocity(Vector2 contactPoint)
    {
        Vector2 centre = TryGetComponent(out CircleCollider2D circle) ? (Vector2)circle.bounds.center : rb2d.position;
        Vector2 dir = contactPoint - centre;
        if (dir.sqrMagnitude < 0.0001f) dir = Vector2.up;
        Vector2 v = dir.normalized * bounceSpeed;
        v.y = Mathf.Min(v.y, bounceMaxUpSpeed);
        if (v.y > -0.5f * bounceSpeed)
            v.y = Mathf.Max(v.y, bounceSideLift); // de lado o arriba: sale en arco
        else
            v.y = Mathf.Max(v.y, -bounceUnderDown); // desde abajo: el lado sale proporcional al punto de choque; baja menos fuerte
        return v;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        _stuck   = false;
        _sliding = false;

        // Pooled: never come back squashed.
        squashAnimation?.Kill();
        spriteRenderer.transform.localScale = spriteBaseScale;
    }

    // Only the rubber (spriteRenderer, Item-LlantaBack) squashes, in place: it
    // no longer recoils sideways, which pulled it off the rigid hub on top
    // (Item-LlantaFront) and showed the hole inside (design, oct 2026). The hub
    // is a sibling and stays still, so the root is never scaled here — which
    // also keeps its facing flip intact.
    private void TriggerAnimation()
    {
        Transform rubber = spriteRenderer.transform;
        Vector3 squashed = spriteBaseScale * animationScaleAmount;

        if (squashAnimation != null && squashAnimation.IsActive())
            squashAnimation.Kill();
        rubber.localScale = spriteBaseScale;

        squashAnimation = DOTween.Sequence();
        squashAnimation.Append(rubber.DOScale(squashed, animationDuration / 2).SetEase(animationEasing));
        squashAnimation.Append(rubber.DOScale(spriteBaseScale, animationDuration / 2).SetEase(animationEasing));
        squashAnimation.Play();
    }
}
