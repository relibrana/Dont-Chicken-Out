using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The CPU against everyone else (fase 2, dic 2026): going to kick a rival,
/// going for an egg, and getting away from bombs, anvils and POWs. All of it
/// competes with climbing in the same currency (see <see cref="CpuIntent"/>),
/// so a fight only happens when it is worth more than the height it costs.
/// </summary>
public sealed partial class CpuBrain
{
    // A kick reaches from KickReachMin to KickReachMax in front, at the height of the feet.
    private const float KickStand      = 1.15f;  // where to stop to kick: well inside the reach
    private const float KickTravel     = 0.12f;  // from the button to the hit (animation event)
    private const float AttackBase     = 2.3f;   // what sending a rival flying is worth, before the level's taste for it
    private const float EggWorth       = 2.8f;   // an egg on the way beats a normal climb; a far one does not
    private const float EggRange       = 8f;     // "reasonably near"
    private const float EggFromBelow   = 0.5f;   // the kick breaks it with the feet this far below its floor
    private const float HotWorth       = 9f;     // pass the potato on or die
    private const float HotCalm        = 4f;     // …with time left: only if there is someone at hand
    private const float PassSecondsLow = 8.5f;   // fuse left when it starts looking for someone to pass it to: with no item skill, from the start…
    private const float PassSecondsTop = 4f;     // …with all of it, near the end: until then it climbs with the potato's speed

    private readonly Dictionary<Object, float> _noticed = new();   // danger → when it is aware of it (infinity: never)
    private readonly List<Object> _gone = new();
    private bool  _inDanger;
    private float _nextDangerLook, _nextFlee;

    private bool  _hot, _superKick;      // it carries the hot potato / a super kick is running
    private SuperKickState _super;
    private bool  _holdsKick, _wantsFull; // it is charging it / until it is full, not just half
    private bool  _passNow;              // …and it is time to hand it over
    private bool  _handed, _someoneHot;  // …someone passed it on to it / someone else had it when it last looked
    private float _passableAt;           // it cannot be handed over until then
    private float _fuse;                 // what is left of it: the potato's pulse, which everyone sees
    private bool  _powSeen, _powDodge, _powMine;

    private float   _nextAttackAt, _nextPassingLook;
    private Vector2 _rivalAt, _rivalSpeed;   // the rival as it last looked: it sees with its own reaction time
    private float   _nextRivalLook;

    private void ForgetFight()
    {
        _noticed.Clear();
        _inDanger = _hot = _handed = _someoneHot = _passNow = _superKick = _powSeen = _powMine = _holdsKick = false;
        _nextFlee = _nextDangerLook = _nextAttackAt = _nextPassingLook = _nextRivalLook = 0f;
        ForgetItem();
    }

    // ── Dangers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Looks around a few times per second. Each new danger is noticed or not,
    /// by the level's caution, and only after its reaction time. Standing in
    /// one it knows of, it drops what it was doing.
    /// </summary>
    private void NoticeDangers(in CpuSenses s)
    {
        if (Now < _nextDangerLook) return;
        _nextDangerLook = Now + 0.1f;

        bool had   = _hot;
        _hot       = TryGetComponent(out HotPotatoState potato) && potato.IsActive;
        _fuse      = _hot ? potato.FuseRemaining : 0f;
        _handed    = _hot && (had ? _handed : _someoneHot);
        if (_hot && !had) _passableAt = Now + HotPotatoState.TransferImmunitySeconds + Settings.reactionTime;
        _someoneHot = SomeoneElseHot();
        _superKick = TryGetComponent(out _super) && _super.IsActive;
        WatchFuse(s);

        CpuItems.Refresh();

        _gone.Clear();
        foreach (Object known in _noticed.Keys)
        {
            bool still = false;
            foreach (CpuItems.Danger d in CpuItems.Dangers) still |= ReferenceEquals(d.Source, known);
            if (!still) _gone.Add(known);   // pooled: the same object comes back as another danger
        }
        foreach (Object gone in _gone) _noticed.Remove(gone);

        foreach (CpuItems.Danger d in CpuItems.Dangers)
        {
            if (_noticed.ContainsKey(d.Source)) continue;
            // Its own potato is not something to run from: that one it has to hand over. Nor its own full bar.
            if (d.Owner == _controller && (d.Source is SuperKickState)) { _noticed[d.Source] = float.PositiveInfinity; continue; }
            bool sees = d.Owner == _controller || Random.value < Settings.caution;
            _noticed[d.Source] = sees ? Now + Settings.reactionTime * Random.Range(1f, 1.8f) : float.PositiveInfinity;
        }

        _inDanger = InDanger(s.Position);
        if (!_inDanger || !s.Grounded || _active.Kind == PlanKind.Settle) return;

        // Already on its way out? And once per second at most: with no way out
        // (a pit), whatever it chose — build a step, kick through — needs finishing.
        if (Now < _nextFlee) return;
        if (_active.Kind is PlanKind.Hop or PlanKind.Walk && !InDanger(Destination(s, _active))) return;
        if (_pending.Valid && !InDanger(Destination(s, _pending))) return;
        _nextFlee = Now + 1f;
        _active = _pending = default;
        Rethink(own: true);   // the reaction already went into noticing it
    }

