using System.Collections.Generic;
using UnityEngine;

public class HoldableItem : MonoBehaviour
{
    protected bool holding;
	[SerializeField] Color holdColor = new Color (1f, 1f, 1f, 0.25f);
	[SerializeField] Color overlappingColor = new Color (1f, 0, 0, 0.25f);
	[SerializeField] protected List<Collider2D> colliders = new();
    [SerializeField] protected Rigidbody2D rb2d;
	[SerializeField] protected LayerMask startLayer;
	[SerializeField] protected LayerMask placedLayer;
	// Prototipo (colocar siempre): cuadros que chocan ahora mismo; solo esos salen en rojo y no se ponen.
	public readonly List<Collider2D> blockedCells = new();
    public List<SpriteRenderer> spriteRenderers = new();

	[Tooltip("Icono sobre la cabeza mientras el ítem espera en el hueco (PlayerItemSlot). Vacío = el sprite del propio ítem.")]
	[SerializeField] private Sprite icon;

	/// <summary>What the item looks like over its carrier's head.</summary>
	// El sprite se recuerda la primera vez: un ítem reciclado del pool (la bomba) vuelve con
	// el último frame de su animación (la explosión) y el icono saldría mal.
	public Sprite Icon => icon != null ? icon : _firstSprite != null ? _firstSprite
		: _firstSprite = spriteRenderers.Count > 0 && spriteRenderers[0] != null ? spriteRenderers[0].sprite : null;
	private Sprite _firstSprite;

	/// <summary>Player currently holding (or who last held) this item. Set by PlayerBlockHandler.</summary>
	public PlayerController Owner { get; private set; }

	/// <summary>
	/// True for items that launch on the place input instead of being placed
	/// (throwables). Skips the grounded/overlap placement checks.
	/// </summary>
	public virtual bool BypassPlacementChecks => false;

	public void SetOwner(PlayerController owner) => Owner = owner;

	protected virtual void OnDisable()
	{
		foreach (Collider2D col in colliders)
		{
			col.isTrigger = true;
			col.gameObject.layer = (int)Mathf.Log(startLayer.value, 2);;
		}
	}
	
	// Interpolation (smooth drawing between physics ticks) only while the body
	// simulates on its own. In hand it is placed every frame from the holder's
	// already-interpolated Transform, and interpolation would overwrite that.
	public void StartHold ()
	{
		holding = true;
		rb2d.bodyType = RigidbodyType2D.Kinematic;
		rb2d.interpolation = RigidbodyInterpolation2D.None;

		SetColor(holdColor);

		foreach (Collider2D col in colliders)
		{
			col.isTrigger = true;
			col.gameObject.layer = (int)Mathf.Log(startLayer.value, 2);
		}
	}
	public virtual void PlaceHoldable ()
	{
		foreach (Collider2D col in colliders)
		{
			col.isTrigger = false;
			col.gameObject.layer = (int)Mathf.Log(placedLayer.value, 2);
		}
		gameObject.layer = (int)Mathf.Log(placedLayer.value, 2);
		holding = false;
		rb2d.bodyType = RigidbodyType2D.Dynamic;
		rb2d.interpolation = RigidbodyInterpolation2D.Interpolate;
		AnimateAppear();
		OnPlaceSfx();
	}

	public List<Collider2D> GetColliders() => colliders;
	public Rigidbody2D Body => rb2d;

	/// <summary>
	/// Called at the end of PlaceHoldable to play the placement sound.
	/// Override in subclasses to customise or suppress the default behaviour.
	/// </summary>
	protected virtual void OnPlaceSfx()
	{
		SimEvents.Raise(SimEvent.HoldablePlaced, transform.position, this);
	}


	// Subclasses that need their own Update override this and call base.Update().
	protected virtual void Update ()
	{
		if (holding)
		{
			SetColor(holdColor);
			foreach (Collider2D cell in blockedCells)
			{
				SpriteRenderer sprite = cell.GetComponentInChildren<SpriteRenderer>();
				if (sprite != null) sprite.color = overlappingColor;
			}
		}
	}


    public void SetColor(Color color)
    {
        foreach (SpriteRenderer sr in spriteRenderers)
        {
            sr.color = color;
        }
    }


	public virtual void AnimateAppear()
	{
		Color newColor = holdColor;
		newColor.a = 1;
		foreach (SpriteRenderer rend in spriteRenderers)
		{
			rend.color = newColor;
		}
	}
}