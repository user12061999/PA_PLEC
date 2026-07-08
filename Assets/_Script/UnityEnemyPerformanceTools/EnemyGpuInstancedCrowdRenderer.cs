using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace EnemyPerformanceTools
{
    /// <summary>
    /// Draws many low-priority enemies with GPU instancing instead of spawning many
    /// Renderer/Animator GameObjects. Use this for background crowd enemies.
    /// </summary>
    public sealed class EnemyGpuInstancedCrowdRenderer : MonoBehaviour
    {
        public enum SpawnShape
        {
            Circle,
            Rectangle,
            Grid
        }

        private const int MaxInstancesPerDraw = 1023;

        [Header("Source")]
        [SerializeField] private EnemyCrowdRenderPreset renderPreset;
        [Tooltip("Optional fallback source. If manual baked assets are assigned below, this prefab is ignored.")]
        [SerializeField] private GameObject visualPrefab;
        [Tooltip("Preferred manual crowd mesh. Assign a baked static mesh here for Web/Playworks builds.")]
        [SerializeField] private Mesh mesh;
        [Tooltip("Preferred manual crowd material. Assign the matching material here.")]
        [SerializeField] private Material material;
        [Tooltip("Optional cached baked mesh from the editor helper. If Mesh is empty, this will be used before Visual Prefab.")]
        [SerializeField] private Mesh bakedSkinnedMesh;

        [Header("Instances")]
        [SerializeField] private int instanceCount = 100;
        [SerializeField] private SpawnShape spawnShape = SpawnShape.Circle;
        [SerializeField] private float circleRadius = 8f;
        [SerializeField] private Vector2 rectangleSize = new Vector2(12f, 8f);
        [SerializeField] private float gridSpacing = 1.5f;
        [SerializeField] private Vector2 randomScale = new Vector2(1f, 1f);
        [SerializeField] private bool randomRotationY = true;

        [Header("Fake Motion")]
        [SerializeField] private bool rotateInPlace;
        [SerializeField] private float rotationSpeed = 25f;
        [SerializeField] private bool bobMotion = true;
        [SerializeField] private float bobHeight = 0.08f;
        [SerializeField] private float bobSpeed = 2f;

        [Header("Rendering")]
        [SerializeField] private ShadowCastingMode shadowCastingMode = ShadowCastingMode.Off;
        [SerializeField] private bool receiveShadows;
        [SerializeField] private int layer;

        private readonly List<Matrix4x4[]> batches = new List<Matrix4x4[]>();
        private static MethodInfo cachedBakeMeshMethod;
        private static MethodInfo cachedDrawMeshInstancedMethod;
        private InstanceData[] instances;
        private Material runtimeMaterial;
        private Mesh runtimeBakedMesh;

        private void Start()
        {
            Build();
        }

        private void Update()
        {
            if (mesh == null || runtimeMaterial == null || instances == null)
            {
                return;
            }

            UpdateMatrices();
            Draw();
        }

        [ContextMenu("Build Instances")]
        public void Build()
        {
            ResolveVisualSource();

            if (mesh == null || material == null)
            {
                Debug.LogWarning($"{nameof(EnemyGpuInstancedCrowdRenderer)} needs a Mesh and Material, or a prefab with MeshRenderer/SkinnedMeshRenderer.", this);
                return;
            }

            runtimeMaterial = Application.isPlaying ? new Material(material) : material;
            if (SupportsDrawMeshInstanced())
            {
                runtimeMaterial.enableInstancing = true;
            }

            CreateInstances();
            CreateBatches();
            UpdateMatrices();
        }

#if UNITY_EDITOR
        [ContextMenu("Bake Visual Prefab Pose")]
        private void BakeVisualPrefabPose()
        {
            if (visualPrefab == null)
            {
                Debug.LogWarning($"{nameof(EnemyGpuInstancedCrowdRenderer)} has no visual prefab to bake.", this);
                return;
            }

            GameObject temp = Instantiate(visualPrefab);
            temp.hideFlags = HideFlags.HideAndDontSave;

            SkinnedMeshRenderer skinnedMeshRenderer = temp.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skinnedMeshRenderer == null)
            {
                Debug.LogWarning($"{nameof(EnemyGpuInstancedCrowdRenderer)} could not find a SkinnedMeshRenderer on {visualPrefab.name}.", this);
                DestroyTemp(temp);
                return;
            }

            PreparePrefabPose(temp);
            Mesh bakedMesh = TryBakeEditorMeshAsset(skinnedMeshRenderer);
            if (bakedMesh != null)
            {
                bakedSkinnedMesh = bakedMesh;
                mesh = bakedMesh;
                material = skinnedMeshRenderer.sharedMaterial;
                EditorUtility.SetDirty(this);
            }

            DestroyTemp(temp);
        }
#endif

        private void ResolveVisualSource()
        {
            if (renderPreset != null)
            {
                if (mesh == null)
                {
                    mesh = renderPreset.Mesh;
                }

                if (material == null)
                {
                    material = renderPreset.Material;
                }
            }

            if (mesh != null && material != null)
            {
                return;
            }

            if (mesh == null && bakedSkinnedMesh != null)
            {
                mesh = bakedSkinnedMesh;
            }

            if (mesh != null && material != null)
            {
                return;
            }

            if (visualPrefab == null)
            {
                return;
            }

            GameObject temp = Instantiate(visualPrefab);
            temp.hideFlags = HideFlags.HideAndDontSave;

            SkinnedMeshRenderer skinnedMeshRenderer = temp.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skinnedMeshRenderer != null)
            {
                PreparePrefabPose(temp);

                if (bakedSkinnedMesh != null)
                {
                    mesh = bakedSkinnedMesh;
                }
                else
                {
#if UNITY_EDITOR
                    Mesh editorBakedMesh = Application.isPlaying ? null : TryBakeEditorMeshAsset(skinnedMeshRenderer);
                    if (editorBakedMesh != null)
                    {
                        bakedSkinnedMesh = editorBakedMesh;
                        mesh = editorBakedMesh;
                        EditorUtility.SetDirty(this);
                    }
                    else
#endif
                    {
                        mesh = TryExtractMeshFromSkinnedRenderer(skinnedMeshRenderer);
                    }
                }

                material = skinnedMeshRenderer.sharedMaterial;
                DestroyTemp(temp);
                return;
            }

            MeshFilter meshFilter = temp.GetComponentInChildren<MeshFilter>();
            MeshRenderer meshRenderer = temp.GetComponentInChildren<MeshRenderer>();
            if (meshFilter != null && meshRenderer != null)
            {
                mesh = meshFilter.sharedMesh;
                material = meshRenderer.sharedMaterial;
            }

            DestroyTemp(temp);
        }

        private void CreateInstances()
        {
            int count = Mathf.Max(0, instanceCount);
            instances = new InstanceData[count];

            for (int i = 0; i < count; i++)
            {
                Vector3 localPosition = GetLocalSpawnPosition(i, count);
                float yaw = randomRotationY ? Random.Range(0f, 360f) : 0f;
                float scale = Random.Range(randomScale.x, randomScale.y);

                instances[i] = new InstanceData
                {
                    LocalPosition = localPosition,
                    BaseRotation = Quaternion.Euler(0f, yaw, 0f),
                    Scale = Mathf.Max(0.01f, scale),
                    Phase = Random.Range(0f, Mathf.PI * 2f)
                };
            }
        }

        private void CreateBatches()
        {
            batches.Clear();

            int remaining = instances.Length;
            while (remaining > 0)
            {
                int batchSize = Mathf.Min(MaxInstancesPerDraw, remaining);
                batches.Add(new Matrix4x4[batchSize]);
                remaining -= batchSize;
            }
        }

        private void UpdateMatrices()
        {
            if (instances == null)
            {
                return;
            }

            float time = Time.time;
            int instanceIndex = 0;

            for (int batchIndex = 0; batchIndex < batches.Count; batchIndex++)
            {
                Matrix4x4[] batch = batches[batchIndex];

                for (int i = 0; i < batch.Length; i++)
                {
                    InstanceData data = instances[instanceIndex];
                    Vector3 localPosition = data.LocalPosition;

                    if (bobMotion)
                    {
                        localPosition.y += Mathf.Sin(time * bobSpeed + data.Phase) * bobHeight;
                    }

                    Quaternion rotation = data.BaseRotation;
                    if (rotateInPlace)
                    {
                        rotation *= Quaternion.Euler(0f, time * rotationSpeed, 0f);
                    }

                    batch[i] = Matrix4x4.TRS(
                        transform.TransformPoint(localPosition),
                        transform.rotation * rotation,
                        Vector3.one * data.Scale);

                    instanceIndex++;
                }
            }
        }

        private void Draw()
        {
            if (mesh == null || runtimeMaterial == null)
            {
                return;
            }

            if (SupportsDrawMeshInstanced())
            {
                DrawInstanced();
                return;
            }

            DrawIndividually();
        }

        private void DrawInstanced()
        {
            for (int i = 0; i < batches.Count; i++)
            {
                cachedDrawMeshInstancedMethod.Invoke(
                    null,
                    new object[]
                    {
                        mesh,
                        0,
                        runtimeMaterial,
                        batches[i],
                        batches[i].Length,
                        null,
                        shadowCastingMode,
                        receiveShadows,
                        layer,
                        null,
                        LightProbeUsage.Off
                    });
            }
        }

        private void DrawIndividually()
        {
            for (int batchIndex = 0; batchIndex < batches.Count; batchIndex++)
            {
                Matrix4x4[] batch = batches[batchIndex];
                for (int i = 0; i < batch.Length; i++)
                {
                    Graphics.DrawMesh(mesh, batch[i], runtimeMaterial, layer);
                }
            }
        }

        private Mesh TryExtractMeshFromSkinnedRenderer(SkinnedMeshRenderer skinnedMeshRenderer)
        {
            if (skinnedMeshRenderer == null)
            {
                return null;
            }

            cachedBakeMeshMethod ??= typeof(SkinnedMeshRenderer).GetMethod("BakeMesh", new[] { typeof(Mesh) });

            if (cachedBakeMeshMethod != null)
            {
                runtimeBakedMesh = new Mesh
                {
                    name = $"{visualPrefab.name}_BakedPose"
                };

                cachedBakeMeshMethod.Invoke(skinnedMeshRenderer, new object[] { runtimeBakedMesh });
                return runtimeBakedMesh;
            }

            return skinnedMeshRenderer.sharedMesh;
        }

        private static void PreparePrefabPose(GameObject temp)
        {
            if (temp == null)
            {
                return;
            }

            Animator animator = temp.GetComponentInChildren<Animator>();
            if (animator == null)
            {
                return;
            }

            animator.Rebind();
            animator.Update(0f);
        }

