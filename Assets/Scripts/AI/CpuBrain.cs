using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A CPU player (dic 2026). Three layers:
///   · Senses  — what a human would see: own height on screen, rivals' height,
///               the terrain (<see cref="CpuTerrain"/>, shared by every CPU).
///   · Intents — utility AI: each intent adds what it could do now, scored in
///               one currency, and the best runs (<see cref="CpuIntent"/>).
///   · Motor   — turns the chosen plan into button presses on
///               <see cref="PlayerInputHandler"/>: the exact path a human's
///               pad takes, so movement, placing and kicks behave the same and
///               the netcode can carry it as plain input.
///
/// Climbing (rehecho tras la prueba del 18 dic): every decision weighs all its
/// ways up with one score — height gained against the seconds it costs:
///   · Hop   — jump to a ledge it can see. Each jump is simulated first with
///             the chicken's real movement values (run-up, arc, walls it slides
///             along, ceilings it bumps), so it only tries jumps that land.
///   · Build — place its own piece and climb it. Where the piece will fall and
///             what step it leaves are predicted before placing; pieces come
///             back in a moment, so building is its main way up, as a human's.
/// When none of those works from here it never just stands there (rehecho tras
/// la prueba del 21 dic); it changes the situation instead:
///   · Dump  — place the piece anyway where it does the least harm: a piece it
///             cannot climb is worth less than the next one.
///   · Kick / Bump — break its way out: kicks for the pieces beside it (and
///             chickens in the way), headbutts for the ones above.
///   · Hop down, Walk — go somewhere with more room, away from the others.
/// Fighting, eggs and dangers are in CpuBrain.Fight.cs; the chase to hand the
/// hot potato over, in CpuBrain.Hunt.cs; its own item, in CpuBrain.Items.cs.
/// Ledges another CPU is heading for, or a chicken stands on, score lower:
/// they spread out instead of piling on the same step.
///
/// The level (<see cref="CpuLevelSettings"/>) sets how fast it reacts, how
/// often it rethinks, how sloppy it is and how early it smells danger.
/// F3 (DebugOverlay) shows over each CPU what it is doing.
///
/// Built by PlayersManager for seats the lobby marked as CPU, in every build
/// (MatchSetup.CpuAllowed).
/// </summary>
[DisallowMultipleComponent]
public sealed partial class CpuBrain : MonoBehaviour
{
    // ── Tuning that is not per level ─────────────────────────────────────────

    private const float ScanRange      = 7f;     // how far sideways it looks for ledges
    private const float MinStep        = 0.6f;   // lower than this is "the same floor"
    private const float RiseMargin     = 0.3f;   // keep clear of the jump's very peak
    private const float LandSlack      = 0.55f;  // landing this close to the target counts
    private const float BoxWidth       = 0.7f;   // the chicken, a little slimmer (corner correction)
    private const float SimStep        = 0.04f;  // jump simulation resolution: 2 ticks
    private const float SimMaxSeconds  = 1.6f;
    private const int   MaxSimsPerTick = 24;     // shared by every CPU: a decision never spikes a frame
    private const int   MaxLedgesTried = 6;
    private const float CoyoteGrace    = 0.2f;   // movement allows 0.25 s; stay inside it
    private const float JumpLock       = 0.52f;  // PlayerMovement locks ground jumps 0.5 s
    private const float RivalEvenBand  = 2f;     // ± units of height that count as "even"
    private const float TurnTapSeconds = 0.06f;  // 3 ticks of stick to turn round
    private const float TurnSlide      = 0.25f;  // what a tap to turn round moves it: enough to walk off a ledge
    private const float AvoidSeconds   = 3f;
    private const float BuildBonus     = 0.4f;   // pieces come back in a moment: using one is almost free
    private const float StepWhileWaiting = 2f;   // how far it wanders in the meantime
    private const float NextPieceWait  = 0.6f;   // placement cooldown + the new piece appearing
    private const float StretchReach   = 0.11f;  // feet this far under an edge still grab it (the foot rays touch its corner)
    private const float TireCost       = 1.5f;   // a tire on the way: only with nothing better (23 dic: ruling those jumps out left it with no options)
    private const float StretchCost    = 0.4f;   // the extra jump on the edge: slower, easier to miss
    private const float StuckSeconds   = 2.5f;   // this long without gaining height: consider breaking out
    private const float KickReachMin   = 0.5f;   // the kick's hitbox, from the chicken's centre (PlayerPrefab)
    private const float KickReachMax   = 1.75f;
    private const float BumpHeadroom   = 2.4f;   // lower ceilings already touch the head: a jump does not hit them
    private const int   KicksPerPlan   = 3;      // a piece's life (GDD)
    private const float SwitchMargin   = 0.5f;   // a new plan must beat the running one by this much

    /// <summary>Where to take off, as distance back from the target: most likely first.</summary>
    private static readonly float[] TakeoffDistances = { 1.2f, 1.8f, 0.6f, 2.5f, 3.2f };

    /// <summary>Every CPU in play: they read each other's targets to spread out.</summary>
    public static readonly List<CpuBrain> All = new();

    private static float _simTick = -1f;
    private static int   _simsThisTick;

    // ── State ────────────────────────────────────────────────────────────────

    public int              Level    { get; private set; } = CpuLevels.Default;
    public CpuLevelSettings Settings { get; private set; } = CpuLevels.Get(CpuLevels.Default);

    /// <summary>For debugging: the running intent and what it is doing.</summary>
    public string DebugState => $"{IntentName}: {_motorNote}";
    private string IntentName
    {
        get
        {
            CpuIntent intent = _active.Valid ? _active.Intent : _pending.Intent;
            return Hunting ? "Pasar la papa" : intent == null ? "-" : intent is CpuClimbIntent && _urgent ? "Escapar" : intent.Name;
        }
    }

    private PlayerController   _controller;
    private PlayerMovement     _movement;
    private PlayerBlockHandler _blocks;
    private PlayerInputHandler _input;
    private Rigidbody2D        _rb;
    private CapsuleCollider2D  _capsule;

    // Climbing last: it is the one that looks for a way out when there is nothing else.
    private readonly List<CpuIntent> _intents = new() { new CpuDodgeIntent(), new CpuAttackIntent(), new CpuEggIntent(), new CpuClimbIntent() };
    private bool      _urgent;

    private ContactFilter2D _crowdFilter;   // chickens and items: a piece may not be placed into them
    private readonly Collider2D[]   _overlaps = new Collider2D[8];
    private readonly RaycastHit2D[] _hits     = new RaycastHit2D[8];

    private enum PlanKind { None, Hop, Walk, Build, Settle, Kick, Bump, Egg, Attack }

    private struct Plan
    {
        public PlanKind Kind;
        public CpuIntent Intent;        // what it is for
        public Object Quarry;           // Attack: the rival. Egg (and the hop toward one): the egg
        public float TakeoffX;          // Hop: where to jump from. Build: where to stand to place
        public float TargetX, TargetY;  // Hop/Walk: feet on arrival. Build: the step the piece leaves
        public float Facing;            // Build/Kick/Egg/Attack: side to face
        public float FloorY;            // the floor it was planned from: knocked off it, the plan is void
        public bool  Stretch;           // Hop: edge out of reach by a hair, needs the second jump on it
        public bool  Drop;              // Hop: down off the edge, without jumping
        public bool  Route;             // Hop: on the way to the one who has to take the potato
        public bool  Dump;              // Build: not a step, just getting rid of the piece
        public float Expected;          // seconds it should take
        public float Score;
        public float ActiveAt;          // reaction: the plan only drives the motor from here
        public float Started;
        public bool  Valid => Kind != PlanKind.None;
    }

    private Plan  _active, _pending;
    private float _nextDecision;
    private bool  _followThrough;       // next plan follows its own action: shorter reaction
    private bool  _wasInPlay;
    private readonly List<Plan>    _options = new();
    private readonly List<Vector3> _avoid   = new();   // x, y, until

    // Motor output for this tick
    private float _move;
    private bool  _jumpHeld, _pressJump, _pressPlace, _pressKick;
    private string _motorNote = "";

    // Motor memory
    private float _lastGrounded  = float.NegativeInfinity;
    private float _lastJumpPress = float.NegativeInfinity;
    private float _jumpAt = -1f;
    private bool  _fullJump = true;
    private bool  _hopAirborne;
    private float _placeAt = -1f, _blockedSince = -1f, _unavailableSince = -1f;
    private float _turnDir, _turnHoldUntil;
    private int   _turnTries;
    private BlockScript _placedPiece;
    private Rigidbody2D _placedBody;
    private float _noBuildLeftUntil, _noBuildRightUntil;

    // Not getting anywhere: how high it has got, and since when it gains nothing.
    private float _bestFeetY, _progressAt;
    private float StuckFor => Now - _progressAt;

    // Breaking out
    private int   _strikes;             // kicks or headbutts given in this plan
    private float _nextStrike;
    private float _knockedSince = -1f;
    private float _recoverX, _recoverUntil, _blockedAtX;
    private bool  _onStand;             // reached the spot to build from
    private int   _misjudged;           // builds dropped because the spot was not good after all
    private bool  _starved;             // the shared simulation budget ran out while planning
    private bool  _buildFirst;

    private float Now => Time.fixedTime;

    // ── Setup ────────────────────────────────────────────────────────────────

    public void Configure(int level, CpuLevelSettings settings)
    {
        Level    = CpuLevels.Clamp(level);
        Settings = settings;
    }

    private void Awake()
    {
        _controller = GetComponent<PlayerController>();
        _movement   = GetComponent<PlayerMovement>();
        _blocks     = GetComponent<PlayerBlockHandler>();
        _input      = GetComponent<PlayerInputHandler>();
        _rb         = GetComponent<Rigidbody2D>();
        _capsule    = GetComponent<CapsuleCollider2D>();

        _input.DriveByCpu();

        _crowdFilter = new ContactFilter2D { useTriggers = false };
        _crowdFilter.SetLayerMask(LayerMask.GetMask("Player", "Item"));
    }