    /// <summary>
    /// The potato's clock belongs to the potato, not to who holds it: passed on
    /// early it may come back. So while there is time a good level goes on
    /// climbing, faster than anyone, and hands it over only to someone at hand;
    /// with little left it drops everything and chases, sooner if they are all
    /// far. A low level chases from the start. With a single rival left, a
    /// potato that comes back goes straight back: nobody else can take it. (Measured 23 dic 2026: keeping
    /// it on purpose until the end loses to passing it whenever it can.)
    /// </summary>
    private void WatchFuse(in CpuSenses s)
    {
        bool before = _passNow;
        float travel = _hot ? Mathf.Clamp(NearestRival(s.Position) - 3f, 0f, 8f) * 0.2f : 0f;
        _passNow = _hot && (_passNow || (_handed && Rivals == 1) || _fuse < Mathf.Lerp(PassSecondsLow, PassSecondsTop, Settings.itemSkill) + travel);

        // Time is up: drop whatever it was doing and go. In the air it thinks again on landing.
        if (!_passNow || before || (!s.Grounded && _active.Kind == PlanKind.Hop)) return;
        _active = _pending = default;
        Rethink(own: true);
    }

    private int Rivals
    {
        get
        {
            int n = 0;
            foreach (PlayerController other in PlayerController.Active)
                if (other != _controller && other.isOnGame && other.IsAlive) n++;
            return n;
        }
    }

    private bool SomeoneElseHot()
    {
        foreach (PlayerController other in PlayerController.Active)
            if (Fighting(other) && other.TryGetComponent(out HotPotatoState theirs) && theirs.IsActive) return true;
        return false;
    }

    private bool Aware(in CpuItems.Danger d) => _noticed.TryGetValue(d.Source, out float at) && Now >= at;

    private bool InDanger(Vector2 centre)
    {
        foreach (CpuItems.Danger d in CpuItems.Dangers)
            if (d.MustFlee && d.Covers(centre) && Aware(d)) return true;
        return false;
    }

    /// <summary>Where the chicken's centre will be if it does this.</summary>
    private Vector2 Destination(in CpuSenses s, in Plan plan) => plan.Kind switch
    {
        PlanKind.Hop or PlanKind.Walk                       => StandingCentre(plan.TargetX, plan.TargetY),
        PlanKind.Build or PlanKind.Egg or PlanKind.Attack   => StandingCentre(plan.TakeoffX, s.FeetY),
        _                                                   => s.Position,
    };

    /// <summary>
    /// What the place it would go to adds or takes from an option: dangers,
    /// the hot potato (hers: closer to someone; another's: further from it) and
    /// eggs that are more than one hop away.
    /// </summary>
    private float Surroundings(in CpuSenses s, in Plan plan)
    {
        Vector2 there = Destination(s, plan);
        float bias = 0f;

        foreach (CpuItems.Danger d in CpuItems.Dangers)
            if (d.Covers(there) && Aware(d)) bias -= d.MustFlee ? 3f + 3f * d.Depth(there) : 2.5f;
        if (_inDanger && plan.Kind is PlanKind.Hop or PlanKind.Walk && !InDanger(there)) bias += 4f;

        // Straight through an anvil's lane from one side to the other.
        foreach (CpuItems.Danger d in CpuItems.Dangers)
            if (d.Kind == CpuItems.DangerKind.Column && (s.Position.x < d.Area.xMin && there.x > d.Area.xMax || s.Position.x > d.Area.xMax && there.x < d.Area.xMin) && Aware(d))
                bias -= 3f;

        if (_passNow) return bias;   // the rest is HuntScore's
        if (_hot)
        {
            bias -= Mathf.Clamp(NearestRival(there) - 4f, 0f, 4f) * 0.25f;   // climbing, but not away from everybody: it will need one
        }
        else
        {
            foreach (PlayerController other in PlayerController.Active)
            {
                if (!Fighting(other) || !(other.TryGetComponent(out HotPotatoState theirs) && theirs.IsActive)) continue;
                bias -= Mathf.Max(0f, 3.5f - Vector2.Distance(other.transform.position, there)) * Settings.caution;
            }
        }

        if (!s.Urgent && plan.Quarry == null && plan.Kind is PlanKind.Hop or PlanKind.Walk)
        {
            float gain = 0f;
            foreach (CpuItems.Egg egg in CpuItems.Eggs)
            {
                float now = Vector2.Distance(EggSpot(egg), s.Position);
                if (now < EggRange) gain = Mathf.Max(gain, now - Vector2.Distance(EggSpot(egg), there));
            }
            bias += Mathf.Min(gain, 3f) * 0.25f;
        }
        return bias;
    }

