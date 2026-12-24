using UnityEngine;

/// <summary>
/// The CPU's own item (fase 2, dic 2026): the one waiting in its slot
/// (<see cref="PlayerItemSlot"/>), used with its own button. It does not
/// interrupt what it is doing: it keeps climbing and, a few times per second,
/// asks whether this is the moment. For the throwables that means playing the
/// throw forward — the common arc of <see cref="ThrowableItem"/> — and looking
/// at who or what it meets.
///
/// How well it picks the moment is the level's item skill: a low one spends
/// it as soon as it has it, without looking.
/// </summary>
public sealed partial class CpuBrain
{
    private const float ItemLookSeconds = 0.15f;
    private const float ItemPatience    = 6f;     // holding it longer than this, any harmless use will do: another egg may come
    private const float ThrowStep       = 0.04f;
    private const float ThrowSeconds    = 1.9f;
    private const float BlastSafe       = 3.3f;   // from its own bomb
    private const float TeleportSeconds = 1.6f;   // from the button to being able to kick someone at the other end
    private const float TeleportRise    = 2.5f;   // how far over the highest rival it appears (TeleportPickup.appearHeight)

    private HoldableItem _item;
    private float _itemSince, _nextItemLook;
    private float _aimTurnDir, _aimTurnUntil;

    private void ForgetItem()
    {
        _item = null;
        _aimTurnUntil = 0f;
    }

    private void TickItem(in CpuSenses s)
    {
        HoldableItem held = _controller.ItemSlot.Held;
        if (held == null) { _item = null; return; }

        if (held != _item)
        {
            // Just got it: a moment to see what it is.
            _item         = held;
            _itemSince    = Now;
            _nextItemLook = Now + Settings.reactionTime + Random.Range(0.2f, 0.8f);
        }

        // Turning round to throw: let go of what it was doing for a few ticks.
        if (Now < _aimTurnUntil)
        {
            _move = _aimTurnDir;
            if (_controller.FacingSign == _aimTurnDir) { _aimTurnUntil = 0f; UseItem("lanza su ítem"); }
            return;
        }

        if (Now < _nextItemLook) return;
        _nextItemLook = Now + ItemLookSeconds;

        // Careless: without looking. Not the teleport on top of everybody: it
        // would take it down, and nobody would do that (23 dic 2026).
        bool pointless = held is TeleportPickup && (s.Lead > -1f || _hot);
        if (!pointless && Random.value < (1f - Settings.itemSkill) * 0.12f) { UseItem("usa su ítem sin mirar"); return; }

        float holding = Now - _itemSince;
        switch (held)
        {
            case TeleportPickup:      if (WantsTeleport(s, holding)) UseItem("se teletransporta"); break;
            case PowPickup:           if (WantsPow(s, holding)) { _powMine = true; UseItem("usa el POW"); } break;
            case ThrowableItem throwable: AimThrow(s, throwable, holding); break;
        }
    }

    private void UseItem(string note)
    {
        _input.CpuPressUseItem();
        _motorNote = note;
        _item = null;
    }

    /// <summary>
    /// To the highest rival: the way out of the bottom, or of a fall that ends
    /// below the screen. With the potato, the way to someone to give it to,
    /// even if it means going down; until then it saves it for that.
    /// </summary>
    private bool WantsTeleport(in CpuSenses s, float held)
    {
        if (_hot && Settings.itemSkill >= 0.5f && !(s.Urgent && !_passNow))
            return _passNow && _fuse > TeleportSeconds && NearestRival(s.Position) > 2.5f;

        if (s.Lead > -1.5f) return false;            // nobody above to go to
        if (!s.Urgent && ArrivesInDanger()) return false;
        if (_inDanger || s.Lead < -4f) return true;
        if (s.Urgent && (StuckFor > 1f || !s.Grounded)) return true;
        return held > ItemPatience && s.Lead < -2f;
    }

    /// <summary>A bomb or an anvil it knows of, where the teleport would leave it.</summary>
    private bool ArrivesInDanger()
    {
        PlayerController highest = null;
        foreach (PlayerController other in PlayerController.Active)
            if (Fighting(other) && (highest == null || other.transform.position.y > highest.transform.position.y)) highest = other;
        if (highest == null) return false;
        Vector2 at = highest.transform.position;
        return InDanger(at) || InDanger(at + Vector2.up * TeleportRise);
    }