    private void OnEnable()  => All.Add(this);
    private void OnDisable() => All.Remove(this);

    // ── Tick ─────────────────────────────────────────────────────────────────

    private void FixedUpdate()
    {
        bool inPlay = _controller.isOnGame && _controller.IsAlive;
        if (!inPlay)
        {
            if (_wasInPlay) ResetMind();
            _wasInPlay = false;
            _input.CpuSetHeld(0f, false);
            return;
        }

        Sense(out CpuSenses senses);
        _urgent = senses.Urgent;
        if (!_wasInPlay) { _bestFeetY = senses.FeetY; _progressAt = Now; }
        _wasInPlay = true;

        if (senses.Grounded) _lastGrounded = Now;
        TrackProgress(senses);

        // Stuck in moco (or stunned): any kick or jump press struggles free.
        if (_controller.IsMovementLocked)
        {
            _input.CpuSetHeld(0f, false);
            _motorNote = "se sacude";
            if (Now >= _nextStrike)
            {
                _nextStrike = Now + 0.12f + Settings.reactionTime * 0.5f;
                _input.CpuPressKick();
            }
            _active = _pending = default;
            return;
        }
        NoticeKnock(senses);
        NoticeDangers(senses);

        if (Now >= _nextDecision)
            Decide(senses);

        if (_pending.Valid && Now >= _pending.ActiveAt)
        {
            _active = _pending;
            _active.Started = Now;
            _pending = default;
            if (_active.Kind is PlanKind.Kick or PlanKind.Build) LeaveAlone(_active);   // pieces against rivals: one, and back to climbing
            ResetMotor();
        }

        _move = 0f; _jumpHeld = false; _pressJump = false; _pressPlace = false; _pressKick = false;
        RunPlan(senses, senses.Urgent);
        KickInPassing(senses);
        DodgeInAir(senses);
        DodgePow(senses);
        TickItem(senses);
        ChargeSuperKick(senses);
        Output();
    }

    private void ResetMind()
    {
        _active = _pending = default;
        _nextDecision = 0f;
        _avoid.Clear();
        ForgetFight();
        _placedPiece = null;
        ResetMotor();
    }

    private void ResetMotor()
    {
        _jumpAt = _placeAt = _blockedSince = _unavailableSince = -1f;
        _turnTries   = 0;
        _hopAirborne = false;
        _strikes     = 0;
        _onStand     = false;
    }

    /// <summary>Remembers the last time it stood higher than before. A big fall starts the count again.</summary>
    private void TrackProgress(in CpuSenses s)
    {
        // Fighting or after an egg it is not trying to climb: that is not being stuck.
        if (_active.Kind is PlanKind.Attack or PlanKind.Egg) _progressAt += Time.fixedDeltaTime;
        if (!s.Grounded) return;
        if (s.FeetY <= _bestFeetY + 0.5f && s.FeetY >= _bestFeetY - 2.5f) return;
        _bestFeetY  = s.FeetY;
        _progressAt = Now;
    }

    /// <summary>
    /// Kicked, shoved or its floor taken away: whatever it was doing no longer
    /// applies. Drop the plan and think again on landing (dic 2026: it kept the
    /// old plan and "did not know how to react" to a kick).
    /// </summary>
    private void NoticeKnock(in CpuSenses s)
    {
        bool ownJump = _hopAirborne || Now - _lastJumpPress < 1.2f;
        if (s.Grounded || ownJump)
        {
            _knockedSince = -1f;
            if (s.Grounded && _active.Valid && !_hopAirborne && _active.Kind != PlanKind.Settle
                && Mathf.Abs(s.FeetY - _active.FloorY) > 0.5f)
            {
                _active = default;
                Rethink(own: false);
            }
            return;
        }

        if (_knockedSince < 0f) { _knockedSince = Now; return; }
        if (Now - _knockedSince < 0.1f || !(_active.Valid || _pending.Valid)) return;
        if (_active.Kind == PlanKind.Settle) return;
        _active = _pending = default;
        Rethink(own: false);
    }

    private void Output()
    {
        _input.CpuSetHeld(_move, _jumpHeld);
        if (_pressJump)  _input.CpuPressJump();
        if (_pressPlace) _input.CpuPressPlaceBlock();
        // Charging a super kick, the button is already down: letting go is the kick.
        if (_pressKick) { if (_holdsKick) LetGo(); else _input.CpuPressKick(); }
    }

    // ── Senses ───────────────────────────────────────────────────────────────

    private float ChickenHeight => _capsule.size.y;
    private float FeetY => _rb.position.y + _capsule.offset.y - ChickenHeight * 0.5f;
    private float VelocityX => _controller.FacingSign * _movement.SpeedX;

    private void Sense(out CpuSenses s)
    {
        s = default;
        s.Position = _rb.position;
        s.FeetY    = FeetY;
        // Rising past an edge the foot rays brush it for a tick: that is not landing.
        s.Grounded = _movement.IsGrounded && !(Now - _lastJumpPress < 0.42f && _movement.VelocityY > 1.5f);

        Camera cam = GameplayCamera.Get();
        if (cam != null)
        {
            Vector3 min = cam.ViewportToWorldPoint(Vector3.zero);
            Vector3 max = cam.ViewportToWorldPoint(Vector3.one);
            s.ViewLeft = min.x; s.ViewRight = max.x; s.ViewBottom = min.y; s.ViewTop = max.y;
        }
        else
        {
            s.ViewLeft = s.Position.x - 10f; s.ViewRight = s.Position.x + 10f;
            s.ViewBottom = s.Position.y - 6f; s.ViewTop = s.Position.y + 6f;
        }
        s.HeightInView = s.ViewTop > s.ViewBottom ? Mathf.InverseLerp(s.ViewBottom, s.ViewTop, s.FeetY) : 0.5f;
        s.Urgent       = s.HeightInView < Settings.dangerHeight;

        float bestRival = float.NegativeInfinity;
        foreach (PlayerController other in PlayerController.Active)
        {
            if (other == _controller || !other.isOnGame || !other.IsAlive) continue;
            bestRival = Mathf.Max(bestRival, other.transform.position.y);
        }
        if (float.IsNegativeInfinity(bestRival))
        {
            s.Rank = CpuRank.Even;
        }
        else
        {
            s.Lead = _rb.position.y - bestRival;
            s.Rank = s.Lead > RivalEvenBand ? CpuRank.Ahead : s.Lead < -RivalEvenBand ? CpuRank.Behind : CpuRank.Even;
        }
    }

    // ── Decide ───────────────────────────────────────────────────────────────

    private void Decide(in CpuSenses s)
    {
        // In the air there is nothing to choose: keep the turn for the landing. Spending
        // it up there left it standing a whole interval after every kick (24 dic 2026).
        if (!s.Grounded) return;
        _nextDecision = Now + Settings.decisionInterval * Random.Range(0.85f, 1.15f);
        ChoosePlan(s);
        _followThrough = false;
    }

    /// <summary>
    /// Every intent adds what it could do from here and the best option wins.
    /// It runs once per decision, so a change of plan goes through the reaction
    /// delay once, not every tick.
    /// </summary>
    private void ChoosePlan(in CpuSenses s)
    {
        if (!s.Grounded) return; // decide where to go once on something

        // Finish what it started: placing and climbing its own piece, breaking out.
        if (_active.Kind is PlanKind.Build or PlanKind.Settle or PlanKind.Kick or PlanKind.Bump) return;
        if (_active.Kind == PlanKind.Hop && _hopAirborne) return;

        _model = ReadModel();
        CpuTerrain.Refresh(s.ViewLeft, s.ViewRight, s.ViewBottom, s.ViewTop);
        CpuItems.Refresh();
        _avoid.RemoveAll(a => a.z < Now);
        _starved = false;
        FindQuarry(s);

        _options.Clear();
        foreach (CpuIntent intent in _intents)
        {
            int first = _options.Count;
            intent.AddOptions(this, s);
            for (int i = first; i < _options.Count; i++)
            {
                Plan option = _options[i];
                option.Intent = intent;
                option.FloorY = s.FeetY;
                if (Hunting) option.Score = HuntScore(s, option);
                option.Score += Surroundings(s, option);
                _options[i] = option;
            }
        }
        if (_options.Count == 0) return;

        int pick = 0;
        for (int i = 1; i < _options.Count; i++)
            if (_options[i].Score > _options[pick].Score) pick = i;

        // Sloppiness: sometimes a worse option (never while fleeing).
        if (!s.Urgent && !_inDanger && _options.Count > 1 && Random.value < Settings.mistakeChance)
            pick = Random.Range(0, _options.Count);

        Plan plan = _options[pick];
        if (plan.Kind == PlanKind.Hop && Settings.aimError > 0f)
            plan.TakeoffX += Random.Range(-Settings.aimError, Settings.aimError) * 0.5f;
        Propose(plan);
    }

    /// <summary>
    /// Asks for a new decision on the next tick. <paramref name="own"/>: it
    /// follows something this CPU did itself (placed, landed), so the next plan
    /// needs only a fraction of the reaction time.
    /// </summary>
    private void Rethink(bool own)
    {
        _nextDecision  = Now;
        _followThrough = own;
    }

    private void Propose(Plan plan)
    {
        if (_active.Valid && SameTarget(_active, plan))
        {
            _pending = default;
            // What it is after moves: so does what it is worth.
            if (plan.Kind is PlanKind.Attack or PlanKind.Egg) _active.Score = plan.Score;
            return;
        }
        bool stale = Hunting && _active.Kind == PlanKind.Hop;   // where that one was, not where it is
        if (_active.Valid && !stale && plan.Score < _active.Score + SwitchMargin) return; // stay the course
        if (_pending.Valid && SameTarget(_pending, plan)) return;               // already reacting to it

        float reaction = Settings.reactionTime * (_followThrough ? Settings.reflexFactor : 1f);
        plan.ActiveAt = Now + reaction;
        _pending = plan;
    }