    /// <summary>Out of the blast or from under the anvil: along its floor if it can, else to another one.</summary>
    public void AddDodgeOptions(in CpuSenses s)
    {
        if (!_inDanger) return;

        float headroom = ChickenHeight + 0.05f;
        bool walks = false;
        for (int side = -1; side <= 1; side += 2)
        {
            float room = Room(s, side, headroom);
            for (float off = 0.5f; off <= room; off += 0.25f)
            {
                float x = s.Position.x + side * off;
                if (x < s.ViewLeft + 0.5f || x > s.ViewRight - 0.5f) break;
                if (InDanger(new Vector2(x, s.Position.y)) || !CpuTerrain.Standable(x, s.FeetY, headroom)) continue;

                float time = off / Mathf.Max(1f, _model.RunSpeed);
                _options.Add(new Plan { Kind = PlanKind.Walk, TargetX = x, TargetY = s.FeetY, Expected = time, Score = 0.5f - time * 1.4f });
                walks = true;
                break;
            }
        }
        if (!walks) AddHopOptions(s, 1.4f, relocate: true);
    }

    /// <summary>In the air over a bomb or under an anvil: drift out, unless the jump already ends outside.</summary>
    private void DodgeInAir(in CpuSenses s)
    {
        if (s.Grounded || !InDanger(s.Position)) return;
        if (_active.Kind == PlanKind.Hop && !InDanger(Destination(s, _active))) return;

        foreach (CpuItems.Danger d in CpuItems.Dangers)
        {
            if (!d.MustFlee || !d.Covers(s.Position) || !Aware(d)) continue;
            float away = s.Position.x >= d.Area.center.x ? 1f : -1f;
            // Against a wall that way: under it to the other side.
            if (!BoxFree(s.Position + new Vector2(away * 0.6f, 0f), null)) away = -away;
            _move      = away;
            _motorNote = "se aparta en el aire";
            return;
        }
    }

    /// <summary>The POW stuns whoever is on the ground when the count ends: be in the air.</summary>
    private void DodgePow(in CpuSenses s)
    {
        float left = PowSequence.SecondsToBlast;
        if (left < 0f) { _powSeen = _powMine = false; return; }

        if (!_powSeen)
        {
            _powSeen  = true;
            _powDodge = _powMine || Random.value < Settings.caution;
        }
        if (!_powDodge || !s.Grounded || left > 0.28f + Settings.jumpJitter || left < 0.04f) return;

        RequestJump(_model.MaxRise);
        _motorNote = "salta el POW";
    }

    // ── Rivals ───────────────────────────────────────────────────────────────

    private bool Fighting(PlayerController other) => other != _controller && other.isOnGame && other.IsAlive && !other.InTransit;

    /// <summary>Worth kicking: the metal chicken hardly moves, and kicking one stuck in moco helps it out.</summary>
    private bool Kickable(PlayerController other) =>
        Fighting(other) && (_hot || !other.ImpulseImmune)
        && !(other.TryGetComponent(out MocoStuckState stuck) && stuck.IsActive);

    // ── Super kick ───────────────────────────────────────────────────────────

    /// <summary>Charge from which it does something: half in the version with the bar, the red flame in the main one.</summary>
    private float UsefulBar => _super != null ? _super.UsefulAt : 1f;

    private float Bar => _superKick && _super != null ? _super.ChargeT : 0f;

    /// <summary>The bar is where it wants it. With the state about to end, half of it will do.</summary>
    private bool BarReady => Bar >= (_wantsFull && _super.TimeLeft > 1f ? 1f : UsefulBar);

    /// <summary>
    /// The super kick is charged by holding the button: it holds it while it
    /// goes about its business and lets go with a rival in front. The better it
    /// is with items, the more often it waits for the full bar, the one that
    /// kills. It runs slower while charging, so escaping the bottom comes first.
    /// </summary>
    private void ChargeSuperKick(in CpuSenses s)
    {
        if (!_superKick) { _holdsKick = false; return; }

        if (_holdsKick && _super.Charging)
        {
            if (s.Urgent && Bar >= UsefulBar && !_pressKick) LetGo();
            return;
        }

        _holdsKick = false;
        // Not with too little time left to get to half, nor with something more pressing at hand.
        if (_pressKick || _hot || s.Urgent || _inDanger || _super.TimeLeft < _super.UsefulSeconds + 0.3f) return;
        if (Now < _nextStrike) return;
        _holdsKick = true;
        _wantsFull = Random.value < 0.15f + 0.8f * Settings.itemSkill;
        _input.CpuPressKick(hold: true);
    }

    private void LetGo()
    {
        _holdsKick  = false;
        _nextStrike = Now + 0.4f;
        _input.CpuReleaseKick();
    }

    private float NearestRival(Vector2 from)
    {
        float nearest = 20f;
        foreach (PlayerController other in PlayerController.Active)
            if (Fighting(other)) nearest = Mathf.Min(nearest, Vector2.Distance(other.transform.position, from));
        return nearest;
    }

    /// <summary>Is it in front of the kick, seen from here? <paramref name="d"/>: rival minus me.</summary>
    private static bool InKickReach(Vector2 d, float facing) =>
        d.x * facing > 0.15f && d.x * facing < 1.7f && d.y > -1.5f && d.y < 0.55f;

