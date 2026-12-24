using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Passing the hot potato on when its time is up (24 dic 2026). Until then the
/// CPU only knew how to attack someone standing still on a floor it could jump
/// to: a rival in the air, far below or at the bottom left it with no attack
/// at all, and it went back to climbing until it blew up. Now, while
/// <c>_passNow</c>, everything it does is measured by one thing: how much
/// sooner it gets to the rival. Height is worth nothing to a chicken about to
/// explode.
/// </summary>
public sealed partial class CpuBrain
{
    private const float HuntDown    = 9f;    // how far down it follows someone
    private const float HuntFloor   = 0.9f;  // …but no lower than this above the bottom of the screen: that is dying too
    private const float ClimbPerUnit = 0.3f; // seconds per unit of height, going up…
    private const float DropPerUnit  = 0.09f;// …and down
    private const float LedgeDrop    = 0.7f; // lower than this it walks off the edge instead of jumping

    private PlayerController _quarry;   // who it is after while _passNow
    private Vector2 _quarryFeet;        // the spot on the floor where that one is, or is about to land

    private bool Hunting => _passNow && _quarry != null;

    /// <summary>Whoever it gets to first.</summary>
    private void FindQuarry(in CpuSenses s)
    {
        _quarry = null;
        if (!_passNow) return;

        float best = float.PositiveInfinity;
        foreach (PlayerController rival in PlayerController.Active)
        {
            if (!Kickable(rival)) continue;
            Vector2 feet = FootingOf(rival);
            float   time = SecondsTo(new Vector2(s.Position.x, s.FeetY), feet);
            if (time >= best) continue;
            best        = time;
            _quarry     = rival;
            _quarryFeet = feet;
        }
    }

    /// <summary>
    /// The floor under a rival. In the air, where it is coming down: someone
    /// who never stops jumping is still somewhere. A good level reads the
    /// direction too.
    /// </summary>
    private Vector2 FootingOf(PlayerController rival)
    {
        Vector2 at   = rival.transform.position;
        float   feet = at.y + _capsule.offset.y - ChickenHeight * 0.5f;
        float   x    = rival.IsGrounded ? at.x : at.x + Mathf.Clamp(rival.Velocity.x * 0.25f, -1.6f, 1.6f) * Settings.itemSkill;

        if (CpuTerrain.FloorBelow(x, feet + 0.3f, out float y)) return new Vector2(x, y);
        if (CpuTerrain.FloorBelow(at.x, feet + 0.3f, out y))    return new Vector2(at.x, y);
        return new Vector2(at.x, feet);
    }

    /// <summary>A guess at how long it takes to get within a kick of there. It only has to rank places.</summary>
    private float SecondsTo(Vector2 from, Vector2 to)
    {
        float dx = Mathf.Max(0f, Mathf.Abs(to.x - from.x) - KickStand);
        float dy = to.y - from.y;
        return dx / Mathf.Max(1f, _model.RunSpeed) + (dy > MinStep ? dy * ClimbPerUnit : dy < -MinStep ? -dy * DropPerUnit : 0f);
    }

    /// <summary>
    /// What an option is worth on the hunt: the seconds it brings the rival
    /// closer, minus the ones it takes. Going straight for it is already worth
    /// more than anything else (<see cref="HotWorth"/>).
    /// </summary>
    private float HuntScore(in CpuSenses s, in Plan plan)
    {
        if (plan.Quarry == _quarry || plan.Route) return plan.Score;

        Vector2 here  = new Vector2(s.Position.x, s.FeetY);
        Vector2 there = plan.Kind switch
        {
            PlanKind.Hop or PlanKind.Walk            => new Vector2(plan.TargetX, plan.TargetY),
            PlanKind.Build when !plan.Dump           => new Vector2(plan.TargetX, plan.TargetY),
            _                                        => here,
        };
        float nearer = SecondsTo(here, _quarryFeet) - SecondsTo(there, _quarryFeet);
        return nearer * 3f - plan.Expected - (there == here ? 1.5f : 0f);
    }

