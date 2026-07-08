using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace EnemyPerformanceTools
{
    /// <summary>
    /// Drag an enemy prefab here and it will spawn a crowd around this object.
    /// </summary>
    public sealed class EnemyCrowdSpawner : MonoBehaviour
    {
        public enum SpawnShape
        {
            Circle,
            Rectangle,
            Grid
        }

        [Header("Prefab")]
        [SerializeField] private GameObject enemyPrefab;
        [SerializeField] private Transform container;

        [Header("Spawn")]
        [SerializeField] private bool spawnOnStart = true;
        [SerializeField] private bool clearPreviousBeforeSpawn = true;
        [SerializeField] private int enemyCount = 100;
        [SerializeField] private SpawnShape spawnShape = SpawnShape.Circle;
        [SerializeField] private float circleRadius = 8f;
        [SerializeField] private Vector2 rectangleSize = new Vector2(12f, 8f);
        [SerializeField] private float gridSpacing = 1.5f;
        [SerializeField] private bool randomRotationY = true;
        [SerializeField] private Vector2 randomScale = new Vector2(1f, 1f);

        [Header("Performance Components")]
        [SerializeField] private bool addBudgetAgentIfMissing = true;
        [SerializeField] private EnemyCrowdPerformanceManager performanceManager;

        private void Start()
        {
            if (spawnOnStart)
            {
                Spawn();
            }
        }

        [ContextMenu("Spawn Crowd")]
        public void Spawn()
        {
            if (enemyPrefab == null)
            {
                Debug.LogWarning($"{nameof(EnemyCrowdSpawner)} on {name} has no enemy prefab.", this);
                return;
            }

            EnsureContainer();
            EnsureManager();

            if (clearPreviousBeforeSpawn)
            {
                ClearSpawned();
            }

            int count = Mathf.Max(0, enemyCount);
            for (int i = 0; i < count; i++)
            {
                Vector3 localPosition = GetLocalSpawnPosition(i, count);
                Quaternion rotation = randomRotationY
                    ? Quaternion.Euler(0f, Random.Range(0f, 360f), 0f)
                    : transform.rotation;

                GameObject enemy = InstantiatePrefab(enemyPrefab, transform.TransformPoint(localPosition), rotation, container);
                enemy.name = $"{enemyPrefab.name}_{i:000}";

                float scale = Random.Range(randomScale.x, randomScale.y);
                enemy.transform.localScale = enemy.transform.localScale * scale;

                if (addBudgetAgentIfMissing && enemy.GetComponent<EnemyAnimationBudgetAgent>() == null)
                {
                    EnemyAnimationBudgetAgent agent = enemy.AddComponent<EnemyAnimationBudgetAgent>();
                    agent.CacheChildren();
                }
            }

            if (performanceManager != null)
            {
                performanceManager.Rebudget();
            }
        }

        [ContextMenu("Clear Spawned")]
        public void ClearSpawned()
        {
            EnsureContainer();

            for (int i = container.childCount - 1; i >= 0; i--)
            {
                Transform child = container.GetChild(i);

                if (Application.isPlaying)
                {
                    Destroy(child.gameObject);
                }
                else
                {
                    DestroyImmediate(child.gameObject);
                }
            }
        }

        private void EnsureContainer()
        {
            if (container != null)
            {
                return;
            }

            Transform existing = transform.Find("SpawnedEnemies");
            if (existing != null)
            {
                container = existing;
                return;
            }

            GameObject containerObject = new GameObject("SpawnedEnemies");
            containerObject.transform.SetParent(transform);
            containerObject.transform.localPosition = Vector3.zero;
            containerObject.transform.localRotation = Quaternion.identity;
            containerObject.transform.localScale = Vector3.one;
            container = containerObject.transform;
        }

        private void EnsureManager()
        {
            if (performanceManager != null)
            {
                return;
            }

            performanceManager = FindObjectOfType<EnemyCrowdPerformanceManager>();

            if (performanceManager == null)
            {
                GameObject managerObject = new GameObject("EnemyCrowdPerformanceManager");
                performanceManager = managerObject.AddComponent<EnemyCrowdPerformanceManager>();
            }
        }

        private Vector3 GetLocalSpawnPosition(int index, int count)
        {
            switch (spawnShape)
            {
                case SpawnShape.Rectangle:
                    return GetRectanglePosition();
                case SpawnShape.Grid:
                    return GetGridPosition(index, count);
                default:
                    return GetCirclePosition(index, count);
            }
        }

        private Vector3 GetCirclePosition(int index, int count)
        {
            float angle = index * Mathf.PI * 2f / Mathf.Max(1, count);
            float ringRandom = Mathf.Sqrt(Random.value);
            float radius = circleRadius * ringRandom;
            return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        private Vector3 GetRectanglePosition()
        {
            float x = Random.Range(-rectangleSize.x * 0.5f, rectangleSize.x * 0.5f);
            float z = Random.Range(-rectangleSize.y * 0.5f, rectangleSize.y * 0.5f);
            return new Vector3(x, 0f, z);
        }

        private Vector3 GetGridPosition(int index, int count)
        {
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
            int row = index / columns;
            int column = index % columns;
            float offsetX = (columns - 1) * gridSpacing * 0.5f;
            float rows = Mathf.CeilToInt(count / (float)columns);
            float offsetZ = (rows - 1f) * gridSpacing * 0.5f;

            return new Vector3(column * gridSpacing - offsetX, 0f, row * gridSpacing - offsetZ);
        }

        private static GameObject InstantiatePrefab(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                GameObject instance = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
                if (instance != null)
                {
                    instance.transform.SetPositionAndRotation(position, rotation);
                    return instance;
                }
            }
#endif

            return Instantiate(prefab, position, rotation, parent);
        }
    }
}