    public void AddAttackOptions(in CpuSenses s)
    {
        if (Hunting) { AddHuntOptions(s); return; }
        if (s.Urgent || _inDanger) return;
        // With the bar still low, a kick now would waste it: it goes on with its own until it is worth something.
        bool loaded = Bar >= (_wantsFull ? 0.75f : 0.4f);
        if (_superKick && !loaded && !_hot) return;
        if (!_hot && !loaded && Now < _nextAttackAt) return;

        float headroom = ChickenHeight + 0.05f;
        float timeCost = TimeCost(false);
        float range    = _hot ? 5f : loaded ? 7f : 3f + 3f * Settings.aggression;

        foreach (PlayerController rival in PlayerController.Active)
        {
            if (!Kickable(rival)) continue;
            Vector2 at = rival.transform.position, d = at - s.Position;
            float dist = Mathf.Abs(d.x);
            if (dist > range) continue;
            if (!rival.IsGrounded && !_hot) continue;   // let it land first

            float dir   = d.x >= 0f ? 1f : -1f;
            float worth;
            if (_hot) worth = HotCalm;
            else if (loaded) worth = 4f + 2f * Settings.aggression;
            else
            {
                float taste = s.Rank switch { CpuRank.Even => 1.2f, CpuRank.Ahead => 0.9f, _ => 0.5f };
                worth = Settings.aggression * taste * (AttackBase + (NothingBehind(at, dir, s.FeetY, headroom) ? 1f : 0f));

                // One at a time: three CPUs on the same chicken is no fun for it.
                foreach (CpuBrain other in All)
                    if (other != this && other._active.Kind == PlanKind.Attack && other._active.Quarry == rival) worth -= 1.2f;
            }

            float stand = dist > KickStand ? at.x - dir * KickStand : s.Position.x;
            if (Mathf.Abs(d.y) < 1.1f && (dist <= 1.6f || CpuTerrain.Walkable(s.Position.x, stand, s.FeetY, headroom)))
            {
                float time = Mathf.Max(0f, dist - KickStand) / Mathf.Max(1f, _model.RunSpeed) + 0.35f;
                _options.Add(new Plan
                {
                    Kind = PlanKind.Attack, Quarry = rival, Facing = dir, TakeoffX = stand, TargetX = at.x, TargetY = s.FeetY,
                    Expected = time + 0.6f, Score = worth - timeCost * time,
                });
            }
            else if (worth > 0.5f)   // on another floor: a hop to its side first
                AddHopBeside(s, rival, at.x, s.FeetY + d.y, worth, headroom, timeCost);
        }
    }

    /// <summary>
    /// One hop to stand within a kick of something on another floor (a rival,
    /// an egg). Never down into the danger strip. Going up on the way is a bonus.
    /// </summary>
    private bool AddHopBeside(in CpuSenses s, Object quarry, float x, float floorY, float worth, float headroom, float timeCost)
    {
        float dy = floorY - s.FeetY;
        if (dy > StretchRise || dy < -4f || floorY < Mathf.Lerp(s.ViewBottom, s.ViewTop, Settings.dangerHeight)) return false;

        float dir = x >= s.Position.x ? 1f : -1f;
        for (int side = 0; side < 2; side++)
        {
            float tx = x + (side == 0 ? -dir : dir) * KickStand;
            if (tx < s.ViewLeft + 0.4f || tx > s.ViewRight - 0.4f || !CpuTerrain.Standable(tx, floorY, headroom)) continue;
            if (!SimBudgetLeft()) return false;

            bool stretch = dy > _model.MaxRise - RiseMargin;
            if (!FindTakeoff(s, tx, floorY, headroom, stretch, out float takeoff, out float flight)) continue;

            float time = Mathf.Abs(takeoff - s.Position.x) / Mathf.Max(1f, _model.RunSpeed) + flight;
            _options.Add(new Plan
            {
                Kind = PlanKind.Hop, Quarry = quarry, TakeoffX = takeoff, TargetX = tx, TargetY = floorY,
                Expected = time, Stretch = stretch,
                Score = worth + dy * (dy > 0f ? 0.8f : 0.5f) - timeCost * (time + 0.3f) - Crowding(tx, floorY) - (stretch ? StretchCost : 0f) - TireRisk,
            });
            return true;
        }
        return false;
    }

    // ── Pieces against rivals ────────────────────────────────────────────────