    /// <summary>
    /// Straight at the rival on its own floor; on another one, beside it in one
    /// go; and if there is no such hop, whatever floor brings it closer.
    /// </summary>
    private void AddHuntOptions(in CpuSenses s)
    {
        float headroom = ChickenHeight + 0.05f;
        float dx = _quarryFeet.x - s.Position.x, dy = _quarryFeet.y - s.FeetY;
        float dist = Mathf.Abs(dx), dir = dx >= 0f ? 1f : -1f;
        float stand = dist > KickStand ? _quarryFeet.x - dir * KickStand : s.Position.x;

        if (Mathf.Abs(dy) < 1.1f && (dist <= 1.6f || CpuTerrain.Walkable(s.Position.x, stand, s.FeetY, headroom)))
        {
            float time = Mathf.Max(0f, dist - KickStand) / Mathf.Max(1f, _model.RunSpeed) + 0.35f;
            _options.Add(new Plan
            {
                Kind = PlanKind.Attack, Quarry = _quarry, Facing = dir, TakeoffX = stand, TargetX = _quarryFeet.x, TargetY = s.FeetY,
                Expected = Mathf.Max(time + 0.6f, _fuse), Score = HotWorth - time,
            });
            return;
        }

        for (int side = 0; side < 2 && dy < StretchRise; side++)
        {
            float tx = _quarryFeet.x + (side == 0 ? -dir : dir) * KickStand;
            if (tx < s.ViewLeft + 0.4f || tx > s.ViewRight - 0.4f || !CpuTerrain.Standable(tx, _quarryFeet.y, headroom)) continue;
            if (!FindWay(s, tx, _quarryFeet.y, headroom, out Plan hop)) continue;
            hop.Quarry = _quarry;
            hop.Score  = HotWorth - 1f - hop.Expected - TireRisk;
            _options.Add(hop);
            return;
        }
        AddHuntHops(s);
    }

    /// <summary>
    /// No hop leaves it beside the rival: the first step of the quickest way
    /// there, over the floors in view. Then it looks again from the next one.
    /// </summary>
    private void AddHuntHops(in CpuSenses s)
    {
        float headroom = ChickenHeight + 0.05f;
        CollectLedges(s, float.NegativeInfinity, float.PositiveInfinity, s.ViewBottom + HuntFloor, headroom, range: 40f);
        FindRoutes();

        Stop here = new Stop { MinX = s.Position.x, MaxX = s.Position.x, Y = s.FeetY };
        float run = Mathf.Max(1f, _model.RunSpeed);
        for (int i = 0; i < _stops.Count; i++)
        {
            Stop l = _stops[i];
            bool same = Mathf.Abs(l.Y - s.FeetY) < 0.3f && l.MinX - 0.6f < s.Position.x && l.MaxX + 0.6f > s.Position.x;
            if (same) { here.MinX = Mathf.Min(l.MinX, s.Position.x); here.MaxX = Mathf.Max(l.MaxX, s.Position.x); }
        }
        for (int i = 0; i < _stops.Count; i++)
        {
            Stop l = _stops[i];
            bool same = Mathf.Abs(l.Y - s.FeetY) < 0.3f && l.MinX - 0.6f < s.Position.x && l.MaxX + 0.6f > s.Position.x;
            l.First = float.PositiveInfinity;
            if (!same && !float.IsInfinity(l.Left) && HopBetween(here, l, l.GoX, float.PositiveInfinity, out float from, out float to, out float time))
            {
                float inset = Mathf.Min(0.4f, (l.MaxX - l.MinX) * 0.5f);
                l.LandX = Mathf.Clamp(to, l.MinX + inset, l.MaxX - inset);
                l.First = Mathf.Abs(from - s.Position.x) / run + time + Mathf.Abs(l.GoX - to) / run + l.Left + (GaveUpOn(l.LandX, l.Y) ? 2f : 0f);
            }
            _stops[i] = l;
        }
        _stops.Sort((a, b) => a.First.CompareTo(b.First));

        for (int i = 0; i < _stops.Count && i < MaxLedgesTried && SimBudgetLeft(); i++)
        {
            Stop l = _stops[i];
            if (float.IsInfinity(l.First)) break;
            if (!FindWay(s, l.LandX, l.Y, headroom, out Plan hop)) continue;
            hop.Route = true;
            hop.Score = 2f - l.First - TireRisk;
            _options.Add(hop);
            return;
        }
    }

    // ── The way there ────────────────────────────────────────────────────────

    /// <summary>A floor in view, seen from the rival: how long from it, and by which end it leaves.</summary>
    private struct Stop { public float MinX, MaxX, Y, Left, GoX, First, LandX; public bool Done; }
    private readonly List<Stop> _stops = new();