#if UNITY_EDITOR
        private Mesh TryBakeEditorMeshAsset(SkinnedMeshRenderer skinnedMeshRenderer)
        {
            if (skinnedMeshRenderer == null)
            {
                return null;
            }

            cachedBakeMeshMethod ??= typeof(SkinnedMeshRenderer).GetMethod("BakeMesh", new[] { typeof(Mesh) });
            if (cachedBakeMeshMethod == null)
            {
                return null;
            }

            Mesh bakedMesh = new Mesh
            {
                name = $"{visualPrefab.name}_BakedPose"
            };

            cachedBakeMeshMethod.Invoke(skinnedMeshRenderer, new object[] { bakedMesh });

            string folderPath = "Assets/Generated/EnemyPerformanceTools";
            if (!AssetDatabase.IsValidFolder("Assets/Generated"))
            {
                AssetDatabase.CreateFolder("Assets", "Generated");
            }

            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                AssetDatabase.CreateFolder("Assets/Generated", "EnemyPerformanceTools");
            }

            string fileName = SanitizeFileName($"{gameObject.scene.name}_{name}_{visualPrefab.name}_BakedPose.asset");
            string assetPath = AssetDatabase.GenerateUniqueAssetPath(Path.Combine(folderPath, fileName).Replace("\\", "/"));

            if (bakedSkinnedMesh != null)
            {
                string existingPath = AssetDatabase.GetAssetPath(bakedSkinnedMesh);
                if (!string.IsNullOrEmpty(existingPath))
                {
                    assetPath = existingPath;
                    EditorUtility.CopySerialized(bakedMesh, bakedSkinnedMesh);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                    DestroyImmediate(bakedMesh);
                    return bakedSkinnedMesh;
                }
            }

            AssetDatabase.CreateAsset(bakedMesh, assetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        }

        private static string SanitizeFileName(string fileName)
        {
            char[] invalidChars = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalidChars.Length; i++)
            {
                fileName = fileName.Replace(invalidChars[i], '_');
            }

            return fileName;
        }
#endif

        private static bool SupportsDrawMeshInstanced()
        {
            if (!SystemInfo.supportsInstancing)
            {
                return false;
            }

            cachedDrawMeshInstancedMethod ??= typeof(Graphics).GetMethod(
                "DrawMeshInstanced",
                new[]
                {
                    typeof(Mesh),
                    typeof(int),
                    typeof(Material),
                    typeof(Matrix4x4[]),
                    typeof(int),
                    typeof(MaterialPropertyBlock),
                    typeof(ShadowCastingMode),
                    typeof(bool),
                    typeof(int),
                    typeof(Camera),
                    typeof(LightProbeUsage)
                });

            return cachedDrawMeshInstancedMethod != null;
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
            float radius = circleRadius * Mathf.Sqrt(Random.value);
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

        private static void DestroyTemp(GameObject temp)
        {
            if (temp == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(temp);
            }
            else
            {
                DestroyImmediate(temp);
            }
        }

        private struct InstanceData
        {
            public Vector3 LocalPosition;
            public Quaternion BaseRotation;
            public float Scale;
            public float Phase;
        }
    }
}
