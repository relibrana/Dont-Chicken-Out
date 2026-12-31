using System.Collections.Generic;
using UnityEngine;

public class PoolingManager : MonoBehaviour
{

    public BlocksValuesSO blocksSO;
    // Piece weights per third of the view (GDD, asignación de pieza, nov 2026):
    // bottom = easy (T and I to climb, never a Dot), top = hard (mostly Dots,
    // never an I). The field names are older than the thirds.
    [SerializeField, Tooltip("Tercio inferior de la cámara.")] private BlocksPoolSO easyBlocks;
    [SerializeField, Tooltip("Tercio medio de la cámara.")]    private BlocksPoolSO mediumBlocks;
    [SerializeField, Tooltip("Tercio superior de la cámara.")] private BlocksPoolSO hardBlocks;
    [Tooltip("Pesos de aparición de cada ítem al romper una cápsula (palanca de Distribución). Si está vacío, la cápsula usa el azar uniforme sobre pooledItems.")]
    public ItemsPoolSO itemsPool;
    public List<PooledObject> pooledBlocks = new List<PooledObject>();
    public List<PooledObject> pooledItems = new List<PooledObject>();
    public PooledObject itemCapsule;
    [HideInInspector] public List<GameObject> blockList = new List<GameObject>();
    [HideInInspector] public List<GameObject> itemList = new List<GameObject>();
    [HideInInspector] public List<GameObject> capsuleList = new List<GameObject>();
    private GameObject capsuleParent;

    private void Awake()
	{
		Initialize();
    }
    private void Initialize()
    {
        // Create a parent for each object type
        foreach (PooledObject obj in pooledBlocks)
        {
            InitializePoolObjects(obj, blockList, true);
        }
        foreach (PooledObject item in pooledItems)
        {
            InitializePoolObjects(item, itemList);   
        }
        InitializePoolObject(itemCapsule, capsuleList);
    }

    /// <summary>
    /// Applies the shared block physics values.
    /// Gravity is scaled by the current progression phase, so a block falls at
    /// the speed of the phase it was handed out in. Blocks already placed in
    /// the world keep the gravity they were spawned with — changing it under a
    /// settled tower would jolt the whole level.
    /// </summary>
    private void SetBlock(GameObject obj)
    {
        if (obj.TryGetComponent(out Rigidbody2D rb))
        {
            rb.mass = blocksSO.mass;
            rb.linearDamping = blocksSO.linearDamping;
            rb.gravityScale = blocksSO.gravityScale * ProgressionManager.Get(ProgressionVar.BlockFall);
        }

    }
    
    public void ResetPool()
    {
        foreach (GameObject parent in blockList)
        {
            foreach (Transform blockGroup in parent.transform)
            {
                if(blockGroup.gameObject.activeSelf)
                {
                    blockGroup.gameObject.SetActive(false);
                    ResetSingleBlocks(blockGroup.gameObject);
                }
            }
        }
        
        foreach (GameObject parent in itemList)
        {
            foreach (Transform item in parent.transform)
            {
                if(item.gameObject.activeSelf)
                {
                    item.gameObject.SetActive(false);
                }
            }
        }

        foreach (GameObject capsule in capsuleList)
        {
            if (capsule != null) capsule.SetActive(false);
        }

        MocoPatch.ClearAll();
    }

    public void ResetSingleBlocks(GameObject parent)
    {
        if (parent == null) return;

        Transform parentTransform = parent.transform;

        for (int i = 0; i < parentTransform.childCount; i++)
        {
            Transform child = parentTransform.GetChild(i);
            GameObject block = child.gameObject;

            if (!block.CompareTag("Block"))
                continue;

            if (!block.activeSelf)
                block.SetActive(true);
        }
    }


    /// <param name="viewThird">Third of the view the player is in: 0 bottom, 1 middle, 2 top (GameplayCamera.ViewThird).</param>
    public GameObject GetPooledBlock(Vector3 _spawnPosition, int viewThird)
    {
        BlocksPoolSO blocksPool = viewThird >= 2 ? hardBlocks : viewThird <= 0 ? easyBlocks : mediumBlocks;
        
        float totalPercentage = 0;

        foreach(BlockData block in blocksPool.blocks) totalPercentage += block.chance;

        float randomValue = Random.Range(0, totalPercentage);
        float processedWeight = 0;

        GameObject blockPrefab = null;

        foreach(BlockData block in blocksPool.blocks)
        {
            processedWeight += block.chance;
            if(randomValue <= processedWeight)
            {
                blockPrefab = block.prefab;
                break;
            }
        }

        if(blockPrefab == null) blockPrefab = blocksPool.blocks[0].prefab;

        
		GameObject pObject = null;

        foreach (GameObject parent in blockList)
        {
            if(parent.name == blockPrefab.ToString())
            {
                foreach (Transform child in parent.transform)
                {
                    if(!child.gameObject.activeSelf)
                    {
                        pObject = child.gameObject;
                        break;
                    }
                }

                if(pObject == null)
                {
                    Debug.Log ($"{blockPrefab.name}'s Pool is full, spawn new one");
                    pObject = Instantiate(blockPrefab, parent.transform);
                    SetBlock(pObject);
                }
                break;
            }
        }

        // A piece in a pool SO but not pre-pooled in the scene: give it a parent
        // on the fly instead of a null ref mid-round (same as GetPooledItem).
        if (pObject == null)
        {
            var parent = new GameObject(blockPrefab.ToString());
            parent.transform.SetParent(transform, false);
            blockList.Add(parent);
            pObject = Instantiate(blockPrefab, parent.transform);
        }

		pObject.SetActive(false);
		pObject.SetActive(true);
		pObject.transform.position = _spawnPosition;
		pObject.transform.localScale = Vector3.one;
		pObject.transform.SetSiblingIndex(pObject.transform.parent.childCount);

        // Re-applied on every hand-out so the block picks up the current phase.
        SetBlock(pObject);

        ResetSingleBlocks(pObject);

        return pObject;
    }
    public GameObject GetPooledItem(int _objIndex, Vector3 _spawnPosition)
	{
		GameObject pObject = itemList[_objIndex].transform.GetChild(0).gameObject;

		if (pObject.activeSelf)
		{
			Debug.Log ("All instances are busy, spawn new one");
			pObject = Instantiate(pooledItems[_objIndex].pooledObjPrefab, itemList[_objIndex].transform);
		}

		pObject.SetActive(false);
		pObject.SetActive(true);
		pObject.transform.position = _spawnPosition;
		pObject.transform.localScale = Vector3.one;
		pObject.transform.SetSiblingIndex(pObject.transform.parent.childCount);
        return pObject;
    }
    
