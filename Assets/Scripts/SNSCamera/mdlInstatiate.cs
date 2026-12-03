using System.Collections;
using UnityEngine;

public class mdlInstatiate : MonoBehaviour
{
    [Tooltip("Enable to spawn the prefab repeatedly")]
    public bool spawnEnabled = false;

    [Tooltip("Prefab to instantiate")]
    public GameObject prefab;

    [Tooltip("Interval in seconds between spawns")]
    public float interval = 0.2f;

    Coroutine spawnRoutine;
    bool prevSpawnEnabled;

    void Start()
    {
        prevSpawnEnabled = spawnEnabled;
        if (spawnEnabled)
            StartSpawning();
    }

    void Update()
    {
        // Detect inspector changes at runtime and start/stop accordingly
        if (prevSpawnEnabled != spawnEnabled)
        {
            prevSpawnEnabled = spawnEnabled;
            if (spawnEnabled) StartSpawning(); else StopSpawning();
        }
    }

    void OnDisable()
    {
        StopSpawning();
    }

    void StartSpawning()
    {
        if (spawnRoutine == null)
            spawnRoutine = StartCoroutine(SpawnLoop());
    }

    void StopSpawning()
    {
        if (spawnRoutine != null)
        {
            StopCoroutine(spawnRoutine);
            spawnRoutine = null;
        }
    }

    IEnumerator SpawnLoop()
    {
        while (true)
        {
            if (prefab != null)
            {
                Instantiate(prefab, transform.position, transform.rotation);
            }
            yield return new WaitForSeconds(interval);
        }
    }
}