    /// <summary>
    /// The other way of getting at someone (diseño, 18 dic 2026). Below them:
    /// kick away the piece that holds them up. Above or level: shove a piece
    /// onto whoever is behind it, or drop its own on somebody further down.
    /// </summary>
    public void AddSabotageOptions(in CpuSenses s)
    {
        if (s.Urgent || _inDanger || _passNow || Now < _nextAttackAt) return;

        float headroom = ChickenHeight + 0.05f;
        BlockScript floor = PieceUnder(s);
        for (int side = 0; side < 2; side++)
        {
            float dir = side == 0 ? 1f : -1f;
            BlockScript piece = PieceTowards(s, dir, out float distance);
            if (piece == null || piece == floor) continue;

            float walk = Mathf.Clamp(distance - 0.9f, 0f, Room(s, dir, headroom));
            if (distance - walk > KickReachMax - 0.05f) continue;

            float worth = 0f;
            PlayerController victim = null;
            Rect box = BoundsOf(piece);
            foreach (PlayerController rival in PlayerController.Active)
            {
                if (!Fighting(rival) || !rival.IsGrounded) continue;
                Vector2 at = rival.transform.position;
                float value = 0f;
                if (at.x > box.xMin - 0.3f && at.x < box.xMax + 0.3f && at.y > box.yMax + 0.6f && at.y < box.yMax + 5f)
                    value = s.Rank switch { CpuRank.Behind => 2.4f, CpuRank.Even => 1.6f, _ => 0.6f };        // it is what it stands on
                else if ((at.x - s.Position.x) * dir > 0f && at.y > box.yMin && at.y < box.yMax + 0.6f
                         && Mathf.Abs(at.x - (dir > 0f ? box.xMax : box.xMin)) < 2.2f)
                    value = s.Rank switch { CpuRank.Ahead => 2.2f, CpuRank.Even => 1.6f, _ => 0.6f };         // it is right behind it
                if (value > worth) { worth = value; victim = rival; }
            }
            if (victim == null) continue;

            float time = walk / Mathf.Max(1f, _model.RunSpeed) + 0.8f;
            _options.Add(new Plan
            {
                Kind = PlanKind.Kick, Quarry = victim, Facing = dir, TakeoffX = s.Position.x + dir * walk,
                TargetX = s.Position.x + dir * distance, TargetY = s.FeetY,
                Expected = time + 0.8f, Score = Settings.aggression * worth * 1.3f - TimeCost(false) * time,
            });
        }

        if (s.Rank == CpuRank.Ahead) AddDropOnRival(s, headroom);
    }

