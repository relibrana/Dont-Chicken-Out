using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A piece covered in moco (GDD, nov 2026). The moco that hits a piece
/// covers it whole: every block gets its own coat of goo, all over it and not
/// only on top (Prototipo), and the piece becomes a trap. The
/// first chicken that touches it, kicking it included, gets stuck, and the
/// piece goes back to normal: each moco catches once. The moco also absorbs
/// that first kick (no damage, no push; KickCollider asks here first).
/// Apart from that the piece behaves as any other: it falls and is pushed.
///
/// Added at runtime to the BlockScript the moco hit; cleared when the piece
/// leaves play (break, pool, round reset).
/// </summary>
public sealed class MocoPiece : MonoBehaviour
{
    private readonly List<SpriteRenderer> _overlays = new();
    private Action<PlayerController> _stick;

    /// <summary>True while the piece is a trap waiting for its first chicken.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Covers every live block of the piece: <paramref name="frames"/> once, then on loop from <paramref name="loopFrom"/>.</summary>
    public void Apply(Sprite[] frames, float fps, int loopFrom, Action<PlayerController> stick)
    {
        Clear();
        _stick   = stick;
        IsActive = true;
        if (frames == null || frames.Length == 0) return;

        foreach (BlockDamageable block in GetComponentsInChildren<BlockDamageable>())
        {
            SpriteRenderer blockRenderer = block.GetComponentInChildren<SpriteRenderer>();
            if (blockRenderer == null || !blockRenderer.enabled) continue; // a block already gone

            // Drawn at world size around the block's centre, upright however the piece is turned or flipped.
            Vector3 centre = block.TryGetComponent(out Collider2D box) ? box.bounds.center : blockRenderer.bounds.center;
            SpriteRenderer sr = SpriteFlipbook.SpawnSprite("Moco", frames[0], centre, 1f,
                                                           blockRenderer.sortingLayerID, blockRenderer.sortingOrder + 5);
            sr.transform.SetParent(block.transform, true);

            SpriteFlipbook.Play(sr, frames, fps, loopFrom);
            _overlays.Add(sr);
        }
    }

    /// <summary>
    /// Sticks <paramref name="chicken"/> and turns the piece back to normal. False
    /// (nothing happens) if it is not a trap any more or the chicken cannot be caught.
    /// </summary>
    public bool Catch(PlayerController chicken)
    {
        if (!IsActive || !MocoStuckState.CanCatch(chicken)) return false;

        Action<PlayerController> stick = _stick;
        Clear();
        stick?.Invoke(chicken);
        return true;
    }

    // Collisions of any block reach the piece root (it carries the Rigidbody2D).
    private void OnCollisionEnter2D(Collision2D collision) => TryCatch(collision);
    private void OnCollisionStay2D(Collision2D collision)  => TryCatch(collision);

    private void TryCatch(Collision2D collision)
    {
        if (!IsActive || collision.rigidbody == null) return;
        if (collision.rigidbody.TryGetComponent(out PlayerController chicken))
            Catch(chicken);
    }

    public void Clear()
    {
        IsActive = false;
        _stick   = null;
        foreach (SpriteRenderer sr in _overlays)
            if (sr != null) Destroy(sr.gameObject);
        _overlays.Clear();
    }

    private void OnDisable() => Clear();
}
