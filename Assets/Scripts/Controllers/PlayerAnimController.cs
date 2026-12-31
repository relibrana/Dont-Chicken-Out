using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Owns all Animator interaction for the player.
/// Receives state updates from PlayerMovement and action calls from PlayerController.
/// Animation events (e.g. KickCollider on/off) are dispatched via animationEvents list,
/// keeping hitbox sync tied to specific animation frames.
/// </summary>
[RequireComponent(typeof(Animator))]
public sealed class PlayerAnimController : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────────

    [Tooltip("Indexed animation events fired from Animation clips via playAnimEvent(int id).")]
    [SerializeField] private List<UnityEvent> animationEvents = new();

    // ── Animator parameter hashes ─────────────────────────────────────────────

    private static readonly int HashOnGround    = Animator.StringToHash("OnGround");
    private static readonly int HashSpeed       = Animator.StringToHash("Speed");
    private static readonly int HashVelocityY   = Animator.StringToHash("velocityY");
    private static readonly int HashIsGliding   = Animator.StringToHash("IsGliding");
    private static readonly int HashIsTouching  = Animator.StringToHash("IsTouchingBlock");

    // ── Animator states ───────────────────────────────────────────────────────
    // The new rig (Con_Player, nov 2026) names its states "Anim_X"; the old one
    // used "X". Each state resolves to whichever the controller has.

    private int _stateKick, _statePunch, _statePlace, _stateHitBack, _stateHitFront, _stateIdle, _stateStun;

    // ── Private refs ──────────────────────────────────────────────────────────

    private Animator _animator;

    // ── Unity lifecycle ───────────────────────────────────────────────────────

    private void Awake()
    {
        _animator = GetComponent<Animator>();

        _stateKick     = ResolveState("Kick");
        _statePunch    = ResolveState("Punch");
        _statePlace    = ResolveState("Place");
        _stateHitBack  = ResolveState("HitBack");
        _stateHitFront = ResolveState("HitFront");
        _stateIdle     = ResolveState("Idle");
        _stateStun     = ResolveState("Stun");
    }

    private int ResolveState(string baseName)
    {
        int newHash = Animator.StringToHash("Anim_" + baseName);
        int oldHash = Animator.StringToHash(baseName);

        if (_animator == null || _animator.runtimeAnimatorController == null) return newHash;
        if (_animator.HasState(0, newHash)) return newHash;
        if (_animator.HasState(0, oldHash)) return oldHash;
        return 0; // the controller has no such state: Play calls are skipped
    }

    private void PlayState(int hash)
    {
        if (hash != 0) _animator.Play(hash);
    }

    // ── Movement state setters (called by PlayerMovement) ─────────────────────

    /// <summary>Updates the OnGround animator bool.</summary>
    public void SetGrounded(bool isGrounded) =>
        _animator.SetBool(HashOnGround, isGrounded);

    /// <summary>Updates the horizontal Speed animator float.</summary>
    public void SetSpeed(float speed) =>
        _animator.SetFloat(HashSpeed, speed);

    /// <summary>Updates the vertical velocityY animator float.</summary>
    public void SetVelocityY(float velocityY) =>
        _animator.SetFloat(HashVelocityY, velocityY);

    /// <summary>Updates the IsGliding animator bool.</summary>
    public void SetGliding(bool isGliding) =>
        _animator.SetBool(HashIsGliding, isGliding);

    /// <summary>Updates the IsTouchingBlock animator bool (used for push animation).</summary>
    public void SetTouchingBlock(bool isTouching) =>
        _animator.SetBool(HashIsTouching, isTouching);

    // ── Action triggers (called by PlayerController) ──────────────────────────

    /// <summary>Plays the Kick animation state directly.</summary>
    public void PlayKick() => PlayState(_stateKick);

    // Prototipo (puñete de la súper patada): PLACEHOLDER hecho con IA, no es de Arte. Lo que se propone es
    // la anticipación (el brazo se echa atrás y el puño vibra cada vez más); la animación final la hace Arte.
    // Mismos tiempos de golpe que Anim_Kick, así que la mecánica no cambia.

    /// <summary>Plays the Punch state: how the super kick is thrown. Without it in the controller, the kick.</summary>
    public void PlayPunch() => PlayState(_statePunch != 0 ? _statePunch : _stateKick);

    private const string ArmPath = "Huesos/Torso/Neck/Wing_R";
    private Transform _arm, _forearm;

    private bool FindArm()
    {
        if (_arm == null) _arm = transform.Find(ArmPath);
        if (_arm != null && _forearm == null) _forearm = _arm.Find("WingLower_R");
        return _forearm != null;
    }

    /// <summary>Where the fist is. Null if this rig has no arm.</summary>
    public Vector3? FistPosition => FindArm() ? _forearm.TransformPoint(0.28f, 0.07f, 0f) : null; // centro de la mano: el dibujo del ala no va centrado en su hueso

    /// <summary>
    /// Fits something drawn apart (a glove pointing right) over the fist: it turns, flips and grows with it.
    /// Not a child of the bone, because the chicken is drawn as one whole and the fire has to fit between them.
    /// </summary>
    public void FitToFist(Transform glove, float size)
    {
        if (!FindArm()) return;
        Vector3 along = _forearm.TransformVector(Quaternion.Euler(0f, 0f, 15f) * Vector3.right), up = _forearm.TransformVector(Vector3.up);
        float grown = size * _forearm.localScale.x;
        glove.SetPositionAndRotation(FistPosition.Value, Quaternion.Euler(0f, 0f, Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg));
        glove.localScale = new Vector3(grown, along.x * up.y - along.y * up.x < 0f ? -grown : grown, 1f); // mirando a la izquierda, volteado
    }

    /// <summary>Makes the fist bigger on top of whatever the pose says. Same rule as WindUp: every LateUpdate while it lasts.</summary>
    public void EnlargeFist(float times)
    {
        if (_forearm != null) _forearm.localScale *= times;
    }

    /// <summary>
    /// Holds the arm cocked back over whatever the chicken is doing (it keeps running and jumping): charge and how far up the arm is, 0 to 1.
    /// Call every LateUpdate while charging: the Animator writes these bones again each frame, so letting go needs no cleanup.
    /// </summary>
    public void WindUp(float charge, float raise)
    {
        if (!FindArm()) return;

        // Perillas: cuánto retrocede (grados), cuánto vibra y cuánto crece el puño con la barra llena.
        float shake = charge * charge;
        float a     = Mathf.Sin(Time.time * 2f * Mathf.PI * 19f) * shake;
        float b     = Mathf.Sin(Time.time * 2f * Mathf.PI * 23f) * shake;

        _arm.localRotation     = Quaternion.Slerp(_arm.localRotation,     Quaternion.Euler(0f, 0f, Mathf.Lerp(95f, 75f, charge) + 6f * a),  raise);
        _forearm.localRotation = Quaternion.Slerp(_forearm.localRotation, Quaternion.Euler(0f, 0f, Mathf.Lerp(120f, 90f, charge) + 10f * b), raise);
        _arm.localPosition    += new Vector3(b, a, 0f) * 0.05f;
        _forearm.localScale    = Vector3.one * Mathf.Lerp(1f, 1.25f, charge);
    }

    /// <summary>Plays the Block placement animation state directly.</summary>
    public void PlayPlace() => PlayState(_statePlace);

    /// <summary>Plays the HitBack animation state (kicked from behind). The clip shows the Hurt face.</summary>
    public void PlayHitBack() => PlayState(_stateHitBack);

    /// <summary>Plays the HitFront animation state (kicked from the front). The clip shows the Hurt face.</summary>
    public void PlayHitFront() => PlayState(_stateHitFront);

    /// <summary>
    /// Keeps the Stun loop on (stars over the head, dizzy face). Stun has no
    /// exit transition, so StunState calls this every frame and ends it with
    /// <see cref="EndStun"/>. A hit while stunned plays out first.
    /// </summary>
    public void KeepStunned()
    {
        if (_stateStun == 0 || _animator.IsInTransition(0)) return;

        int current = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (current == _stateStun || current == _stateHitBack || current == _stateHitFront) return;

        PlayState(_stateStun);
    }

    /// <summary>Leaves the Stun loop back to Idle; movement takes it from there.</summary>
    public void EndStun()
    {
        if (_stateStun == 0) return;
        bool inStun = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash == _stateStun
                   || (_animator.IsInTransition(0) && _animator.GetNextAnimatorStateInfo(0).shortNameHash == _stateStun);
        if (inStun) PlayState(_stateIdle);
    }

    /// <summary>
    /// Back to Idle from whatever the chicken was doing (stun, die, a kick
    /// mid-air): bones, face and parameters return to their defaults. Called
    /// when the round resets and the chickens are placed again.
    /// </summary>
    public void ResetToIdle()
    {
        if (_animator == null || _animator.runtimeAnimatorController == null) return;

        // Not Rebind(): it would take the current pose (stun stars included)
        // as the new defaults. Forcing Idle lets write-defaults restore the rest.
        _animator.SetFloat(HashSpeed, 0f);
        _animator.SetFloat(HashVelocityY, 0f);
        _animator.SetBool(HashOnGround, true);
        _animator.SetBool(HashIsGliding, false);
        _animator.SetBool(HashIsTouching, false);
        if (_stateIdle != 0) _animator.Play(_stateIdle, 0, 0f);
        _animator.Update(0f);
    }

    // ── Animation event receivers (called by Animation clips) ─────────────────

    private bool _muted;

    /// <summary>
    /// From now on the clips' events do nothing here. For the copy left behind
    /// when a chicken dies: its events still point at the real player, and a
    /// component removed with Destroy keeps receiving them until the frame ends.
    /// </summary>
    public void MuteEvents() => _muted = true;

    /// <summary>
    /// Called by Animation clips via an Animation Event.
    /// Routes to the corresponding UnityEvent in the animationEvents list.
    /// Used to toggle KickCollider on/off in sync with specific frames.
    /// </summary>
    public void PlayAnimEvent(int id)
    {
        if (_muted) return;

        if (id < 0 || id >= animationEvents.Count)
        {
            Debug.LogWarning($"[PlayerAnimController] Animation event id {id} is out of range.");
            return;
        }

        animationEvents[id].Invoke();
    }

    /// <summary>
    /// Called by Animation clips via an Animation Event to play a sound by id.
    /// </summary>
    public void PlaySFX(string sfxName)
    {
        if (!_muted) AudioManager.Instance.PlaySound(sfxName);
    }

    public void PlayBGM(string bgmName)
    {
        if (!_muted) AudioManager.Instance.PlayMusic(bgmName);
    }
}