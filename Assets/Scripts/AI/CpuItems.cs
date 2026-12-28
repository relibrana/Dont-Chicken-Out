using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What is loose in the level besides pieces: eggs to break and things to keep
/// away from (dic 2026). Like <see cref="CpuTerrain"/>, one picture shared by
/// every CPU, refreshed a few times per second by whichever asks first. Read
/// from the pools, which already know every item in play: no scene search and
/// no item needs to know that CPUs exist.
///
/// Only what is on screen for everyone. Whether a given CPU notices a danger,
/// and how fast, is up to its level (<see cref="CpuBrain"/>).
/// </summary>
public static class CpuItems
{
    private const float RefreshSeconds = 0.1f;

    public struct Egg
    {
        public ItemCapsule Capsule;
        public Vector2     At;      // centre, now
        public float       FloorY;  // what it stands on, or will land on
    }

    public enum DangerKind
    {
        Blast,   // a bomb, or someone's hot potato, about to go off: get out of its reach
        Column,  // the anvil's lane: get out from under it
        Goo,     // a mucous piece: do not touch it
        Kick,    // a rival charging a super kick: half a bar stuns, a full one kills
    }

    public struct Danger
    {
        public DangerKind       Kind;
        public Object           Source;
        public PlayerController Owner;  // who threw it: it always knows
        public Rect             Area;   // where a chicken's centre is not safe

        public readonly bool Covers(Vector2 centre) => Depth(centre) > 0f;

        /// <summary>0 outside; up to 1 at its very middle. When there is no way out, less deep is better.</summary>
        public readonly float Depth(Vector2 centre)
        {
            if (!Area.Contains(centre)) return 0f;
            if (Kind == DangerKind.Goo) return 1f;

            Vector2 off = centre - Area.center;
            if (Kind is DangerKind.Column or DangerKind.Kick) return 1f - Mathf.Abs(off.x) / (Area.width * 0.5f);

            // The blast is a circle and has to touch the body, not its centre.
            float x = Mathf.Max(0f, Mathf.Abs(off.x) - 0.4f), y = Mathf.Max(0f, Mathf.Abs(off.y) - 1f);
            return Mathf.Max(0f, 1f - Mathf.Sqrt(x * x + y * y) / BlastRadius);
        }

        /// <summary>Worth running from. Goo only matters when choosing where to go.</summary>
        public readonly bool MustFlee => Kind != DangerKind.Goo;
    }

    public static readonly List<Egg>     Eggs    = new();
    public static readonly List<Danger>  Dangers = new();
    public static readonly List<Vector2> Tires   = new();   // centres: they bounce whoever touches them

    public const float TireRadius = 0.95f;

    // How far from the source a chicken's centre has to be, with a little margin.
    private const float BlastRadius   = 2.25f;  // the bomb's 2 (the potato's too), with a little margin
    private const float BlastReach    = 3.3f;   // box around it that holds any chicken it could touch
    private const float AnvilHalfLane = 1.15f;
    private const float BarSeen       = 0.6f;   // past half, on its way to the red one: anyone would step back by now
    private const float KickHalfWidth = 3.4f;   // its reach (1.7) and as much again, to either side: it runs and turns in no time
    private const float KickBelow     = 1.7f;   // it hits those standing a bit lower…
    private const float KickAbove     = 0.9f;   // …hardly those higher up: one hop is enough
    private const float PotatoSeconds = 1.8f;   // fuse left when whoever carries it is worth running from: its blast kills those around

    private static float _refreshedAt = float.NegativeInfinity;
    private static readonly RaycastHit2D[] Hits = new RaycastHit2D[8];

    public static void Invalidate() => _refreshedAt = float.NegativeInfinity;

