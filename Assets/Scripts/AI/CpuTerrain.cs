using UnityEngine;

/// <summary>
/// One picture of the terrain shared by every CPU (dic 2026). The screen is
/// cut into thin columns; each column lists the surfaces a chicken could stand
/// on (top of a piece, of the floor) and how much room it has above. Scanned
/// at most every <see cref="RefreshSeconds"/> by whichever CPU asks first, so
/// three CPUs cost the same as one, and they all reason over the same map.
///
/// Only solid, still things count: floor, side walls and placed pieces.
/// Chickens and pieces in someone's hand are left out (they move).
/// </summary>
public static class CpuTerrain
{
    public const float ColumnWidth = 0.25f;
    private const float RefreshSeconds = 0.1f;
    private const int   MaxSurfaces    = 8;
    private const int   MaxColumns     = 160;

    /// <summary>
    /// The scan is a thin sliver, not a line: a piece's blocks are 0.98 wide on
    /// a 1-unit grid, and a line falling exactly in that 0.02 crack read a
    /// bottomless gap in the middle of a solid piece. The CPU standing there
    /// saw no floor to either side and froze (dic 2026, vídeo del 21).
    /// </summary>
    private static readonly Vector2 Probe = new Vector2(0.08f, 0.02f);

    public struct Surface
    {
        public float Y;          // top of the solid
        public float Headroom;   // free height above it, up to the next solid
    }

    private static readonly Surface[] Surfaces = new Surface[MaxColumns * MaxSurfaces];
    private static readonly int[]     Counts   = new int[MaxColumns];
    private static readonly RaycastHit2D[] Hits = new RaycastHit2D[48]; // a full column of blocks, twice over at a crack

    private static float _left;
    private static int   _columns;
    private static float _refreshedAt = float.NegativeInfinity;
    private static ContactFilter2D _filter;
    private static bool  _filterReady;

    /// <summary>Floor, side walls and placed pieces: what a chicken collides with and stands on.</summary>
    public static ContactFilter2D SolidFilter
    {
        get
        {
            if (!_filterReady)
            {
                _filter = new ContactFilter2D { useTriggers = false };
                _filter.SetLayerMask(LayerMask.GetMask("Default", "Ground", "Block"));
                _filterReady = true;
            }
            return _filter;
        }
    }

    /// <summary>Something changed that a CPU is waiting on (its piece landed): scan again on the next ask.</summary>
    public static void Invalidate() => _refreshedAt = float.NegativeInfinity;

    /// <summary>Rescans the view if the last scan is older than a few ticks.</summary>
    public static void Refresh(float left, float right, float bottom, float top)
    {
        if (Time.fixedTime - _refreshedAt < RefreshSeconds && Time.fixedTime >= _refreshedAt) return;
        _refreshedAt = Time.fixedTime;

        _left    = Mathf.Floor(left / ColumnWidth) * ColumnWidth;
        _columns = Mathf.Min(MaxColumns, Mathf.CeilToInt((right - _left) / ColumnWidth) + 1);

        ContactFilter2D filter = SolidFilter;
        float fromY  = top + 2f;
        float length = fromY - (bottom - 3f);

        for (int c = 0; c < _columns; c++)
        {
            Counts[c] = 0;
            float x = _left + c * ColumnWidth;
            int n = Physics2D.BoxCast(new Vector2(x, fromY), Probe, 0f, Vector2.down, filter, Hits, length);
            SortByDistance(n);

            float ceiling = float.PositiveInfinity; // bottom of the solid above, if any
            for (int i = 0; i < n; i++)
            {
                Collider2D col = Hits[i].collider;
                if (col == null || IsFalling(col)) continue;

                // Started inside it (a wall, or a stack taller than the scan): only a ceiling.
                if (Hits[i].distance > 0.001f && Counts[c] < MaxSurfaces)
                {
                    float y = fromY - Hits[i].distance - Probe.y * 0.5f;
                    // The sliver touches both blocks of a crack: same surface, count it once.
                    bool twin = Counts[c] > 0 && Mathf.Abs(Surfaces[c * MaxSurfaces + Counts[c] - 1].Y - y) < 0.1f;
                    // Buried blocks have tops too, but nobody stands there: they would fill the list.
                    if (!twin && ceiling - y > 1f) Surfaces[c * MaxSurfaces + Counts[c]++] = new Surface { Y = y, Headroom = ceiling - y };
                }
                ceiling = Mathf.Min(ceiling, col.bounds.min.y);
            }
        }
    }

    /// <summary>A piece on its way down is no floor yet: jumping at it meant landing where it no longer was.</summary>
    private static bool IsFalling(Collider2D col)
    {
        Rigidbody2D body = col.attachedRigidbody;
        return body != null && body.linearVelocity.y < -0.5f;
    }

    private static void SortByDistance(int n)
    {
        for (int i = 1; i < n; i++)
        {
            RaycastHit2D hit = Hits[i];
            int j = i - 1;
            while (j >= 0 && Hits[j].distance > hit.distance) { Hits[j + 1] = Hits[j]; j--; }
            Hits[j + 1] = hit;
        }
    }

    public static int   Columns              => _columns;
    public static float ColumnX(int column)  => _left + column * ColumnWidth;
    public static int   ColumnOf(float x)    => Mathf.RoundToInt((x - _left) / ColumnWidth);
    public static int   SurfaceCount(int c)  => c >= 0 && c < _columns ? Counts[c] : 0;
    public static Surface GetSurface(int c, int i) => Surfaces[c * MaxSurfaces + i];

    /// <summary>A surface in this column within <paramref name="tolerance"/> of y with at least that much room above.</summary>
    public static bool FloorAt(float x, float y, float tolerance, float headroom)
    {
        int c = ColumnOf(x);
        int n = SurfaceCount(c);
        for (int i = 0; i < n; i++)
        {
            Surface s = GetSurface(c, i);
            if (Mathf.Abs(s.Y - y) <= tolerance && s.Headroom >= headroom) return true;
        }
        return false;
    }

    /// <summary>The highest surface in this column at or under <paramref name="y"/>.</summary>
    public static bool FloorBelow(float x, float y, out float floor)
    {
        floor = float.NegativeInfinity;
        int c = ColumnOf(x);
        int n = SurfaceCount(c);
        for (int i = 0; i < n; i++)
        {
            float top = GetSurface(c, i).Y;
            if (top <= y && top > floor) floor = top;
        }
        return !float.IsNegativeInfinity(floor);
    }

    /// <summary>A whole chicken fits standing at x on y: centre and both sides supported, room above.</summary>
    public static bool Standable(float x, float y, float headroom) =>
        FloorAt(x, y, 0.12f, headroom)
        && FloorAt(x - ColumnWidth, y, 0.15f, headroom)
        && FloorAt(x + ColumnWidth, y, 0.15f, headroom);

    /// <summary>
    /// Can walk from x0 to x1 on the floor at y: no gap, no step up, no wall.
    /// Small drops are not allowed either: the run must end at the same height.
    /// The starting column is not checked: a chicken on the edge of a ledge
    /// stands half over the gap.
    /// </summary>
    public static bool Walkable(float from, float to, float y, float headroom)
    {
        int a = ColumnOf(from), b = ColumnOf(to);
        int step = b > a ? 1 : -1;
        for (int c = a + step; c != b + step; c += step)
            if (!FloorAt(ColumnX(c), y, 0.15f, headroom)) return false;
        return true;
    }
}