    /// <summary>Well ahead it can spare a piece: onto the head of someone below, or closing the way up right over it.</summary>
    private void AddDropOnRival(in CpuSenses s, float headroom)
    {
        if (_blocks.CurrentBlock is not BlockScript piece || !_blocks.CanPlaceBlock || !_blocks.IsAvailable) return;

        PlayerController below = null;
        foreach (PlayerController rival in PlayerController.Active)
        {
            if (!Fighting(rival)) continue;
            Vector2 d = (Vector2)rival.transform.position - s.Position;
            if (d.y < -1.5f && d.y > -9f && Mathf.Abs(d.x) < 4f) { below = rival; break; }
        }
        if (below == null || !ReadHeldPiece(piece)) return;

        Vector2 at   = below.transform.position;
        Rect    body = new Rect(at.x - 0.5f, at.y - 1f, 1f, 3.2f);   // it and the room it needs to jump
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
                if (!PredictLanding(standX, facing, out bool falls) || falls) continue;

                bool hits = false;
                foreach (Rect r in _piece) hits |= r.Overlaps(body);
                if (!hits) continue;

                float setup = Mathf.Abs(offset) / Mathf.Max(1f, _model.RunSpeed) + Settings.placeHesitation + 0.3f;
                _options.Add(new Plan
                {
                    Kind = PlanKind.Build, Dump = true, Quarry = below, TakeoffX = standX, Facing = facing,
                    TargetX = standX + facing, TargetY = s.FeetY, Expected = setup,
                    Score = Settings.aggression * 2.6f - TimeCost(false) * setup,
                });
                return;
            }
        }
    }

    private static Rect BoundsOf(BlockScript piece)
    {
        Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity), max = -min;
        foreach (Collider2D col in piece.GetColliders())
        {
            if (col == null || !col.enabled) continue;
            Bounds b = col.bounds;
            min = new Vector2(Mathf.Min(min.x, b.min.x), Mathf.Min(min.y, b.min.y));
            max = new Vector2(Mathf.Max(max.x, b.max.x), Mathf.Max(max.y, b.max.y));
        }
        return new Rect(min, max - min);
    }

    /// <summary>Kicked that way it flies off its floor instead of landing on it.</summary>
    private static bool NothingBehind(Vector2 rival, float dir, float feetY, float headroom) =>
        !CpuTerrain.FloorAt(rival.x + dir * 2.5f, feetY, 0.6f, headroom) && !CpuTerrain.FloorAt(rival.x + dir * 4f, feetY, 0.6f, headroom);

    /// <summary>Run to the rival and kick it, chasing it a little if it moves; never off its own floor.</summary>
    private void AttackMotor(in CpuSenses s)
    {
        var rival = _active.Quarry as PlayerController;
        if (rival == null || !Kickable(rival)) { EndAttack(); return; }
        if (!s.Grounded && !_passNow) { _motorNote = "a por él: en el aire"; return; }

        // It sees where the rival was a moment ago: a low level kicks at where it used to be.
        if (Now >= _nextRivalLook)
        {
            _nextRivalLook = Now + Settings.reactionTime * 0.6f;
            _rivalAt       = rival.transform.position;
            _rivalSpeed    = rival.Velocity;
        }
        if (_passNow) { HuntMotor(s, rival); return; }

        Vector2 d   = _rivalAt - s.Position;
        float   dir = d.x >= 0f ? 1f : -1f;
        if (Mathf.Abs(d.y) > 1.8f) { EndAttack(); return; }   // it left

        Vector2 atHit = d;
        atHit.x += (_rivalSpeed.x - VelocityX) * KickTravel * Settings.itemSkill;

        if (InKickReach(atHit, dir) || Mathf.Abs(d.x) < 0.6f)
        {
            _motorNote = "patea a un rival";
            if (_controller.FacingSign != dir) { _move = dir; return; }
            if (Now < _nextStrike || (_hot && Now < _passableAt)) return;
            if (_superKick && !_hot && _holdsKick && !BarReady) { _motorNote = "carga la súper patada"; return; }
            if (_strikes >= 1 + Mathf.RoundToInt(Settings.aggression * 2f) && !_hot && !_superKick) { EndAttack(); return; }
            Strike();
            return;
        }

        // Kicked and gone: that was the idea.
        if (_strikes > 0 && Now > _nextStrike - 0.05f && !_hot && !_superKick) { EndAttack(); return; }

        CpuTerrain.Refresh(s.ViewLeft, s.ViewRight, s.ViewBottom, s.ViewTop);
        if (!CpuTerrain.FloorAt(s.Position.x + dir * 0.6f, s.FeetY, 0.3f, ChickenHeight + 0.05f)) { EndAttack(); return; }
        _move      = dir;
        _motorNote = "a por un rival";
        CheckBlocked();
    }

    private void Strike()
    {
        _strikes++;
        _pressKick  = true;
        float pause = _controller.Values != null ? _controller.Values.kickCooldown : 0.3f;
        _nextStrike = Now + pause + 0.02f + Settings.reactionTime * Random.Range(0.2f, 0.6f);
    }

    private void EndAttack()
    {
        LeaveAlone(_active);
        Finish();
    }

    /// <summary>Done with that rival or that egg for now, whether it went well or not.</summary>
    private void LeaveAlone(in Plan plan)
    {
        if (plan.Kind == PlanKind.Attack || (plan.Kind is PlanKind.Kick or PlanKind.Build && plan.Quarry != null)) _nextAttackAt = Now + Mathf.Lerp(6f, 1.6f, Settings.aggression);
        else if (plan.Kind == PlanKind.Egg) _avoid.Add(new Vector3(plan.TargetX, plan.TargetY, Now + AvoidSeconds));
    }

    /// <summary>
    /// Standing on the head of the one it wants to give the potato to: a kick
    /// does not reach down there. Off to the side with floor, and the pass
    /// comes on the way down.
    /// </summary>
    private bool StepOffHead(in CpuSenses s)
    {
        if (!_passNow || !s.Grounded) return false;

        foreach (PlayerController rival in PlayerController.Active)
        {
            if (!Kickable(rival)) continue;
            Vector2 at = rival.transform.position, d = at - s.Position;
            if (d.y > -1.4f || d.y < -2.6f || Mathf.Abs(d.x) > KickStand - 0.1f) continue;

            float side = d.x > 0f ? -1f : 1f;
            if (!BoxFree(s.Position + new Vector2(side * 0.6f, 0f), null)) side = -side;
            else if (!FloorBeside(at, side) && FloorBeside(at, -side) && BoxFree(s.Position - new Vector2(side * 0.6f, 0f), null)) side = -side;

            _active = _pending = default;
            _move      = side;
            _motorNote = "se baja a pasar la papa";
            return true;
        }
        return false;
    }

    private bool FloorBeside(Vector2 rival, float side) =>
        CpuTerrain.FloorAt(rival.x + side * KickStand, rival.y - ChickenHeight * 0.5f, 0.8f, ChickenHeight + 0.05f);

    /// <summary>
    /// Falling next to someone with the potato to pass (the teleport leaves it
    /// right over the highest one): to their side, not onto their head, and
    /// facing them. The kick itself is <see cref="KickInPassing"/>'s.
    /// </summary>
    private bool PassInAir(in CpuSenses s)
    {
        if (!_passNow || s.Grounded) return false;

        PlayerController target = null;
        float best = 4f;
        foreach (PlayerController rival in PlayerController.Active)
        {
            if (!Kickable(rival)) continue;
            Vector2 to = (Vector2)rival.transform.position - s.Position;
            float over = _movement.VelocityY > 0f ? 2.5f : 0.6f;   // going up it still can meet someone higher
            if (to.y > over || to.y < -4f || Mathf.Abs(to.x) >= best) continue;
            best   = Mathf.Abs(to.x);
            target = rival;
        }
        if (target == null) return false;

        Vector2 d   = (Vector2)target.transform.position - s.Position;
        float   dir = d.x >= 0f ? 1f : -1f;
        _model      = ReadModel();
        _motorNote  = "cae a pasar la papa";
        if (d.y < -1.4f && Mathf.Abs(d.x) < KickStand - 0.1f)
        {
            // Still over it: out to the nearer side, or the other one if there is a wall.
            float side = BoxFree(s.Position + new Vector2(-dir * 0.6f, 0f), null) ? -dir : dir;
            _move = side;
        }
        else _move = dir;
        return true;
    }

    /// <summary>
    /// Someone right in front of its beak while it does something else: a kick
    /// on the way past, without changing its plan. The more aggressive, the
    /// fewer it lets go.
    /// </summary>
    private void KickInPassing(in CpuSenses s)
    {
        if (_pressKick || _pressPlace || Now < _nextStrike || Now < _nextPassingLook) return;
        _nextPassingLook = Now + (_passNow ? Mathf.Min(0.12f, Settings.reactionTime * 0.5f) : 0.12f);
        bool sure = _hot || _superKick;
        if (!sure && _active.Kind is PlanKind.Build or PlanKind.Settle or PlanKind.Egg) return;

        float facing = _controller.FacingSign;

        // An egg on the way, on the ground or in mid jump. Even the lowest level takes most of them.
        if (!_passNow && _controller.ItemSlot.Held == null && Random.value < 0.35f + 0.6f * Settings.itemSkill)
            foreach (CpuItems.Egg egg in CpuItems.Eggs)
            {
                if (egg.Capsule == null || !EggInReach(s, egg.Capsule.transform.position)) continue;
                _pressKick  = true;
                _nextStrike = Now + 0.4f;
                return;
            }

        if (_hot && Now < _passableAt) return;
        foreach (PlayerController rival in PlayerController.Active)
        {
            if (!Kickable(rival) || !InKickReach((Vector2)rival.transform.position - s.Position, facing)) continue;
            if (_superKick && !_hot && !BarReady) return;   // not yet: the bar is still filling
            if (Random.value > (sure ? 0.9f : Settings.aggression * 0.45f)) return;
            // It would also hit (and shove) the piece it is about to use.
            if (!sure && PieceBeside(s, facing) != null) return;

            _pressKick  = true;
            _nextStrike = Now + 0.4f;
            return;
        }
    }

    // ── Eggs ─────────────────────────────────────────────────────────────────

    private static Vector2 EggSpot(in CpuItems.Egg egg) => new Vector2(egg.At.x, egg.FloorY + 1f);

    /// <summary>
    /// An egg within a hop or a short run: to it, and break it. If it is still
    /// falling it goes to where it will land. Worth less with an item already
    /// waiting (the new one would be lost) or with a rival closer to it.
    /// </summary>
    public void AddEggOptions(in CpuSenses s)
    {
        if (_inDanger || _passNow) return;

        float headroom = ChickenHeight + 0.05f;
        float timeCost = TimeCost(false);

        foreach (CpuItems.Egg egg in CpuItems.Eggs)
        {
            Vector2 spot = EggSpot(egg);
            float   dx   = egg.At.x - s.Position.x, dy = egg.FloorY - s.FeetY;
            if (Mathf.Abs(dx) > EggRange || dy > StretchRise || dy < -4f) continue;
            if (GaveUpOn(egg.At.x, egg.FloorY)) continue;

            float worth = EggWorth;
            if (_controller.ItemSlot.Held != null) worth *= 0.45f;
            float mine = Vector2.Distance(spot, s.Position);
            foreach (PlayerController other in PlayerController.Active)
                if (Fighting(other) && Vector2.Distance(spot, other.transform.position) < mine - 1.5f) { worth *= 0.65f; break; }

            float dir = dx >= 0f ? 1f : -1f;

            // Still coming down: no use standing under it. Climb meanwhile, and be there when it is in reach.
            float falling = FallTime(egg) - 0.5f;

            // From this floor: anywhere the kick reaches it.
            if (dy > -0.65f && dy < 0.6f)
            {
                float stand = Mathf.Abs(dx) > KickStand ? egg.At.x - dir * KickStand : s.Position.x;
                if (Mathf.Abs(stand - s.Position.x) < 0.05f || CpuTerrain.Walkable(s.Position.x, stand, s.FeetY, headroom))
                {
                    float time = Mathf.Abs(stand - s.Position.x) / Mathf.Max(1f, _model.RunSpeed) + 0.3f;
                    if (falling > time + 0.3f) continue;
                    _options.Add(new Plan
                    {
                        Kind = PlanKind.Egg, Quarry = egg.Capsule, Facing = dir, TakeoffX = stand, TargetX = egg.At.x, TargetY = egg.FloorY,
                        Expected = time + 0.8f, Score = worth - timeCost * time,
                    });
                    continue;
                }
            }

            if (AddHopBeside(s, egg.Capsule, egg.At.x, egg.FloorY, worth, headroom, timeCost)) continue;

            // Up there with nowhere to stand beside it (the top of a tower): jump next to it and kick in the air.
            if (dy > 0.5f && dy - EggFromBelow < _model.MaxRise - RiseMargin) AddJumpAtEgg(s, egg, worth, headroom, timeCost);
        }
    }

    private void AddJumpAtEgg(in CpuSenses s, in CpuItems.Egg egg, float worth, float headroom, float timeCost)
    {
        float near = s.Position.x <= egg.At.x ? -1f : 1f;
        for (int i = 0; i < 2; i++)
        {
            float side  = i == 0 ? near : -near;
            float gap   = (s.Position.x - egg.At.x) * side;                       // already on that side and at the right distance?
            float stand = gap > 0.8f && gap < 1.5f ? s.Position.x : egg.At.x + side * KickStand;
            if (stand < s.ViewLeft + 0.4f || stand > s.ViewRight - 0.4f) continue;
            if (Mathf.Abs(stand - s.Position.x) > 0.05f && !CpuTerrain.Walkable(s.Position.x, stand, s.FeetY, headroom)) continue;

            bool clear = true;
            float top = egg.FloorY - EggFromBelow;
            for (float feet = top; clear && feet > s.FeetY + 0.3f; feet -= 1.2f) clear = BoxFree(StandingCentre(stand, feet), null);
            if (!clear) continue;

            float time = Mathf.Abs(stand - s.Position.x) / Mathf.Max(1f, _model.RunSpeed) + 0.6f;
            _options.Add(new Plan
            {
                Kind = PlanKind.Egg, Quarry = egg.Capsule, Facing = -side, TakeoffX = stand, TargetX = egg.At.x, TargetY = egg.FloorY,
                Expected = time + 1.2f, Score = worth - timeCost * (time + 0.3f),
            });
            return;
        }
    }

    /// <summary>Seconds until it rests on its floor (it falls at a steady speed).</summary>
    private static float FallTime(in CpuItems.Egg egg)
    {
        if (egg.Capsule == null || !egg.Capsule.TryGetComponent(out Rigidbody2D body) || body.linearVelocity.y > -0.2f) return 0f;
        return Mathf.Max(0f, egg.Capsule.transform.position.y - 0.4f - egg.FloorY) / Mathf.Max(3f, -body.linearVelocity.y);
    }

    private bool GaveUpOn(float x, float y)
    {
        foreach (Vector3 a in _avoid)
            if (Mathf.Abs(a.x - x) < 1.4f && Mathf.Abs(a.y - y) < 0.5f) return true;
        return false;
    }

    private void EggMotor(in CpuSenses s)
    {
        var egg = _active.Quarry as ItemCapsule;
        if (egg == null || !egg.gameObject.activeInHierarchy)   // broken, by it or by someone else
        {
            _active = default;
            Rethink(own: true);
            return;
        }

        Vector2 at  = egg.transform.position;
        float   dx  = at.x - s.Position.x, dir = dx >= 0f ? 1f : -1f;
        bool    high = at.y - 0.4f > s.FeetY + 0.65f;

        if (!s.Grounded)
        {
            _motorNote = "salta a por el huevo";
            if (Mathf.Abs(dx) > 1.5f) _move = dir;
            else if (Mathf.Abs(dx) < 0.75f) _move = 0f;
            if (EggInReach(s, at) && Now >= _nextStrike) Strike();
            return;
        }
        if (Now < _turnHoldUntil) { _move = _turnDir; return; }

        float side = _active.Facing != 0f && high ? -_active.Facing : -dir;   // under a tower the side matters: the other one may be closed
        float toStand = at.x + side * KickStand - s.Position.x;
        if (Mathf.Abs(dx) > 1.6f || (high && Mathf.Abs(dx) < 0.7f))
        {
            _move      = AirSteer(toStand, VelocityX);
            _motorNote = "va por el huevo";
            CheckBlocked();
            return;
        }
        if (_controller.FacingSign != dir) { Turn(dir); return; }

        _motorNote = "rompe el huevo";
        if (_strikes >= 4 || Now > _active.Started + 6f) { Fail("no rompe el huevo"); return; }
        if (high)
        {
            // Still coming down: up to meet it as soon as the jump reaches. Resting up there: the same, or never.
            bool comingDown = egg.TryGetComponent(out Rigidbody2D body) && body.linearVelocity.y < -0.2f;
            if (comingDown && at.y - 0.4f - s.FeetY - EggFromBelow > _model.MaxRise - 0.2f) return;
            if (at.y - 0.4f - s.FeetY - EggFromBelow > _model.MaxRise) { Fail("el huevo está muy alto"); return; }
            if (_lastJumpPress >= _active.Started && Now - _lastJumpPress < 0.5f) return;
            RequestJump(_model.MaxRise);
            return;
        }
        if (Now >= _nextStrike) Strike();
    }

    /// <summary>Would a kick pressed now reach it? The hitbox opens a moment later, and it may be going up or down.</summary>
    private bool EggInReach(in CpuSenses s, Vector2 egg)
    {
        Vector2 d = egg - s.Position;
        d.y -= _movement.IsGrounded ? 0f : _movement.VelocityY * 0.14f;
        float ahead = d.x * _controller.FacingSign;
        return ahead > 0.35f && ahead < 1.85f && d.y > -1.15f && d.y < -0.05f;
    }
}