    private static bool SameTarget(in Plan a, in Plan b) =>
        a.Kind is PlanKind.Attack or PlanKind.Egg ? a.Kind == b.Kind && a.Quarry == b.Quarry :
        a.Kind == b.Kind && a.Dump == b.Dump && Mathf.Abs(a.TargetX - b.TargetX) < 0.6f && Mathf.Abs(a.TargetY - b.TargetY) < 0.4f
        && (a.Kind is not (PlanKind.Build or PlanKind.Kick) || a.Facing == b.Facing);

    /// <summary>Done with the running plan: think again straight away.</summary>
    private void Finish()
    {
        _active = default;
        Rethink(own: true);
    }

    /// <summary>The running plan did not work: leave that spot alone for a while.</summary>
    private void Fail(string why)
    {
        if (_active.Kind is PlanKind.Hop or PlanKind.Walk)
            _avoid.Add(new Vector3(_active.TargetX, _active.TargetY, Now + AvoidSeconds));
        else if (_active.Kind is PlanKind.Build or PlanKind.Settle)
            NoBuild(_active.Facing);
        LeaveAlone(_active);

        _motorNote = why;
        _active = default;
        Rethink(own: true);
    }

    private void NoBuild(float facing)
    {
        if (facing > 0f) _noBuildRightUntil = Now + 0.8f;
        else             _noBuildLeftUntil  = Now + 0.8f;
    }

    // ── Climb planner ────────────────────────────────────────────────────────

    private struct Model
    {
        public float JumpSpeed, Gravity, FallGravity;
        public float RunSpeed, AccelTime, AirAccelTime, DecelTime;
        public float MaxRise;
        public float EdgeHang;   // running off an edge it stays up this long
    }

    private Model _model;

    /// <summary>The chicken's movement as it is right now (progression and states change it).</summary>
    private Model ReadModel()
    {
        PlatformerValuesSO v = _controller.Values;
        float peak  = v != null ? v.peakHeight : 3f;
        float tPeak = v != null ? v.timeToPeak : 0.5f;
        float g     = 2f * peak / (tPeak * tPeak) * _movement.GravityMultiplier;

        return new Model
        {
            JumpSpeed      = 2f * peak / tPeak * _movement.JumpMultiplier,
            Gravity        = g,
            FallGravity    = g * _movement.FallGravityMultiplier * (v != null ? v.fallMultiplier : 2.5f),
            RunSpeed       = (v != null ? v.maxSpeed : 8.5f) * ProgressionManager.Get(ProgressionVar.LateralSpeed) * _movement.SpeedMultiplier * _movement.ChargeSpeedMultiplier,
            AccelTime      = v != null ? Mathf.Max(0.01f, v.accelerationTime) : 0.1f,
            AirAccelTime   = v != null ? Mathf.Max(0.01f, v.airAccelerationTime) : 0.1f,
            EdgeHang       = v != null ? Mathf.Min(v.coyoteTime, PlayerMovement.EdgeHang) : 0f,
            DecelTime      = v != null ? Mathf.Max(0.01f, v.decelerationTime) : 0.2f,
            MaxRise        = peak * _movement.JumpMultiplier * _movement.JumpMultiplier / Mathf.Max(0.1f, _movement.GravityMultiplier),
        };
    }

    /// <summary>What a second is worth, in units of height.</summary>
    private static float TimeCost(bool urgent) => urgent ? 1.4f : 0.8f;

    public void AddClimbOptions(in CpuSenses s, bool urgent)
    {
        float timeCost = TimeCost(urgent);
        int   others   = _options.Count;   // options from the other intents

        if (Hunting)
        {
            // The way to the rival is already there, or it is up and it takes a step to get to it.
            if (others > 0) return;
            AddBuildOptions(s, urgent: true, timeCost);
            if (_options.Count == 0) AddWayOutOptions(s, true, timeCost);
            if (_options.Count == 0) _nextDecision = Now + 0.1f;
            return;
        }

        // The simulation budget is shared: whoever ran out starts next time with
        // the half it did not reach.
        if (_buildFirst) { AddBuildOptions(s, urgent, timeCost); AddHopOptions(s, timeCost); }
        else             { AddHopOptions(s, timeCost); AddBuildOptions(s, urgent, timeCost); }
        _buildFirst = _starved && !_buildFirst;

        bool noWayUp = _options.Count == others;
        if (noWayUp && _starved)
        {
            if (others == 0) _nextDecision = Now;  // not "no way out", only "not finished looking"
            return;
        }

        if (noWayUp || StuckFor > StuckSeconds)
        {
            // Between pieces: a moment's patience, the next one may be all it needs.
            bool waiting = _blocks.CurrentBlock == null || !_blocks.IsAvailable;
            if (waiting && noWayUp && StuckFor < StuckSeconds)
            {
                if (others > 0) return;
                _motorNote = "espera pieza";
                _nextDecision = Mathf.Min(_nextDecision, Now + 0.1f);
                // Not standing there: to where the next one will have more room.
                if (!_active.Valid) AddWalkOption(s, Room(s, -1f, ChickenHeight + 0.05f), Room(s, 1f, ChickenHeight + 0.05f), StepWhileWaiting);
                return;
            }
            AddWayOutOptions(s, urgent, timeCost);
        }

        if (_options.Count == 0)
        {
            // Not one idea left: thrash about. Better than standing still, and it often shakes something loose.
            _motorNote = "a la desesperada";
            _nextDecision = Mathf.Min(_nextDecision, Now + 0.15f);
            // Toward the middle: against a wall, out is the only way that can be open.
            float away = s.Position.x > s.ViewCentreX ? -1.5f : 1.5f;
            if (!_active.Valid)
                _options.Add(new Plan { Kind = PlanKind.Bump, TargetX = s.Position.x + (StuckFor > StuckSeconds ? away : 0f), TargetY = s.FeetY, Expected = 1f, Score = -5f });
        }
    }

    // ── Planner: hops onto ledges ────────────────────────────────────────────

    private struct Ledge { public float MinX, MaxX, Y, Heuristic, TargetX; }
    private readonly List<Vector2> _spots  = new();
    private readonly List<Ledge>   _ledges = new();

    /// <param name="relocate">Not up but away: ledges at its height or lower, when there is no way up from here.</param>
    private void AddHopOptions(in CpuSenses s, float timeCost, bool relocate = false)
    {
        float headroom = ChickenHeight + 0.05f;
        // Relocating, never down into the danger strip.
        CollectLedges(s, relocate ? -5f : MinStep, relocate ? MinStep : StretchRise, relocate ? s.ViewBottom + 1.2f : float.NegativeInfinity, headroom);

        // 3. Aim a little inside the end nearest to it; rank by a quick guess.
        for (int i = 0; i < _ledges.Count; i++)
        {
            Ledge l = _ledges[i];
            float inset = Mathf.Min(0.4f, (l.MaxX - l.MinX) * 0.5f);
            float near  = s.Position.x < l.MinX ? l.MinX + inset
                        : s.Position.x > l.MaxX ? l.MaxX - inset
                        : (s.Position.x - l.MinX < l.MaxX - s.Position.x ? l.MinX + inset : l.MaxX - inset);
            l.TargetX   = near;
            float rise  = l.Y - s.FeetY;
            l.Heuristic = rise - timeCost * (Mathf.Abs(near - s.Position.x) / Mathf.Max(1f, _model.RunSpeed) + 0.5f)
                        - Crowding(near, l.Y);
            // Going away: the more floor there the better, and not the floor it is on.
            if (relocate)
            {
                bool same = Mathf.Abs(rise) < 0.3f && l.MinX - 0.6f < s.Position.x && l.MaxX + 0.6f > s.Position.x;
                l.Heuristic = same ? float.NegativeInfinity
                            : l.Heuristic - rise * 0.75f + Mathf.Min(4f, l.MaxX - l.MinX) * 0.25f;
            }
            _ledges[i] = l;
        }
        _ledges.Sort((a, b) => b.Heuristic.CompareTo(a.Heuristic));

        // 4. Simulate the best few: only jumps that really land become options.
        int tried = 0;
        foreach (Ledge l in _ledges)
        {
            if (tried >= MaxLedgesTried || float.IsNegativeInfinity(l.Heuristic) || !SimBudgetLeft()) break;
            tried++;

            bool stretch = l.Y - s.FeetY > _model.MaxRise - RiseMargin;
            if (!FindTakeoff(s, l.TargetX, l.Y, headroom, stretch, out float takeoff, out float flight)) continue;

            float run  = Mathf.Abs(takeoff - s.Position.x);
            float time = run / Mathf.Max(1f, _model.RunSpeed) + flight;
            _options.Add(new Plan
            {
                Kind = PlanKind.Hop, TakeoffX = takeoff, TargetX = l.TargetX, TargetY = l.Y,
                Expected = time, Stretch = stretch,
                Score = (relocate ? -1.6f + l.Heuristic * 0.4f
                      : (l.Y - s.FeetY) - timeCost * time - Crowding(l.TargetX, l.Y) - (stretch ? StretchCost : 0f)) - TireRisk,
            });
            if (relocate) break; // the best one that works is enough
        }
    }