    public static void Refresh()
    {
        if (Time.fixedTime - _refreshedAt < RefreshSeconds && Time.fixedTime >= _refreshedAt) return;
        _refreshedAt = Time.fixedTime;

        Eggs.Clear();
        Dangers.Clear();
        Tires.Clear();

        PoolingManager pool = GameManager.instance != null ? GameManager.instance.poolManager : null;
        if (pool == null) return;

        foreach (GameObject capsule in pool.capsuleList)
            if (capsule != null && capsule.activeInHierarchy) AddEgg(capsule);

        foreach (GameObject parent in pool.itemList)
        {
            if (parent == null) continue;
            Transform items = parent.transform;
            for (int i = 0; i < items.childCount; i++)
            {
                GameObject item = items.GetChild(i).gameObject;
                if (item.activeSelf) AddItem(item);
            }
        }

        foreach (PlayerController chicken in PlayerController.Active)
        {
            if (!chicken.IsAlive || !chicken.TryGetComponent(out SuperKickState super) || !super.IsActive || super.ChargeT < BarSeen) continue;
            Vector2 at = chicken.transform.position;
            Dangers.Add(new Danger
            {
                Kind = DangerKind.Kick, Source = super, Owner = chicken,
                Area = new Rect(at.x - KickHalfWidth, at.y - KickBelow, KickHalfWidth * 2f, KickBelow + KickAbove),
            });
        }

        foreach (PlayerController chicken in PlayerController.Active)
        {
            if (!chicken.IsAlive || !chicken.TryGetComponent(out HotPotatoState potato) || !potato.IsActive || potato.FuseRemaining > PotatoSeconds) continue;
            AddBlast(potato, chicken, chicken.transform.position);
        }

        foreach (GameObject parent in pool.blockList)
        {
            if (parent == null) continue;
            Transform pieces = parent.transform;
            for (int i = 0; i < pieces.childCount; i++)
            {
                GameObject piece = pieces.GetChild(i).gameObject;
                if (piece.activeSelf && piece.TryGetComponent(out MocoPiece moco) && moco.IsActive) AddGoo(piece, moco);
            }
        }
    }

    private static void AddEgg(GameObject capsule)
    {
        if (!capsule.TryGetComponent(out ItemCapsule egg) || !capsule.TryGetComponent(out Collider2D shell)) return;

        Bounds box = shell.bounds;
        float bottom = box.min.y;
        // From just under it: the egg is a solid itself.
        int n = Physics2D.BoxCast(new Vector2(box.center.x, bottom - 0.08f), new Vector2(box.size.x - 0.04f, 0.04f), 0f,
                                  Vector2.down, CpuTerrain.SolidFilter, Hits, 25f);
        float floor = float.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            if (Hits[i].collider == null || Hits[i].collider == shell) continue;
            floor = Mathf.Max(floor, bottom - 0.1f - Hits[i].distance);
        }
        if (float.IsNegativeInfinity(floor)) return; // falling into the void: gone

        // Resting (the cast starts inside its floor): it stands where it is.
        if (bottom - floor < 0.15f) floor = bottom;
        Eggs.Add(new Egg { Capsule = egg, At = box.center, FloorY = floor });
    }

    private static void AddItem(GameObject item)
    {
        if (item.TryGetComponent(out Tire tire))
        {
            if (tire.InPlay) Tires.Add(Centre(tire));
        }
        else if (item.TryGetComponent(out BombItem bomb))
        {
            if (!bomb.InPlay) return;
            AddBlast(bomb, bomb.Owner, Centre(bomb));
        }
        else if (item.TryGetComponent(out AnvilFall anvil))
        {
            // From the anvil down: once it has gone past, its lane is clear.
            Vector2 at = item.transform.position;
            Dangers.Add(new Danger
            {
                Kind = DangerKind.Column, Source = anvil,
                Area = new Rect(at.x - AnvilHalfLane, at.y - 40f, AnvilHalfLane * 2f, 40.5f),
            });
        }
    }

    private static void AddBlast(Object source, PlayerController owner, Vector2 at) => Dangers.Add(new Danger
    {
        Kind = DangerKind.Blast, Source = source, Owner = owner,
        Area = new Rect(at.x - BlastReach, at.y - BlastReach, BlastReach * 2f, BlastReach * 2f),
    });

    /// <summary>An item's root is its corner, as with the pieces: where it really is, its collider knows.</summary>
    private static Vector2 Centre(HoldableItem item)
    {
        foreach (Collider2D col in item.GetColliders())
            if (col != null) return col.bounds.center;
        return item.transform.position;
    }

    private static void AddGoo(GameObject piece, MocoPiece moco)
    {
        if (!piece.TryGetComponent(out BlockScript block)) return;

        Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity), max = -min;
        foreach (Collider2D col in block.GetColliders())
        {
            if (col == null || !col.enabled) continue;
            Bounds b = col.bounds;
            min = new Vector2(Mathf.Min(min.x, b.min.x), Mathf.Min(min.y, b.min.y));
            max = new Vector2(Mathf.Max(max.x, b.max.x), Mathf.Max(max.y, b.max.y));
        }
        if (min.x > max.x) return;

        // Half a chicken around it: standing on it or against it is touching it.
        min -= new Vector2(0.5f, 1.05f);
        max += new Vector2(0.5f, 1.15f);
        Dangers.Add(new Danger { Kind = DangerKind.Goo, Source = moco, Area = new Rect(min, max - min) });
    }
}