    /// <summary>It stuns whoever is on the ground, itself included, and the view keeps rising: from a good spot, with somebody down there.</summary>
    private bool WantsPow(in CpuSenses s, float held)
    {
        if (PowSequence.SecondsToBlast >= 0f || !s.Grounded || s.Urgent || _inDanger) return false;
        if (s.Rank == CpuRank.Ahead && held < ItemPatience) return s.HeightInView > 0.55f; // the others are the ones near the bottom
        return s.HeightInView > 0.4f || held > ItemPatience;
    }

    // ── Throwing ─────────────────────────────────────────────────────────────

    private struct Throw
    {
        public bool    HitsRival;
        public bool    Lands;       // it meets something solid inside the simulated time
        public Vector2 At;
    }

    private void AimThrow(in CpuSenses s, ThrowableItem item, float held)
    {
        if (s.Urgent && held < ItemPatience) return; // first things first

        float facing = _controller.FacingSign;
        if (GoodThrow(s, item, facing, held)) { UseItem("lanza su ítem"); return; }

        // Would it be good the other way? Only from the ground and with nothing delicate going on.
        bool free = s.Grounded && !_hopAirborne && _jumpAt < 0f && _active.Kind is PlanKind.None or PlanKind.Hop or PlanKind.Walk or PlanKind.Attack;
        if (!free || !GoodThrow(s, item, -facing, held)) return;
        _aimTurnDir   = -facing;
        _aimTurnUntil = Now + 0.15f;
    }

    private bool GoodThrow(in CpuSenses s, ThrowableItem item, float facing, float held)
    {
        Throw t = SimulateThrow(s, item, facing);
        bool impatient = held > ItemPatience;

        if (item is BombItem)
        {
            if (!t.Lands) return impatient && !t.HitsRival && held > ItemPatience * 2f;
            if (Vector2.Distance(t.At, s.Position) < BlastSafe) return false;
            return NearestRival(t.At) < 2.4f || impatient;
        }

        if (t.HitsRival) return true;
        if (!impatient) return false;

        // Moco turns the piece it hits into a trap and the tire stays where it lands: not in its own way.
        return !t.Lands || Vector2.Distance(t.At, s.Position) > 3f;
    }

    /// <summary>The arc it will really fly, from its hand: first rival on the way, first solid it meets.</summary>
    private Throw SimulateThrow(in CpuSenses s, ThrowableItem item, float facing)
    {
        Throw result = default;
        bool bounced = false;
        Vector2 hand  = _blocks.GetBlockSpawnPosition();
        float   size  = item is Tire ? CpuItems.TireRadius : 0.45f;
        // The hand holds it by its corner: the centre is half its size further out and up.
        Vector2 at    = new Vector2(s.Position.x + (Mathf.Abs(hand.x - s.Position.x) + size + 0.05f) * facing, hand.y + size + 0.05f);
        Vector2 speed = item.LaunchVelocity(facing);

        for (float time = 0f; time < ThrowSeconds; time += ThrowStep)
        {
            speed.y -= item.FlightGravity * ThrowStep;
            at      += speed * ThrowStep;

            if (!result.HitsRival)
                foreach (PlayerController rival in PlayerController.Active)
                {
                    if (!Fighting(rival) || rival.ImpulseImmune) continue;
                    // Where it will be by then, as far as its skill at leading a target goes.
                    Vector2 there = (Vector2)rival.transform.position;
                    there.x += rival.Velocity.x * time * 0.6f * Settings.itemSkill;
                    if (Mathf.Abs(there.x - at.x) < size + 0.35f && Mathf.Abs(there.y - at.y) < size + 0.9f) { result.HitsRival = true; break; }
                }

            if (Physics2D.OverlapBox(at, new Vector2(size, size) * 1.4f, 0f, CpuTerrain.SolidFilter, _overlaps) > 0)
            {
                // The side walls bounce it back; a piece, the floor or an egg stops it.
                result.Lands = true;
                break;
            }
            // A chicken it hits first stops the moco and the tire there.
            if (result.HitsRival && item is not BombItem) break;
            // A bomb bounces off it, often back to whoever threw it: follow it to where it stops.
            if (result.HitsRival && !bounced) { bounced = true; speed = new Vector2(-speed.x, Mathf.Abs(speed.y)); }
        }
        result.At = at;
        return result;
    }
}