    /// <summary>The floors in view whose height over its own is between those two, as ledges.</summary>
    private void CollectLedges(in CpuSenses s, float minRise, float maxRise, float lowest, float headroom, float range = ScanRange)
    {
        // 1. Every spot a chicken could stand on between those heights.
        _spots.Clear();
        int c0 = Mathf.Max(1, CpuTerrain.ColumnOf(s.Position.x - range));
        int c1 = Mathf.Min(CpuTerrain.Columns - 2, CpuTerrain.ColumnOf(s.Position.x + range));
        for (int c = c0; c <= c1; c++)
        {
            float x = CpuTerrain.ColumnX(c);
            if (x < s.ViewLeft + 0.4f || x > s.ViewRight - 0.4f) continue;

            int n = CpuTerrain.SurfaceCount(c);
            for (int i = 0; i < n; i++)
            {
                CpuTerrain.Surface surface = CpuTerrain.GetSurface(c, i);
                float rise = surface.Y - s.FeetY;
                if (rise < minRise || rise > maxRise || surface.Headroom < headroom) continue;
                if (surface.Y < lowest) continue;
                if (surface.Y + ChickenHeight > s.ViewTop + 1f) continue;
                if (!CpuTerrain.Standable(x, surface.Y, headroom)) continue;
                _spots.Add(new Vector2(x, surface.Y));
            }
        }

        // 2. Spots next to each other at one height make a ledge: one target each.
        _spots.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
        _ledges.Clear();
        for (int i = 0; i < _spots.Count; i++)
        {
            Vector2 p = _spots[i];
            if (_ledges.Count > 0)
            {
                Ledge last = _ledges[^1];
                if (Mathf.Abs(last.Y - p.y) < 0.1f && p.x - last.MaxX <= CpuTerrain.ColumnWidth * 1.5f)
                {
                    last.MaxX = p.x;
                    _ledges[^1] = last;
                    continue;
                }
            }
            _ledges.Add(new Ledge { MinX = p.x, MaxX = p.x, Y = p.y });
        }
    }

    /// <summary>The highest edge it can get onto: a normal jump, or brushing the edge and jumping again off it.</summary>
    private float StretchRise => _model.MaxRise - 0.02f;

    /// <summary>A spot on its own floor to jump from that lands on the target.</summary>
    private bool FindTakeoff(in CpuSenses s, float tx, float ty, float headroom, bool stretch, out float takeoff, out float flight)
    {
        float x   = s.Position.x;
        float dir = Mathf.Abs(tx - x) > 0.05f ? Mathf.Sign(tx - x) : _controller.FacingSign;
        float lastTried = float.NaN;

        // Last resort: the far end of its own floor, for wide gaps.
        float edge = x + dir * Mathf.Min(Mathf.Max(0f, Room(s, dir, headroom) - 0.1f), Mathf.Abs(tx - x));

        for (int i = 0; i <= TakeoffDistances.Length; i++)
        {
            takeoff = i < TakeoffDistances.Length ? tx - dir * TakeoffDistances[i] : edge;
            if ((takeoff - x) * dir < 0f) takeoff = x;   // already that close: jump from here
            if (!float.IsNaN(lastTried) && Mathf.Abs(takeoff - lastTried) < 0.15f) continue;
            lastTried = takeoff;

            if (Mathf.Abs(takeoff - x) > 0.05f && !CpuTerrain.Walkable(x, takeoff, s.FeetY, headroom)) continue;
            if (!SimBudgetLeft()) break;

            float vx = SpeedAfter(Mathf.Abs(takeoff - x), Mathf.Sign(takeoff - x));
            if (SimulateJump(new Vector2(takeoff, s.FeetY), vx, tx, ty, null, stretch, out flight))
                return true;
        }
        takeoff = flight = 0f;
        return false;
    }

    // ── Planner: building its own step ───────────────────────────────────────

    private readonly List<Rect> _piece  = new();
    private readonly List<Rect> _held   = new();   // the preview as held now, before any move
    private static readonly float[] StandOffsets = { 0f, -0.5f, 0.5f, -1f, 1f, -1.5f, 1.5f, -2.5f, 2.5f };

    /// <summary>
    /// Where could it place its piece to make a step it can climb? Tried
    /// standing here and at a few spots along its floor, facing each way: on
    /// a narrow tower only standing at the right edge makes the piece land on
    /// top instead of falling beside it.
    /// </summary>
    private void AddBuildOptions(in CpuSenses s, bool urgent, float timeCost)
    {
        if (_blocks.CurrentBlock is not BlockScript piece) return;
        if (!ReadHeldPiece(piece)) return;

        float headroom = ChickenHeight + 0.05f;
        float wait     = (_blocks.CanPlaceBlock && _blocks.IsAvailable ? 0f : 0.3f)
                       + Settings.placeHesitation * (urgent ? 0.4f : 1f)
                       + 0.3f; // the piece falling into place

        Plan best = default;
        best.Score = float.NegativeInfinity;

        foreach (float offset in StandOffsets)
        {
            float spotX = s.Position.x + offset;
            if (offset != 0f && (!CpuTerrain.Standable(spotX, s.FeetY, headroom) || !CpuTerrain.Walkable(s.Position.x, spotX, s.FeetY, headroom)))
                continue;
            float walk = Mathf.Abs(offset) / Mathf.Max(1f, _model.RunSpeed);

            for (int side = 0; side < 2; side++)
            {
                float facing = side == 0 ? _controller.FacingSign : -_controller.FacingSign;
                if (Now < (facing > 0f ? _noBuildRightUntil : _noBuildLeftUntil)) continue;
                float standX = StandFor(s, spotX, offset, facing, headroom);
                if (!PredictLanding(standX, facing, out bool falls) || falls) continue;

                // Facing away from where it walks costs a turn at the end.
                bool turns = offset != 0f ? facing != Mathf.Sign(offset) : facing != _controller.FacingSign;
                float setup = walk + (turns ? 0.15f : 0f) + wait;

                foreach (Rect r in _piece)
                {
                    float x = r.center.x, y = r.yMax;
                    if (Covered(r)) continue;
                    float rise = y - s.FeetY;
                    if (rise < MinStep || rise > StretchRise) continue;

                    // Cheap guess first: no point simulating what cannot win.
                    bool  stretch = rise > _model.MaxRise - RiseMargin;
                    float worth   = rise + BuildBonus - Crowding(x, y) - (stretch ? StretchCost : 0f);
                    if (worth - timeCost * (setup + 0.5f) <= best.Score) continue;

                    if (!BoxFree(StandingCentre(x, y), _piece)) continue;
                    if (!SimBudgetLeft()) break;
                    if (!SimulateJump(new Vector2(standX, s.FeetY), 0f, x, y, _piece, stretch, out float flight)) continue;

                    float score = worth - timeCost * (setup + flight) - TireRisk;
                    if (score <= best.Score) continue;
                    best = new Plan
                    {
                        Kind = PlanKind.Build, TakeoffX = standX, Facing = facing, TargetX = x, TargetY = y,
                        Expected = setup + flight, Score = score,
                    };
                }
            }
        }

        if (best.Valid) _options.Add(best);
    }

    /// <summary>
    /// Where it ends up standing: turning round without going anywhere still
    /// moves it a little to that side, unless the floor ends there.
    /// </summary>
    private float StandFor(in CpuSenses s, float spotX, float offset, float facing, float headroom)
    {
        if (offset != 0f || facing == _controller.FacingSign) return spotX;
        float slid = spotX + facing * TurnSlide;
        return CpuTerrain.FloorAt(slid, s.FeetY, 0.15f, headroom) ? slid : spotX;
    }

    /// <summary>Another block of the same piece right on top of this one.</summary>
    private bool Covered(Rect r)
    {
        foreach (Rect o in _piece)
            if (o != r && Mathf.Abs(o.center.x - r.center.x) < r.width * 0.5f && Mathf.Abs(o.yMin - r.yMax) < 0.1f)
                return true;
        return false;
    }

    /// <summary>
    /// The held piece's blocks, as offsets from the chicken (x) facing the way
    /// it faces now. From the Transforms: the preview's physics copy lags.
    /// </summary>
    private bool ReadHeldPiece(BlockScript piece)
    {
        _held.Clear();
        float originX = transform.position.x;
        foreach (Collider2D col in piece.GetColliders())
        {
            if (col is not BoxCollider2D box) continue;
            Transform t      = box.transform;
            Vector2   centre = t.TransformPoint(box.offset);
            Vector3   scale  = t.lossyScale;
            Vector2   size   = new Vector2(box.size.x * Mathf.Abs(scale.x), box.size.y * Mathf.Abs(scale.y));
            centre.x -= originX;
            _held.Add(new Rect(centre - size * 0.5f, size));
        }
        return _held.Count > 0;
    }

    /// <summary>
    /// Where the held piece ends up if placed standing at <paramref name="standX"/>
    /// facing that side: the preview moved (and mirrored) there, rejected like
    /// the real check would (deep into something, or into a chicken or an
    /// item), then dropped straight down until it rests (placed pieces only
    /// fall). Fills <see cref="_piece"/>. <paramref name="falls"/>: it fits, but
    /// nothing is below and it drops off the screen.
    /// </summary>
    private bool PredictLanding(float standX, float facing, out bool falls)
    {
        falls = false;
        _piece.Clear();
        bool flip = facing != _controller.FacingSign;
        foreach (Rect held in _held)
        {
            float cx = held.center.x * (flip ? -1f : 1f) + standX;
            _piece.Add(new Rect(cx - held.width * 0.5f, held.yMin, held.width, held.height));
        }

        ContactFilter2D solids = CpuTerrain.SolidFilter;
        const float slack = 0.2f; // the real check lets a piece clip others by up to 0.25
        foreach (Rect r in _piece)
        {
            Vector2 deep = new Vector2(Mathf.Max(0.05f, r.width - slack * 2f), Mathf.Max(0.05f, r.height - slack * 2f));
            if (Physics2D.OverlapBox(r.center, deep, 0f, solids, _overlaps) > 0) return false;

            int n = Physics2D.OverlapBox(r.center, r.size * 0.95f, 0f, _crowdFilter, _overlaps);
            for (int i = 0; i < n; i++)
                if (_overlaps[i] != null && _overlaps[i].attachedRigidbody != _rb) return false;
        }

        float drop = float.PositiveInfinity;
        foreach (Rect r in _piece)
        {
            Vector2 size = new Vector2(r.width - 0.1f, r.height - 0.1f);
            int n = Physics2D.BoxCast(r.center, size, 0f, Vector2.down, solids, _hits, 30f);
            for (int i = 0; i < n; i++)
            {
                if (_hits[i].collider == null) continue;
                drop = Mathf.Min(drop, Mathf.Max(0f, _hits[i].distance - 0.05f));
                break;
            }
        }
        if (float.IsPositiveInfinity(drop)) { falls = true; return true; }

        for (int i = 0; i < _piece.Count; i++)
        {
            Rect r = _piece[i];
            r.y -= drop;
            _piece[i] = r;
        }
        return true;
    }