    /// <summary>
    /// Seconds from every floor in view to the rival (Dijkstra, from the rival
    /// back). Looking only at the next hop it went round in circles on three
    /// ledges, when the way was down to the ground and up the other side. The
    /// hops here are guesses; the one it takes is simulated as always.
    /// </summary>
    private void FindRoutes()
    {
        _stops.Clear();
        int goal = -1;
        foreach (Ledge l in _ledges)
        {
            if (goal < 0 && Mathf.Abs(l.Y - _quarryFeet.y) < 0.6f && _quarryFeet.x > l.MinX - 0.7f && _quarryFeet.x < l.MaxX + 0.7f) goal = _stops.Count;
            _stops.Add(new Stop { MinX = l.MinX, MaxX = l.MaxX, Y = l.Y, Left = float.PositiveInfinity });
        }
        // Somewhere a chicken does not quite fit standing: a floor of its own.
        if (goal < 0)
        {
            goal = _stops.Count;
            _stops.Add(new Stop { MinX = _quarryFeet.x, MaxX = _quarryFeet.x, Y = _quarryFeet.y, Left = float.PositiveInfinity });
        }
        Stop end = _stops[goal];
        end.Left = 0f;
        end.GoX  = _quarryFeet.x;
        _stops[goal] = end;

        float run = Mathf.Max(1f, _model.RunSpeed);
        while (true)
        {
            int next = -1;
            for (int i = 0; i < _stops.Count; i++)
                if (!_stops[i].Done && !float.IsInfinity(_stops[i].Left) && (next < 0 || _stops[i].Left < _stops[next].Left)) next = i;
            if (next < 0) return;

            Stop to = _stops[next];
            to.Done = true;
            _stops[next] = to;
            for (int i = 0; i < _stops.Count; i++)
            {
                Stop from = _stops[i];
                if (from.Done || !HopBetween(from, to, to.GoX, from.Left - to.Left, out float off, out float on, out float time)) continue;
                float left = to.Left + time + Mathf.Abs(to.GoX - on) / run;
                from.Left = left;
                from.GoX  = off;
                _stops[i] = from;
            }
        }
    }

    /// <summary>
    /// Could it hop from one floor to the other, roughly, and in how long?
    /// Leaves from as near to where it is going as its floor allows; over
    /// whatever stands in between, or under it. No use if getting to
    /// <paramref name="goX"/> takes <paramref name="limit"/> or more: that is
    /// checked first, looking for obstacles is what costs.
    /// </summary>
    private bool HopBetween(in Stop from, in Stop to, float goX, float limit, out float off, out float on, out float time)
    {
        off  = Mathf.Clamp(Mathf.Clamp(goX, to.MinX, to.MaxX), from.MinX, from.MaxX);
        on   = Mathf.Clamp(off, to.MinX, to.MaxX);
        time = float.PositiveInfinity;

        float dy = to.Y - from.Y;
        if (dy > StretchRise) return false;

        // Right over the other: it has to go round the edge of its own floor first.
        if (dy < -LedgeDrop && Mathf.Abs(on - off) < 0.6f)
        {
            float left = from.MinX - 0.9f, right = from.MaxX + 0.9f;
            bool  l = left >= to.MinX && left <= to.MaxX, r = right >= to.MinX && right <= to.MaxX;
            if (!l && !r) return false;
            on  = l && (!r || Mathf.Abs(left - goX) < Mathf.Abs(right - goX)) ? left : right;
            off = Mathf.Clamp(on, from.MinX, from.MaxX);
        }

        bool  drop = dy < -LedgeDrop && Mathf.Abs(on - off) < 1.5f;
        float air  = drop ? Mathf.Sqrt(2f * -dy / _model.FallGravity)
                          : _model.JumpSpeed / _model.Gravity + Mathf.Sqrt(2f * Mathf.Max(0.05f, _model.MaxRise - dy) / _model.FallGravity);
        float gap  = Mathf.Abs(on - off);
        if (gap > _model.RunSpeed * air * 0.9f) return false;

        time = Mathf.Max(air, gap / Mathf.Max(1f, _model.RunSpeed)) + 0.1f;
        if (time + Mathf.Abs(goX - on) / Mathf.Max(1f, _model.RunSpeed) >= limit) return false;

        if (gap > 1f)
        {
            float top = Mathf.Max(from.Y, to.Y) + ChickenHeight * 0.6f;
            if (!Clear(off, on, top) && !Clear(off, on, from.Y + _model.MaxRise + ChickenHeight * 0.4f)) return false;
        }
        return true;
    }

