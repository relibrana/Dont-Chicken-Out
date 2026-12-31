using UnityEngine;

public class KickCollider : MonoBehaviour
{
    public Vector2 forceDirection;
    public PlayerController playerController;

    // A kick damages a piece once, however many of its blocks it touches (GDD).
    // The collider is switched on per kick by the animation, so this resets then.
    private readonly System.Collections.Generic.HashSet<Object> _damagedThisKick = new();

    // Prototipo (pollo gordo): el que lo patea sale rebotado en su panza. Perilla: 1 = como si le dieran una patada normal.
    private const float BellyBounce = 0.64f;

    private void OnEnable() => _damagedThisKick.Clear();

    private void OnTriggerEnter2D(Collider2D other)
    {
        // A mucous piece catches whoever kicks it and absorbs that kick: no
        // damage, no push (GDD). Once per kick.
        if (other.attachedRigidbody != null
            && other.attachedRigidbody.TryGetComponent(out MocoPiece moco) && moco.IsActive)
        {
            if (_damagedThisKick.Add(moco)) moco.Catch(playerController);
            return;
        }

        SuperKickState superKick = null;
        // Nivel de la carga al soltar. 1 (media barra) = rompe bloques y noquea; 2 (llena) = mata.
        int superLevel = playerController != null && playerController.TryGetComponent(out superKick)
            ? superKick.ChargedLevel : 0;
        bool superActive = superLevel >= 1;

        MetalChickenState metal = null;
        bool metalActive = playerController != null
            && playerController.TryGetComponent(out metal)
            && metal.IsActive;

        // Un golpe por cuerpo y patada: el pollo tiene varios colliders (cuerpo, cabeza, su patada) y
        // cada uno disparaba el impulso otra vez, doblándolo según el ángulo.
        if(other.attachedRigidbody && other.attachedRigidbody.TryGetComponent(out IKickable kickable)
           && _damagedThisKick.Add(other.attachedRigidbody))
        {
            PlayerController victim = kickable as PlayerController;
            bool validVictim = victim != null && victim != playerController && victim.isOnGame;

            // Stuck in moco: another chicken’s kick does not move them.
            if (validVictim && victim.TryGetComponent(out MocoStuckState stuck) && stuck.IsActive)
            {
                // La patada de otro ya no lo suelta de golpe; cuenta como una pulsación más.
                stuck.OnStrugglePress(fromKick: true, Mathf.Sign(transform.lossyScale.x), fromOther: true);
                return;
            }

            bool victimMetal = validVictim && victim.TryGetComponent(out MetalChickenState vm) && vm.IsActive;

            // Ni la barra llena elimina al pollo metálico (diseño, dic 2026).
            if (superLevel >= 2 && validVictim && !victimMetal)
            {
                victim.OnDeath();
            }
            else
            {
                Vector2 impulseDirection = forceDirection;
                impulseDirection.x *= transform.lossyScale.x;

                // Media barra empuja como una patada normal; solo la barra llena empuja más.
                if (superLevel >= 2 && !victimMetal)
                    impulseDirection *= superKick.ImpulseMultiplier;

                // Metálico contra metálico = patada de pollos normales (se anulan el
                // refuerzo del que patea y la reducción del pateado).
                if (metalActive)
                    impulseDirection *= victimMetal ? 1f / PlayerController.MetalKickTaken : metal.KickMultiplier;
                // Desde media barra, la súper patada empuja al metálico como una patada normal a un pollo normal.
                else if (victimMetal && superActive)
                    impulseDirection *= 1f / PlayerController.MetalKickTaken;

                // La llanta sale según desde dónde la pateas (desde arriba a la izquierda →
                // abajo a la derecha; desde abajo a la izquierda → arriba a la derecha). Siempre hacia el
                // lado al que mira el pateador; misma rapidez horizontal que antes.
                if (other.attachedRigidbody.TryGetComponent(out Tire _)
                    && playerController != null && playerController.TryGetComponent(out Rigidbody2D kickerBody))
                {
                    // El pivote de la llanta está en su esquina inferior: se mide desde el centro del círculo.
                    Vector2 tireCentre = other.attachedRigidbody.TryGetComponent(out CircleCollider2D circle)
                        ? (Vector2)circle.bounds.center : other.attachedRigidbody.worldCenterOfMass;
                    Vector2 offset = tireCentre - kickerBody.position;
                    offset.x = Mathf.Sign(transform.lossyScale.x) * Mathf.Max(Mathf.Abs(offset.x), 0.3f);
                    impulseDirection = offset.normalized * Mathf.Abs(impulseDirection.x);
                }

                // Media barra noquea como el POW (mismo tiempo y tinte). Antes del empujón:
                // el aturdimiento frena en seco al pollo y, puesto después, borraba la patada.
                // Al pollo metálico no lo aturde.
                if (superLevel == 1 && validVictim && !victimMetal)
                {
                    if (!victim.TryGetComponent(out StunState stun)) stun = victim.gameObject.AddComponent<StunState>();
                    stun.Activate(SuperKickState.HalfStunSeconds, SuperKickState.HalfStunTint);
                }

                kickable.ReceiveKick(impulseDirection);

                // La papa caliente se pasa pateando, no por contacto de colliders
                // (diseño, sep 2026). Se resuelve aquí y no dentro de ReceiveKick
                // porque el pollo metálico ignora el empuje pero sí debe recibirla.
                if (validVictim
                    && playerController != null
                    && playerController.TryGetComponent(out HotPotatoState potato))
                {
                    potato.TryTransferByKick(victim);
                }

                // Prototipo (pollo gordo): se mueve apenas y el que sale volando es quien lo pateó.
                // No rebotan otro gordo ni la súper patada cargada, que es la respuesta contra él.
                if (victimMetal)
                {
                    victim.Skin?.JiggleBelly();
                    if (!metalActive && !superActive)
                    {
                        Vector2 back = new(-forceDirection.x * Mathf.Sign(transform.lossyScale.x), forceDirection.y);
                        playerController.ReceiveKick(back * BellyBounce);
                        gameObject.SetActive(false); // el golpe corta la patada a medias y su evento de cierre no llega
                        return;
                    }
                }
            }
        }
        if(other.TryGetComponent(out IDamageable damageable))
        {
            Object target = damageable is BlockDamageable block && block.Piece != null
                ? block.Piece
                : damageable as Object;
            if (target != null && !_damagedThisKick.Add(target)) return;

            // La patada del pollo metálico quita 2 vidas (la pieza, de 3, cae en 2 patadas).
            damageable.TakeDamage(superActive ? SuperKickState.BlockDamage : metalActive ? 2 : 1, playerController);
        }
    }
}