    // ── Planner: no way up from here ─────────────────────────────────────────

    /// <summary>
    /// No step to climb and none to build. Everything here changes the
    /// situation so that the next look finds something. The scores sit under a
    /// normal climb's, and breaking out gains weight the longer it is stuck.
    /// </summary>
    private void AddWayOutOptions(in CpuSenses s, bool urgent, float timeCost)
    {
        float headroom = ChickenHeight + 0.05f;
        float roomLeft  = Room(s, -1f, headroom);
        float roomRight = Room(s,  1f, headroom);
        bool  shutIn    = roomLeft < 1f && roomRight < 1f;
        float hurry     = Mathf.Clamp((StuckFor - StuckSeconds) * 0.4f, 0f, 1.6f);

        AddDumpOption(s, urgent, timeCost, roomLeft, roomRight);
        AddKickOptions(s, shutIn, hurry, roomLeft, roomRight);
        AddBumpOption(s, shutIn, hurry);
        AddHopOptions(s, timeCost, relocate: true);
        AddWalkOption(s, roomLeft, roomRight);
    }

    /// <summary>How far it can walk to that side on its own floor (up to 4).</summary>
    private static float Room(in CpuSenses s, float dir, float headroom)
    {
        float room = 0f;
        while (room < 4f && CpuTerrain.FloorAt(s.Position.x + dir * (room + CpuTerrain.ColumnWidth), s.FeetY, 0.15f, headroom))
            room += CpuTerrain.ColumnWidth;
        return room;
    }

    /// <summary>
    /// The piece in hand is no step from anywhere here: place it all the same,
    /// where it does the least harm. Holding on to it was the worst freeze of
    /// the 21 dic test: with no new piece there was never a new option.
    /// </summary>
    private void AddDumpOption(in CpuSenses s, bool urgent, float timeCost, float roomLeft, float roomRight)
    {
        if (_blocks.CurrentBlock is not BlockScript piece || !ReadHeldPiece(piece)) return;

        float headroom = ChickenHeight + 0.05f;
        float wait = (_blocks.CanPlaceBlock && _blocks.IsAvailable ? 0f : 0.3f)
                   + Settings.placeHesitation * (urgent ? 0.4f : 1f) + NextPieceWait;
        Plan best = default;
        best.Score = float.NegativeInfinity;

        foreach (float offset in StandOffsets)
        {
            float spotX = s.Position.x + offset;
            if (offset != 0f && (!CpuTerrain.Standable(spotX, s.FeetY, headroom) || !CpuTerrain.Walkable(s.Position.x, spotX, s.FeetY, headroom)))
                continue;

            for (int side = 0; side < 2; side++)
            {
                float facing = side == 0 ? _controller.FacingSign : -_controller.FacingSign;
                if (Now < (facing > 0f ? _noBuildRightUntil : _noBuildLeftUntil)) continue;
                float standX = StandFor(s, spotX, offset, facing, headroom);
                if (!PredictLanding(standX, facing, out bool falls)) continue;

                float top = float.NegativeInfinity, x = standX + facing;
                foreach (Rect r in _piece)
                    if (r.yMax > top) { top = r.yMax; x = r.center.x; }
                float rise = top - s.FeetY;

                bool  turns = offset != 0f ? facing != Mathf.Sign(offset) : facing != _controller.FacingSign;
                float setup = Mathf.Abs(offset) / Mathf.Max(1f, _model.RunSpeed) + (turns ? 0.15f : 0f) + wait;
                float score = -0.9f - timeCost * 0.4f * setup;

                if (!falls)
                {
                    // Lower than its feet: a floor for the next piece. Reachable: a step
                    // for later. Too tall: a wall, and no wall on the last open side.
                    score += rise <= StretchRise ? 0.3f : -0.4f;
                    float behind = facing > 0f ? roomLeft + offset : roomRight - offset;
                    if (rise > MinStep && behind < 1f) score -= rise > StretchRise ? 1.2f : 0.4f;
                }
                if (score <= best.Score) continue;
                best = new Plan
                {
                    Kind = PlanKind.Build, Dump = true, TakeoffX = standX, Facing = facing,
                    TargetX = x, TargetY = falls ? s.FeetY : top, Expected = setup, Score = score,
                };
            }
        }
        if (best.Valid) _options.Add(best);
    }

    /// <summary>
    /// Kick what is beside it: a piece that shuts it in (three kicks break it,
    /// and each one also slides it away), or a chicken standing in the way.
    /// </summary>
    private void AddKickOptions(in CpuSenses s, bool shutIn, float hurry, float roomLeft, float roomRight)
    {
        BlockScript floor = PieceUnder(s);
        for (int side = 0; side < 2; side++)
        {
            float dir = side == 0 ? 1f : -1f;

            // A piece a little further off also counts: it takes the room its own
            // piece needs, and out of kicking range nothing would ever clear it.
            BlockScript piece = PieceTowards(s, dir, out float distance);
            float walk = Mathf.Clamp(distance - 0.9f, 0f, dir > 0f ? roomRight : roomLeft);
            if (piece != null && distance - walk < KickReachMax - 0.05f)
            {
                float score = -1.3f + hurry + (shutIn ? 0.6f : 0f) - walk * 0.1f;
                if (piece == floor) score -= 1.5f; // it is standing on it too: last resort
                _options.Add(new Plan
                {
                    Kind = PlanKind.Kick, Facing = dir, TakeoffX = s.Position.x + dir * walk,
                    TargetX = s.Position.x + dir * distance, TargetY = s.FeetY,
                    Expected = 1.4f + walk / Mathf.Max(1f, _model.RunSpeed), Score = score,
                });
            }
            else if (ChickenBeside(s, dir) != null)
            {
                _options.Add(new Plan
                {
                    Kind = PlanKind.Kick, Facing = dir, TakeoffX = s.Position.x, TargetX = s.Position.x + dir, TargetY = s.FeetY,
                    Expected = 0.7f, Score = -1.6f + Settings.aggression * 0.8f + hurry * 0.5f,
                });
            }
        }
    }

    /// <summary>Something breakable overhead with room for a run-up: headbutt it.</summary>
    private void AddBumpOption(in CpuSenses s, bool shutIn, float hurry)
    {
        if (PieceAbove(s) == null) return;
        _options.Add(new Plan
        {
            Kind = PlanKind.Bump, TargetX = s.Position.x, TargetY = s.FeetY,
            Expected = 3f, Score = -1.5f + hurry + (shutIn ? 0.6f : 0f),
        });
    }

    private BlockScript PieceUnder(in CpuSenses s) =>
        FirstPiece(new Vector2(s.Position.x, s.FeetY - 0.15f), new Vector2(0.6f, 0.2f));

    /// <summary>A placed piece where its kick would hit, facing <paramref name="dir"/>.</summary>
    private BlockScript PieceBeside(in CpuSenses s, float dir)
    {
        float reach = KickReachMax - KickReachMin;
        return FirstPiece(new Vector2(s.Position.x + dir * (KickReachMin + reach * 0.5f), s.FeetY + 0.37f), new Vector2(reach, 0.5f));
    }

    /// <summary>First placed piece at kicking height to that side, up to a few steps away, and how far its face is.</summary>
    private BlockScript PieceTowards(in CpuSenses s, float dir, out float distance)
    {
        distance = float.PositiveInfinity;
        int n = Physics2D.BoxCast(new Vector2(s.Position.x, s.FeetY + 0.37f), new Vector2(0.1f, 0.5f), 0f, new Vector2(dir, 0f),
                                  CpuTerrain.SolidFilter, _hits, 3f);
        Collider2D nearest = null;
        for (int i = 0; i < n; i++)
        {
            if (_hits[i].collider == null || _hits[i].distance + 0.05f >= distance) continue;
            distance = _hits[i].distance + 0.05f;
            nearest  = _hits[i].collider;
        }
        BlockScript piece = nearest != null ? nearest.GetComponentInParent<BlockScript>() : null;
        return piece != null && piece.IsPlacedPiece ? piece : null;
    }

