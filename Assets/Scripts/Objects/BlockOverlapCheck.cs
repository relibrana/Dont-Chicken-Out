using System;
using UnityEngine;

public class BlockOverlapCheck : MonoBehaviour
{
    private const float BLOCK_INNER_AREA_RATIO = .95f;

    [SerializeField] private LayerMask layersToDetect;
    private BoxCollider2D _boxCollider2D;
    private SpriteRenderer _spriteRenderer;

    private void Awake()
    {
        _boxCollider2D = GetComponent<BoxCollider2D>();
        _spriteRenderer = gameObject.GetComponentInChildren<SpriteRenderer>();
    }

    public bool OverlapCheck(Action onOverlap = null)
    {
        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(layersToDetect);
        filter.useTriggers = false;

        Collider2D[] overlapColliders = Physics2D.OverlapBoxAll(_boxCollider2D.bounds.center, _boxCollider2D.bounds.size * BLOCK_INNER_AREA_RATIO, 0f, layersToDetect);
        foreach(Collider2D collider in overlapColliders)
        {
            if(collider != _boxCollider2D && !collider.isTrigger)
            {
                if (onOverlap != null && Application.isEditor)
                    Debug.Log($"[Solape] {name} escondido: dentro de '{collider.name}' (capa {LayerMask.LayerToName(collider.gameObject.layer)})", this);
                onOverlap?.Invoke();
                return true;
            }
        }
        return false;
    }
    
    public void DisableBlock()
    {
        // Un sub-bloque escondido tiene que contar como muerto para el
        // BlockScript padre. Si no, queda vivo e inalcanzable (sin collider
        // nadie puede dañarlo) y la pieza no vuelve al pool aunque
        // rompas todo lo visible.
        if (TryGetComponent(out BlockDamageable damageable))
        {
            damageable.RemoveFromPlay();
            return;
        }

        _boxCollider2D.enabled = false;
        _spriteRenderer.enabled = false;
    }
}