    /// <summary>
    /// Prefab-based variant used by the weighted item pool (ItemsPoolSO).
    /// If the prefab has no pre-initialized pool parent, one is created on the
    /// fly so a pool/SO wiring mismatch never null-refs mid-round.
    /// </summary>
    public GameObject GetPooledItem(GameObject itemPrefab, Vector3 _spawnPosition)
    {
        GameObject parentObj = null;

        foreach (GameObject parent in itemList)
        {
            if (parent.name == itemPrefab.ToString())
            {
                parentObj = parent;
                break;
            }
        }

        if (parentObj == null)
        {
            parentObj = new GameObject(itemPrefab.ToString());
            parentObj.transform.parent = transform;
            itemList.Add(parentObj);
        }

        GameObject pObject = null;

        foreach (Transform child in parentObj.transform)
        {
            if (!child.gameObject.activeSelf)
            {
                pObject = child.gameObject;
                break;
            }
        }

        if (pObject == null)
        {
            Debug.Log($"{itemPrefab.name}'s pool is full, spawn new one");
            pObject = Instantiate(itemPrefab, parentObj.transform);
        }

        pObject.SetActive(false);
        pObject.SetActive(true);
        pObject.transform.position = _spawnPosition;
        pObject.transform.localScale = Vector3.one;
        pObject.transform.SetSiblingIndex(pObject.transform.parent.childCount);
        return pObject;
    }

    public GameObject GetCapsule()
	{
		GameObject pObject = null;

		// Antes esto miraba SIEMPRE capsuleList[0] y, si estaba ocupada,
		// instanciaba una nueva sin registrarla. Esas cápsulas quedaban fuera
		// de capsuleList, así que ResetPool no las apagaba y los huevos de una
		// ronda seguían en pantalla en la siguiente.
		foreach (GameObject capsule in capsuleList)
		{
			if (capsule != null && !capsule.activeSelf)
			{
				pObject = capsule;
				break;
			}
		}

		if (pObject == null)
		{
			Debug.Log ("All instances are busy, spawn new one");
			pObject = Instantiate(itemCapsule.pooledObjPrefab, capsuleParent.transform);
			capsuleList.Add(pObject);
		}

		pObject.SetActive(false);
		pObject.SetActive(true);
		pObject.transform.localScale = Vector3.one;
		pObject.transform.SetSiblingIndex(pObject.transform.parent.childCount);
        return pObject;
    }
    
    private void InitializePoolObject(PooledObject _pooledObject, List<GameObject> _list)
	{
        capsuleParent = new GameObject();
        capsuleParent.name = _pooledObject.pooledObjPrefab.ToString();
        capsuleParent.transform.parent = transform;
        // Spawn the gameObject clones inside the parent
        for (int i = 0; i < _pooledObject.ammountToPool; i++)
		{
            GameObject spawnedObject = Instantiate(_pooledObject.pooledObjPrefab);
            spawnedObject.transform.parent = capsuleParent.transform;
            spawnedObject.SetActive(false);
            _list.Add(spawnedObject);
        }
    }
    private void InitializePoolObjects(PooledObject _pooledObject, List<GameObject> _list, bool isBlock = false)
	{
        GameObject pooledObjectsParent = new GameObject();
        pooledObjectsParent.name = _pooledObject.pooledObjPrefab.ToString();
        pooledObjectsParent.transform.parent = transform;
        _list.Add(pooledObjectsParent);
        // Spawn the gameObject clones inside the parent
        for (int i = 0; i < _pooledObject.ammountToPool; i++)
		{
            GameObject spawnedObject = Instantiate(_pooledObject.pooledObjPrefab);
            spawnedObject.transform.parent = pooledObjectsParent.transform;

            if(isBlock) SetBlock(spawnedObject);

            spawnedObject.SetActive(false);
        }
    }

}

[System.Serializable]
public struct PooledObject
{
    [Tooltip("Ammount of individual objects that will be spawned")]
    public int ammountToPool;
    [Tooltip("The particle system made into a prefab")]
    public GameObject pooledObjPrefab;
}