    private BlockScript PieceAbove(in CpuSenses s)
    {
        int n = Physics2D.BoxCast(new Vector2(s.Position.x, s.FeetY + 1f), new Vector2(BoxWidth, 0.2f), 0f, Vector2.up,
                                  CpuTerrain.SolidFilter, _hits, BumpHeadroom + 1.8f);
        BlockScript nearest = null;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            if (_hits[i].collider == null || _hits[i].distance >= distance) continue;
            distance = _hits[i].distance;
            nearest  = _hits[i].collider.GetComponentInParent<BlockScript>();
        }
        return distance + 1.1f >= BumpHeadroom ? nearest : null;
    }

    private BlockScript FirstPiece(Vector2 centre, Vector2 size)
    {
        int n = Physics2D.OverlapBox(centre, size, 0f, CpuTerrain.SolidFilter, _overlaps);
        for (int i = 0; i < n; i++)
        {
            BlockScript piece = _overlaps[i] != null ? _overlaps[i].GetComponentInParent<BlockScript>() : null;
            if (piece != null && piece.IsPlacedPiece) return piece;
        }
        return null;
    }

    private PlayerController ChickenBeside(in CpuSenses s, float dir)
    {
        foreach (PlayerController other in PlayerController.Active)
        {
            if (other == _controller || !other.isOnGame || !other.IsAlive) continue;
            Vector2 d = (Vector2)other.transform.position - s.Position;
            if (Mathf.Abs(d.y) < 1f && d.x * dir > 0.2f && d.x * dir < KickReachMax) return other;
        }
        return null;
    }

    /// <summary>Along its own floor, to where there is room to build: away from the others rather than to the middle.</summary>
    private void AddWalkOption(in CpuSenses s, float roomLeft, float roomRight, float farthest = 4f)
    {
        float headroom = ChickenHeight + 0.05f;
        float bestScore = float.NegativeInfinity, bestX = 0f;

        for (float off = -farthest; off <= farthest + 0.01f; off += 0.5f)
        {
            if (Mathf.Abs(off) < 1f || (off < 0f ? roomLeft : roomRight) < Mathf.Abs(off)) continue;
            float x = s.Position.x + off;
            if (x < s.ViewLeft + 0.6f || x > s.ViewRight - 0.6f) continue;
            if (!CpuTerrain.Standable(x, s.FeetY, headroom)) continue;

            float alone = 3f; // distance to the nearest chicken around that height
            foreach (PlayerController other in PlayerController.Active)
            {
                if (other == _controller || !other.isOnGame || !other.IsAlive) continue;
                Vector2 p = other.transform.position;
                if (Mathf.Abs(p.y - s.Position.y) < 3f) alone = Mathf.Min(alone, Mathf.Abs(p.x - x));
            }

            float score = alone * 0.5f - Crowding(x, s.FeetY) - Mathf.Abs(off) * 0.12f
                        - Mathf.Abs(x - s.ViewCentreX) * 0.04f + Random.Range(0f, 0.3f);
            if (score > bestScore) { bestScore = score; bestX = x; }
        }

        if (float.IsNegativeInfinity(bestScore)) return;
        _options.Add(new Plan
        {
            Kind = PlanKind.Walk, TargetX = bestX, TargetY = s.FeetY,
            Expected = Mathf.Abs(bestX - s.Position.x) / Mathf.Max(1f, _model.RunSpeed),
            Score = -2.2f + Mathf.Min(0.6f, bestScore * 0.4f),
        });
    }

    /// <summary>
    /// How bad a spot is because of others: a chicken already standing there,
    /// another CPU heading there, or a spot this one recently failed to reach.
    /// </summary>
    private float Crowding(float x, float y)
    {
        float penalty = 0f;
        foreach (PlayerController other in PlayerController.Active)
        {
            if (other == _controller || !other.isOnGame || !other.IsAlive) continue;
            Vector2 p = other.transform.position;
            float feet = p.y + _capsule.offset.y - ChickenHeight * 0.5f;
            if (Mathf.Abs(p.x - x) < 0.9f && Mathf.Abs(feet - y) < 1.2f) penalty += 1.5f;
        }
        foreach (CpuBrain other in All)
        {
            if (other == this) continue;
            Plan plan = other._active.Valid ? other._active : other._pending;
            if (plan.Kind is not (PlanKind.Hop or PlanKind.Build)) continue;
            if (Mathf.Abs(plan.TargetX - x) < 1.2f && Mathf.Abs(plan.TargetY - y) < 0.8f) penalty += 1f;
        }
        foreach (Vector3 a in _avoid)
            if (Mathf.Abs(a.x - x) < 0.8f && Mathf.Abs(a.y - y) < 0.5f) penalty += 3f;
        return penalty;
    }

    // ── Jump simulation ──────────────────────────────────────────────────────

    private bool SimBudgetLeft()
    {
        if (_simTick != Time.fixedTime) { _simTick = Time.fixedTime; _simsThisTick = 0; }
        if (_simsThisTick < MaxSimsPerTick) return true;
        _starved = true;
        return false;
    }

    private bool  _simTire;   // the last simulated jump brushes a tire: it may well bounce it back
    private float TireRisk => _simTire ? TireCost : 0f;

    /// <summary>
    /// Plays a jump forward with the chicken's own values: full jump, steering
    /// in the air toward <paramref name="tx"/> like the motor does, sliding up
    /// walls it runs into, bumping ceilings. True if it comes to rest on the
    /// target. <paramref name="extra"/>: solids that are not there yet (the
    /// piece it is about to place). <paramref name="stretch"/>: the edge is a
    /// hair above the jump's peak; pressed against it at the top, the feet
    /// touch its corner and it can jump again from there, as players do.
    /// <paramref name="drop"/>: no jump, it runs off the edge.
    /// </summary>
    private bool SimulateJump(Vector2 feet, float vx, float tx, float ty, List<Rect> extra, bool stretch, out float time, bool drop = false)
    {
        _simsThisTick++;
        _simTire = false;
        time = 0f;
        float tick = Time.fixedDeltaTime;
        float smoothing = 0f;

        float half = ChickenHeight * 0.5f;
        Vector2 c  = new Vector2(feet.x, feet.y + half + 0.01f);
        float vy   = drop ? 0f : _model.JumpSpeed;
        float hang = drop ? _model.EdgeHang : 0f;
        _simBraking = false;

        while (time < SimMaxSeconds)
        {
            float dt = SimStep;
            time += dt;

            // Sideways: same steering as the motor; a wall stops it, it keeps rising along it.
            float want = AirSteer(tx - c.x, vx) * _model.RunSpeed;
            vx = StepSpeed(vx, want, ref smoothing, dt, inAir: !drop || hang < _model.EdgeHang);
            float nx = c.x + vx * dt;
            if (!_simTire && HitsTire(new Vector2(nx, c.y))) _simTire = true;
            if (BoxFree(new Vector2(nx, c.y), extra)) c.x = nx;
            else vx = smoothing = 0f;

            // Running off an edge it stays up, level with it, for a moment.
            if (hang > 0f)
            {
                if (BoxFree(new Vector2(c.x, c.y - 0.08f), extra)) hang = Mathf.Abs(vx) > 1f || hang < _model.EdgeHang ? hang - dt : 0f;
                if (hang > 0f) { vy = 0f; continue; }
            }

            // Up and down: full jump held to the top, then the heavier fall.
            // The step covers two real ticks; the height is what those two would add.
            float g    = vy > 0f ? _model.Gravity : _model.FallGravity;
            float rose = vy * dt - 0.5f * g * dt * (dt + tick);
            vy = Mathf.Max(vy - g * dt, -25f);

            if (stretch && vy <= 0f)
            {
                bool atEdge = c.y - half >= ty - StretchReach && c.y - half < ty + 0.05f
                           && !BoxFree(new Vector2(c.x + Mathf.Sign(tx - c.x) * 0.25f, c.y), extra);
                if (!atEdge) return false;
                stretch = false;
                vy   = _model.JumpSpeed;
                continue;
            }

            float ny = c.y + Mathf.Max(rose, -25f * dt);
            if (BoxFree(new Vector2(c.x, ny), extra))
            {
                c.y = ny;
                if (vy < 0f && c.y - half < ty - 0.5f) return false; // already below the target
                continue;
            }

            if (vy > 0f) { vy = 0f; continue; } // bumped a ceiling
            if (drop && c.y > feet.y + half - 0.05f) { vy = 0f; continue; } // still running to the edge

            // Landed on something: find where it rests and check it is the target.
            float free = c.y, blocked = ny;
            for (int k = 0; k < 4; k++)
            {
                float mid = (free + blocked) * 0.5f;
                if (BoxFree(new Vector2(c.x, mid), extra)) free = mid; else blocked = mid;
            }
            float landY = free - half;
            // Where it stops, not where it touches down: arriving at speed it slides on.
            float stopX = c.x + vx * _model.DecelTime;
            return Mathf.Abs(c.x - tx) <= LandSlack && Mathf.Abs(stopX - tx) <= LandSlack && Mathf.Abs(landY - ty) <= 0.3f;
        }
        return false;
    }

    private static bool HitsTire(Vector2 centre)
    {
        foreach (Vector2 tire in CpuItems.Tires)
            if (Mathf.Abs(tire.x - centre.x) < CpuItems.TireRadius + 0.35f && Mathf.Abs(tire.y - centre.y) < CpuItems.TireRadius + 0.85f) return true;
        return false;
    }

    /// <summary>
    /// Air steering: toward the target at full speed, letting go just in time
    /// to stop over it. Used by both the simulation and the motor, so what was
    /// simulated is what gets played. Letting go at speed v it still travels
    /// v · deceleration time (PlayerMovement's SmoothDamp), plus the tick the
    /// input takes; counting less made it slide off every narrow ledge.
    /// </summary>
    private float AirSteer(float dx, float vx)
    {
        if (Mathf.Abs(dx) <= 0.08f) return 0f;
        float stopping = Mathf.Abs(vx) * (_model.DecelTime + Time.fixedDeltaTime);
        if (Mathf.Sign(dx) == Mathf.Sign(vx) && Mathf.Abs(dx) <= stopping + 0.05f) return 0f;
        return Mathf.Sign(dx);
    }

    private bool _simBraking;

    /// <summary>One step of the chicken's sideways speed, as PlayerMovement does it: letting go, turning round or slowing down uses the brake.</summary>
    private float StepSpeed(float vx, float want, ref float smoothing, float dt, bool inAir = false)
    {
        bool braking = Mathf.Abs(want) < 0.01f || (Mathf.Sign(want) != Mathf.Sign(vx) && Mathf.Abs(vx) > 0.01f) || Mathf.Abs(want) < Mathf.Abs(vx);
        if (braking != _simBraking) { smoothing = 0f; _simBraking = braking; }
        return Mathf.SmoothDamp(vx, want, ref smoothing, braking ? _model.DecelTime : inAir ? _model.AirAccelTime : _model.AccelTime, Mathf.Infinity, dt);
    }

    /// <summary>Speed after running that far from the speed it has now.</summary>
    private float SpeedAfter(float run, float dir)
    {
        float vx = VelocityX, smoothing = 0f, done = 0f;
        for (int i = 0; i < 40 && done < run; i++)
        {
            vx    = StepSpeed(vx, dir * _model.RunSpeed, ref smoothing, SimStep);
            done += vx * dir * SimStep;
        }
        return vx;
    }

    private Vector2 StandingCentre(float x, float y) => new Vector2(x, y + ChickenHeight * 0.5f + 0.01f);

    /// <summary>The chicken (slimmed a little) fits at this centre: no solid, no planned piece.</summary>
    private bool BoxFree(Vector2 centre, List<Rect> extra)
    {
        Vector2 size = new Vector2(BoxWidth, ChickenHeight - 0.04f);
        if (Physics2D.OverlapBox(centre, size, 0f, CpuTerrain.SolidFilter, _overlaps) > 0) return false;
        if (extra == null) return true;

        Rect me = new Rect(centre - size * 0.5f, size);
        foreach (Rect r in extra)
            if (me.Overlaps(r)) return false;
        return true;
    }

    // ── Motor ────────────────────────────────────────────────────────────────

    /// <summary>Runs the active plan, every tick.</summary>
    private void RunPlan(in CpuSenses s, bool urgent)
    {
        TickJump(s);
        if (StepOffHead(s)) return;

        if (!_active.Valid)
        {
            if (!s.Grounded) { if (!PassInAir(s)) Recover(s); return; }
            _motorNote = _pending.Valid ? "reacciona" : _motorNote is "espera pieza" or "a la desesperada" ? _motorNote : "piensa";
            return;
        }

        if (_active.Kind != PlanKind.Settle && Now - _active.Started > _active.Expected * 1.6f + 1f)
        {
            Fail("tardaba demasiado");
            return;
        }

        switch (_active.Kind)
        {
            case PlanKind.Hop:     HopMotor(s);            break;
            case PlanKind.Walk:    WalkMotor(s);           break;
            case PlanKind.Build:   BuildMotor(s, urgent);  break;
            case PlanKind.Settle:  SettleMotor();          break;
            case PlanKind.Egg:     EggMotor(s);            break;
            case PlanKind.Attack:  AttackMotor(s);         break;
            case PlanKind.Kick:    KickMotor(s);           break;
            case PlanKind.Bump:    BumpMotor(s);           break;
        }
    }

    /// <summary>
    /// In the air without a plan (kicked, or its floor went): make for the
    /// highest floor it can still reach, gliding if it is far.
    /// </summary>
    private void Recover(in CpuSenses s)
    {
        if (Now >= _recoverUntil)
        {
            _recoverUntil = Now + 0.15f;
            _recoverX     = s.Position.x;
            CpuTerrain.Refresh(s.ViewLeft, s.ViewRight, s.ViewBottom, s.ViewTop);

            float headroom = ChickenHeight + 0.05f, best = float.NegativeInfinity;
            for (int c = 1; c < CpuTerrain.Columns - 1; c++)
            {
                float x = CpuTerrain.ColumnX(c), dx = Mathf.Abs(x - s.Position.x);
                if (dx > 5f || x < s.ViewLeft + 0.4f || x > s.ViewRight - 0.4f) continue;
                for (int i = 0; i < CpuTerrain.SurfaceCount(c); i++)
                {
                    CpuTerrain.Surface surface = CpuTerrain.GetSurface(c, i);
                    float below = s.FeetY - surface.Y;
                    if (below < -0.1f || surface.Headroom < headroom || dx > 0.6f + below * 1.6f) continue;
                    float score = Hunting ? -3f * SecondsTo(new Vector2(x, surface.Y), _quarryFeet) - dx * 0.2f   // toward whoever has to take the potato
                                : surface.Y - dx * 0.6f;
                    if (InDanger(StandingCentre(x, surface.Y))) score -= 4f;
                    if (score > best) { best = score; _recoverX = x; }
                }
            }
        }

        _motorNote = "se recoloca en el aire";
        _model     = ReadModel();
        float toFloor = _recoverX - s.Position.x;
        _move = AirSteer(toFloor, VelocityX);
        if (_movement.VelocityY < -2f && TryAirJump()) return;
        if (Mathf.Abs(toFloor) > 1.2f && _movement.VelocityY < 0f) _jumpHeld = true; // glide
    }

    /// <summary>Kick to one side until what is there breaks, slides out of reach or it has given its three.</summary>
    private void KickMotor(in CpuSenses s)
    {
        if (Now < _turnHoldUntil) { _move = _turnDir; return; }

        float toStand = _active.TakeoffX - s.Position.x;
        if (Mathf.Abs(toStand) <= 0.2f) _onStand = true;
        if (!_onStand && _strikes == 0)
        {
            _move = AirSteer(toStand, VelocityX);
            _motorNote = "se acerca a patear";
            CheckBlocked();
            return;
        }
        if (_controller.FacingSign != _active.Facing)
        {
            if (_turnTries >= 2) { Fail("no logra girar"); return; }
            Turn(_active.Facing);
            return;
        }

        _motorNote = _active.Quarry != null ? "patea la pieza de un rival" : "patea para salir";
        if (Now < _nextStrike) return;

        bool chicken = ChickenBeside(s, _active.Facing) != null;
        bool piece   = PieceBeside(s, _active.Facing) != null;
        if (_strikes >= (piece ? KicksPerPlan : 1) || !(chicken || piece))
        {
            CpuTerrain.Invalidate();
            Finish();
            return;
        }

        _strikes++;
        _pressKick  = true;
        float pause = _controller.Values != null ? _controller.Values.kickCooldown : 0.3f;
        _nextStrike = Now + pause + 0.02f + Settings.reactionTime * Random.Range(0.2f, 0.6f);
    }

    /// <summary>Jump straight up into what is overhead: each jump is one hit. With nothing there it is just thrashing about.</summary>
    private void BumpMotor(in CpuSenses s)
    {
        _move = AirSteer(_active.TargetX - s.Position.x, VelocityX);
        if (!s.Grounded) return;

        bool ceiling = PieceAbove(s) != null;
        _motorNote = ceiling ? "cabezazo" : "a la desesperada";

        if (_strikes > 0 && Now - _lastJumpPress < 0.2f) return; // still leaving the ground
        if (_strikes >= (ceiling ? KicksPerPlan : 1))
        {
            CpuTerrain.Invalidate();
            Finish();
            return;
        }
        if (_jumpAt >= 0f || !CanJumpNow) return;

        RequestJump(_model.MaxRise);
        _strikes++;
        if (!ceiling) _pressKick = true;
    }

    private void HopMotor(in CpuSenses s)
    {
        float toTarget = _active.TargetX - s.Position.x;

        if (_active.Stretch && _hopAirborne && StretchOnEdge(s, toTarget)) return;

        if (!s.Grounded)
        {
            _hopAirborne = true;
            if (PassInAir(s)) return;   // someone to give the potato to on the way
            _move = AirSteer(toTarget, VelocityX);
            _motorNote = $"salta a ({_active.TargetX:0.0}, {_active.TargetY:0.0})";
            // Going to fall short, and with a jump left (double jump, teleport).
            if (_movement.VelocityY < 0f && s.FeetY < _active.TargetY + 0.1f && Now - _lastJumpPress > 0.3f) TryAirJump();
            return;
        }

        if (_hopAirborne)
        {
            bool there = Mathf.Abs(s.FeetY - _active.TargetY) < 0.35f && Mathf.Abs(toTarget) < 0.9f;
            if (there)
            {
                _motorNote = "llegó";
                if (Hunting) _avoid.Add(new Vector3(_active.TakeoffX, _active.FloorY, Now + AvoidSeconds));   // not back and forth between two floors
                Finish();
            }
            else Fail("cayó fuera");
            return;
        }

        if (_active.Drop)
        {
            _move      = Mathf.Sign(toTarget);
            _motorNote = "se deja caer";
            CheckBlocked();
            return;
        }

        // On its floor: run to the takeoff spot, then jump and steer like the simulation.
        float toTakeoff = _active.TakeoffX - s.Position.x;
        float hopDir    = Mathf.Abs(toTarget) > 0.05f ? Mathf.Sign(toTarget) : _controller.FacingSign;
        bool  passed    = Mathf.Abs(toTakeoff) > 0.05f && Mathf.Sign(toTakeoff) != hopDir;
        bool  atTakeoff = Mathf.Abs(toTakeoff) <= 0.15f + _movement.SpeedX * Time.fixedDeltaTime || passed;

        if (!atTakeoff)
        {
            _move = Mathf.Sign(toTakeoff);
            _motorNote = $"corre a saltar ({_active.TargetX:0.0}, {_active.TargetY:0.0})";
            CheckBlocked();
            return;
        }

        // Pressed, still on the ground: something stopped the jump (a chicken on its head...).
        if (_lastJumpPress >= _active.Started && Now - _lastJumpPress > 0.35f)
        {
            Fail("no pudo saltar");
            return;
        }

        _move = AirSteer(toTarget, VelocityX);
        _motorNote = "salta";
        RequestJump(_active.TargetY - s.FeetY);
    }

    /// <summary>
    /// The edge was a hair too high: at the peak, pressed against it, the feet
    /// touch its corner and count as standing. Jump again from there.
    /// </summary>
    private bool StretchOnEdge(in CpuSenses s, float toTarget)
    {
        float under = _active.TargetY - s.FeetY;
        if (under < 0.02f || under > 0.4f || Mathf.Abs(toTarget) > 1.6f) return false;
        if (_lastGrounded < _lastJumpPress + 0.25f || Now - _lastGrounded > CoyoteGrace) return false;

        _move = Mathf.Sign(toTarget);
        _motorNote = "apura el borde";
        if (_jumpAt < 0f && CanJumpNow) RequestJump(_model.MaxRise);
        return true;
    }

    private void WalkMotor(in CpuSenses s)
    {
        float dx = _active.TargetX - s.Position.x;
        if (Mathf.Abs(dx) < 0.25f || (s.Grounded && Mathf.Abs(s.FeetY - _active.TargetY) > 0.5f))
        {
            Finish();
            return;
        }
        _move = Mathf.Sign(dx);
        _motorNote = "busca sitio";
        CheckBlocked();
    }

    /// <summary>Walking into something without moving: that plan is not going to work.</summary>
    private void CheckBlocked()
    {
        // By where the body is, not by its speed: shoving against someone keeps the speed up.
        if (_move != 0f && _blockedSince >= 0f && Mathf.Abs(_rb.position.x - _blockedAtX) < 0.15f)
        {
            if (Now - _blockedSince > 0.4f) Fail("atascado");
            else if (Now - _blockedSince > 0.15f && Now >= _nextStrike
                     && ChickenInFront() && Random.value < 0.25f + Settings.aggression * 0.6f)
            {
                // Someone in the way: a kick clears the path sooner than waiting.
                _pressKick  = true;
                _nextStrike = Now + 0.4f;
            }
        }
        else { _blockedSince = Now; _blockedAtX = _rb.position.x; }
    }

    private bool ChickenInFront()
    {
        foreach (PlayerController other in PlayerController.Active)
        {
            if (other == _controller || !other.isOnGame || !other.IsAlive) continue;
            Vector2 d = (Vector2)other.transform.position - _rb.position;
            if (Mathf.Abs(d.y) < 1f && d.x * _move > 0f && Mathf.Abs(d.x) < 1.2f) return true;
        }
        return false;
    }

    private void BuildMotor(in CpuSenses s, bool urgent)
    {
        if (_blocks.CurrentBlock is not BlockScript piece) { Finish(); return; }
        if (!s.Grounded) { _motorNote = "construir: en el aire"; return; }

        // Keep the stick down for a few ticks: one tick can fall between two
        // frames and never reach the movement (input is sampled per frame).
        if (Now < _turnHoldUntil) { _move = _turnDir; return; }

        // First to the spot it chose, braking in time to stop on it. Coming from
        // the side it has to face, it goes a little past and steps back: that way
        // it arrives already turned, instead of turning with a tap on the very
        // edge and sliding off it (a big fall every round in the test bench).
        float toStand = _active.TakeoffX - s.Position.x;
        bool  facingIt = _controller.FacingSign == _active.Facing;
        if (Mathf.Abs(toStand) <= 0.15f && facingIt) _onStand = true;
        if (!_onStand && !facingIt && toStand * _active.Facing < TurnSlide * 0.6f && _turnTries == 0
            && CpuTerrain.FloorAt(_active.TakeoffX - _active.Facing * TurnSlide, s.FeetY, 0.15f, ChickenHeight + 0.05f))
            toStand -= _active.Facing * TurnSlide;
        if (_turnTries == 0 && Mathf.Abs(toStand) > (_onStand ? 0.22f : 0.15f))
        {
            _move = AirSteer(toStand, VelocityX);
            _motorNote = "construir: va a su sitio";
            CheckBlocked();
            return;
        }

        if (_controller.FacingSign != _active.Facing)
        {
            if (_turnTries >= 2) { Fail("no logra girar"); return; }
            Turn(_active.Facing);
            return;
        }

        if (_movement.SpeedX > 0.2f) { _motorNote = "construir: frena"; return; }

        if (!_blocks.CanPlaceBlock || !_blocks.IsAvailable) { _motorNote = "construir: espera pieza"; return; }

        if (_blocks.IsBlockUnavailable)
        {
            _motorNote = "construir: no cabe";
            if (_unavailableSince < 0f) _unavailableSince = Now;
            else if (Now - _unavailableSince > 0.15f) Fail("no cabe la pieza");
            return;
        }
        _unavailableSince = -1f;

        if (_placeAt < 0f)
            _placeAt = Now + Settings.placeHesitation * (urgent ? 0.4f : 1f);

        _motorNote = _active.Dump ? _active.Quarry != null ? "tira la pieza sobre un rival" : "suelta la pieza" : "construir: coloca";
        if (Now < _placeAt) return;

        // It never stops exactly where it planned: from here, is it still a step?
        // On a narrow ledge a few centimetres decide if the piece stays up there.
        if (!_active.Dump && !StillAStep(s, piece))
        {
            _motorNote = "construir: aquí no";
            if (++_misjudged <= 2) { Finish(); return; }
        }
        _misjudged = 0;

        _pressPlace  = true;
        _placedPiece = piece;
        _placedBody  = piece.GetComponent<Rigidbody2D>();
        _active.Kind    = PlanKind.Settle;
        _active.Started = Now;
    }

    private bool StillAStep(in CpuSenses s, BlockScript piece)
    {
        if (!ReadHeldPiece(piece)) return true;
        if (!PredictLanding(s.Position.x, _active.Facing, out bool falls)) return true; // the real check decides
        if (falls) return false;
        foreach (Rect r in _piece)
        {
            float rise = r.yMax - s.FeetY;
            if (rise >= MinStep && rise <= StretchRise && !Covered(r)) return true;
        }
        return false;
    }

    /// <summary>Wait for its new piece to come to rest, then climb it with the real geometry.</summary>
    private void SettleMotor()
    {
        _motorNote = "espera que caiga su pieza";
        float since = Now - _active.Started;

        // Placing was refused after all (it is still in hand).
        if (since > 0.1f && _blocks.CurrentBlock == _placedPiece) { Fail("no se colocó"); return; }

        bool gone    = _placedPiece == null || !_placedPiece.gameObject.activeInHierarchy;
        bool settled = _placedBody == null || _placedBody.linearVelocity.sqrMagnitude < 0.01f;
        // Not a step (dumped, or it slipped past its feet): no need to watch it land.
        bool dumped  = since > 0.15f && (_active.Dump || (_placedBody != null && _placedBody.position.y < FeetY - 3f));
        // Falling past where its step had to be: whatever it ends up being, better look again than watch it.
        bool missed  = since > 0.15f && !gone && !settled && BoundsOf(_placedPiece).yMax < _active.TargetY - 0.35f;
        if (gone || dumped || missed || (since > 0.12f && settled) || since > 1.2f)
        {
            _placedPiece = null;
            CpuTerrain.Invalidate();
            Finish();
        }
    }

    /// <summary>A short tap toward <paramref name="dir"/>: enough to turn round.</summary>
    private void Turn(float dir)
    {
        _move     = dir;
        _turnDir  = dir;
        _turnHoldUntil = Now + TurnTapSeconds;
        _turnTries++;
        _placeAt  = -1f;
        _motorNote = "gira";
    }

    // ── Motor: jumping ───────────────────────────────────────────────────────

    private bool CanJumpNow => Now - _lastGrounded <= CoyoteGrace && Now - _lastJumpPress >= JumpLock;

    /// <summary>Spends a jump in the air, if an item gave it one.</summary>
    private bool TryAirJump()
    {
        if (_movement.AirJumpsRemaining <= 0) return false;
        _pressJump     = true;
        _jumpHeld      = true;
        _fullJump      = true;
        _lastJumpPress = Now;
        return true;
    }

    private void RequestJump(float rise)
    {
        if (_jumpAt >= 0f || !CanJumpNow) return;
        _jumpAt = Now + Random.Range(0f, Settings.jumpJitter);
        // A short hop is a mistake only worth making where it could still be enough.
        _fullJump = rise > _model.MaxRise * 0.45f || Random.value >= Settings.shortHopChance;
    }

    private void TickJump(in CpuSenses s)
    {
        if (_jumpAt >= 0f && Now >= _jumpAt)
        {
            if (CanJumpNow)
            {
                _pressJump     = true;
                _lastJumpPress = Now;
            }
            _jumpAt = -1f;
        }

        // Hold to the top of the jump (full height); a short hop lets go early.
        bool rising = _movement.VelocityY > 0f && !s.Grounded;
        _jumpHeld = _pressJump || (rising && _fullJump);
    }

    // ── Debug view (F3) ──────────────────────────────────────────────────────

    private GUIStyle _labelStyle;

    private void OnGUI()
    {
        if (!DebugOverlay.Visible || _rb == null || !_controller.isOnGame) return;
        Camera cam = GameplayCamera.Get();
        if (cam == null) return;

        _labelStyle ??= new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleCenter };
        _labelStyle.fontSize = Mathf.Max(13, Screen.height / 60);

        Color tint = _controller.LabelColor;
        tint.a = 1f;
        string text = $"<b>Nv{Level} · {IntentName}</b>\n{_motorNote}";
        DrawTag(cam, (Vector2)_rb.position + Vector2.up * 2.6f, text, tint, true);

        Plan plan = _active.Valid ? _active : _pending;
        if (plan.Kind is PlanKind.Hop or PlanKind.Walk or PlanKind.Build)
            DrawTag(cam, new Vector2(plan.TargetX, plan.TargetY + 0.3f), "X", tint, false);
        if (plan.Kind == PlanKind.Hop)
            DrawTag(cam, new Vector2(plan.TakeoffX, FeetY + 0.2f), "^", tint, false);
    }

    private void DrawTag(Camera cam, Vector2 world, string text, Color tint, bool box)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z < 0f) return;

        GUIContent content = new(text);
        Vector2 size = _labelStyle.CalcSize(content);
        Rect rect = new Rect(sp.x - size.x * 0.5f - 6f, Screen.height - sp.y - size.y - 3f, size.x + 12f, size.y + 6f);

        if (box)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
        else GUI.color = tint;

        GUI.Label(rect, content, _labelStyle);
        GUI.color = Color.white;
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (PlayersManager.IsSandbox) return; // Prototipo (sandbox): sin las rayas de a dónde va cada CPU
        if (!Application.isPlaying || _rb == null) return;

        Plan plan = _active.Valid ? _active : _pending;
        if (!plan.Valid || plan.Kind == PlanKind.Settle) return;

        Gizmos.color = _active.Valid ? Color.cyan : Color.gray;
        Vector3 target = new Vector3(plan.TargetX, plan.TargetY, 0f);
        if (plan.Kind == PlanKind.Hop)
        {
            Vector3 takeoff = new Vector3(plan.TakeoffX, FeetY, 0f);
            Gizmos.DrawLine(new Vector3(_rb.position.x, FeetY, 0f), takeoff);
            Gizmos.DrawLine(takeoff, target);
        }
        else Gizmos.DrawLine(_rb.position, target);
        Gizmos.DrawWireCube(target + Vector3.up * 0.1f, new Vector3(0.6f, 0.2f, 0f));
    }
#endif
}
