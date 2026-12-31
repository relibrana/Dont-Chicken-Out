using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Prototipo: la mancha que deja el moco al chocar con una pared o con el suelo. Mide un bloque y es una trampa como la
/// pieza con moco: atrapa al primer pollito que la toque y desaparece. No tiene collider, para no estorbar al colocar piezas.
/// </summary>
public sealed class MocoPatch : MonoBehaviour
{
    private const float Length = 1f, Thickness = 0.3f; // a lo largo de la superficie (un bloque) y lo que sobresale

    private static readonly List<MocoPatch> _active = new();
    public static IReadOnlyList<MocoPatch> Active => _active;

    /// <summary>Where touching it gets a chicken stuck.</summary>
    public Rect Area { get; private set; }

    private static readonly List<Collider2D> Touching = new();
    private static ContactFilter2D _players;
    private Action<PlayerController> _stick;

    /// <summary><paramref name="normal"/>: which way the surface faces. The frames are drawn on the floor and on a left wall.</summary>
    public static void Spawn(Vector2 point, Vector2 normal, Sprite[] floorFrames, Sprite[] wallFrames, float fps, int loopFrom,
                             int sortingLayerId, int sortingOrder, Action<PlayerController> stick)
    {
        bool wall = Mathf.Abs(normal.x) > Mathf.Abs(normal.y);
        Sprite[] frames = wall ? wallFrames : floorFrames;
        if (frames == null || frames.Length == 0) return;

        SpriteRenderer sr = SpriteFlipbook.SpawnSprite("MocoPatch", frames[0], point, 1f, sortingLayerId, sortingOrder);
        sr.flipX = wall && normal.x < 0f;
        SpriteFlipbook.Play(sr, frames, fps, loopFrom);

        Vector2 size   = wall ? new Vector2(Thickness, Length) : new Vector2(Length, Thickness);
        Vector2 centre = point + (wall ? new Vector2(Mathf.Sign(normal.x), 0f) : Vector2.up) * (Thickness * 0.5f);
        var patch = sr.gameObject.AddComponent<MocoPatch>();
        patch.Area   = new Rect(centre - size * 0.5f, size);
        patch._stick = stick;
    }

    /// <summary>Round reset: none is left for the next one.</summary>
    public static void ClearAll()
    {
        foreach (MocoPatch patch in _active.ToArray()) Destroy(patch.gameObject);
    }

    private void Awake()     => _players.SetLayerMask(LayerMask.GetMask("Player"));
    private void OnEnable()  => _active.Add(this);
    private void OnDisable() => _active.Remove(this);

    private void FixedUpdate()
    {
        if (Area.yMax < GameplayCamera.BottomY(float.NegativeInfinity) - 1f) { Destroy(gameObject); return; }

        Physics2D.OverlapBox(Area.center, Area.size, 0f, _players, Touching);
        foreach (Collider2D col in Touching)
        {
            if (col.attachedRigidbody == null || !col.attachedRigidbody.TryGetComponent(out PlayerController chicken)) continue;
            if (!MocoStuckState.CanCatch(chicken)) continue;
            _stick?.Invoke(chicken);
            enabled = false; // Destroy espera al final del cuadro: que no atrape a otro
            Destroy(gameObject);
            return;
        }
    }
}