    private bool Clear(float fromX, float toX, float y)
    {
        float dir = Mathf.Sign(toX - fromX);
        return Physics2D.BoxCast(new Vector2(fromX + dir * 0.5f, y), new Vector2(0.1f, 0.8f), 0f, new Vector2(dir, 0f),
                                 CpuTerrain.SolidFilter, _hits, Mathf.Max(0.05f, Mathf.Abs(toX - fromX) - 0.9f)) == 0;
    }

    /// <summary>A way from its floor to that spot: off the edge if it is lower, else a jump.</summary>
    private bool FindWay(in CpuSenses s, float tx, float ty, float headroom, out Plan hop)
    {
        float dy = ty - s.FeetY;
        hop = new Plan { Kind = PlanKind.Hop, TargetX = tx, TargetY = ty };

        if (dy < -LedgeDrop && SimBudgetLeft()
            && SimulateJump(new Vector2(s.Position.x, s.FeetY), VelocityX, tx, ty, null, false, out float falling, drop: true))
        {
            hop.Drop     = true;
            hop.TakeoffX = s.Position.x;
            hop.Expected = falling;
            return true;
        }

        hop.Stretch = dy > _model.MaxRise - RiseMargin;
        if (!FindTakeoff(s, tx, ty, headroom, hop.Stretch, out float takeoff, out float flight)) return false;
        hop.TakeoffX = takeoff;
        hop.Expected = Mathf.Abs(takeoff - s.Position.x) / Mathf.Max(1f, _model.RunSpeed) + flight;
        return true;
    }

    /// <summary>
    /// The chase itself, on the rival's floor: run at it, kick when it is in
    /// reach, jump to meet it when it jumps over, off the edge after it. It
    /// does not give up because the rival is in the air for a moment.
    /// </summary>
    private void HuntMotor(in CpuSenses s, PlayerController rival)
    {
        Vector2 d   = _rivalAt - s.Position;
        float   dir = d.x >= 0f ? 1f : -1f;

        if (!s.Grounded)
        {
            if (!PassInAir(s)) _move = Mathf.Abs(d.x) > 0.5f ? dir : 0f;
            return;
        }

        Vector2 atHit = d + (_rivalSpeed - new Vector2(VelocityX, 0f)) * (KickTravel * Settings.itemSkill);
        if (InKickReach(atHit, dir))
        {
            _motorNote = "patea para pasar la papa";
            if (_controller.FacingSign != dir) { _move = dir; return; }
            if (Mathf.Abs(d.x) > 0.9f) _move = dir;
            if (Now >= _nextStrike && Now >= _passableAt) Strike();
            return;
        }

        bool over = d.y > 0.55f && Mathf.Abs(d.x) < 2.2f;
        if (over && rival.IsGrounded && Mathf.Abs(d.x) < 0.9f && rival.IsOnPlayer)
        {
            // Riding on its head, where no kick reaches: out from under.
            float headroom = ChickenHeight + 0.05f;
            _move      = Room(s, 1f, headroom) >= Room(s, -1f, headroom) ? 1f : -1f;
            _motorNote = "se quita de debajo";
            return;
        }
        if (over && d.y < 3.5f && _rivalSpeed.y > -5f && CanJumpNow && _jumpAt < 0f)
        {
            // Jumped over it: up to meet it, and the kick comes in the air.
            _move      = dir;
            _motorNote = "salta a por él";
            RequestJump(_model.MaxRise);
            return;
        }

        CpuTerrain.Refresh(s.ViewLeft, s.ViewRight, s.ViewBottom, s.ViewTop);
        Vector2 feet = FootingOf(rival);
        if (Mathf.Abs(feet.y - s.FeetY) > 1.1f) { Finish(); return; }   // on another floor by now: find the way

        // Right on top of it with nowhere to go but turn: let it come down in front.
        float to = feet.x - s.Position.x;
        if (Mathf.Abs(to) < 0.5f) { _move = 0f; _motorNote = "lo espera debajo"; return; }

        dir        = Mathf.Sign(to);
        _move      = dir;
        _motorNote = "persigue para pasar la papa";
        if (!CpuTerrain.FloorAt(s.Position.x + dir * 0.6f, s.FeetY, 0.3f, ChickenHeight + 0.05f))
        {
            if (!BoxFree(s.Position + new Vector2(dir * 0.6f, 0.1f), null) || Mathf.Abs(to) < 4.5f) RequestJump(_model.MaxRise);
            else { Finish(); return; }
        }
        CheckBlocked();
    }
}
