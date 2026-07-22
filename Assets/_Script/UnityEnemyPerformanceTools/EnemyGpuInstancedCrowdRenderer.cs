using System;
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

        public enum VisualDistribution
        {
            Random,
            Sequential
        }

        private const int MaxInstancesPerDraw = 1023;

        [Serializable]
        public sealed class CrowdVisualSource
        {
            [SerializeField] private EnemyCrowdRenderPreset renderPreset;
            [Tooltip("Optional fallback source. If manual baked assets are assigned below, this prefab is ignored.")]
            [SerializeField] private GameObject visualPrefab;
            [Tooltip("Preferred manual crowd mesh. Assign a baked static mesh here for Web/Playworks builds.")]
            [SerializeField] private Mesh mesh;
            [Tooltip("Preferred manual crowd material. Assign the matching material here.")]
            [SerializeField] private Material material;
            [Tooltip("Optional cached baked mesh from the editor helper. If Mesh is empty, this will be used before Visual Prefab.")]
            [SerializeField] private Mesh bakedSkinnedMesh;

            public EnemyCrowdRenderPreset RenderPreset
            {
                get => renderPreset;
                set => renderPreset = value;
            }

            public GameObject VisualPrefab
            {
                get => visualPrefab;
                set => visualPrefab = value;
            }

            public Mesh Mesh
            {
                get => mesh;
                set => mesh = value;
            }

            public Material Material
            {
                get => material;
                set => material = value;
            }

            public Mesh BakedSkinnedMesh
            {
                get => bakedSkinnedMesh;
                set => bakedSkinnedMesh = value;
            }

            public bool HasAnySource => renderPreset != null || visualPrefab != null || mesh != null || material != null || bakedSkinnedMesh != null;
        }

        private sealed class RuntimeVisual
        {
            public Mesh Mesh;
            public Material Material;
        }

        private sealed class InstanceBatch
        {
            public int VisualIndex;
            public Matrix4x4[] Matrices;
            public int MatrixCount;
        }

        public readonly struct CrowdHit
        {
            public readonly EnemyGpuInstancedCrowdRenderer Renderer;
            public readonly int InstanceIndex;
            public readonly Vector3 WorldPosition;
            public readonly float Distance;

            public CrowdHit(EnemyGpuInstancedCrowdRenderer renderer, int instanceIndex, Vector3 worldPosition, float distance)
            {
                Renderer = renderer;
                InstanceIndex = instanceIndex;
                WorldPosition = worldPosition;
                Distance = distance;
            }
        }

        [Serializable]
        public sealed class AnimatedSpawnArea
        {
            [Tooltip("Legacy single animated enemy prefab. Used only when Enemy Prefabs is empty.")]
            [SerializeField] private GameObject enemyPrefab;
            [Tooltip("Animated enemy prefabs to instantiate. Each prefab can use Animator/Animation normally.")]
            [SerializeField] private List<GameObject> enemyPrefabs = new List<GameObject>();
            [Tooltip("How this area chooses between multiple Enemy Prefabs.")]
            [SerializeField] private VisualDistribution enemyDistribution = VisualDistribution.Random;
            [Tooltip("Spawn bounds for this animated enemy group.")]
            [SerializeField] private BoxCollider spawnBoxCollider;
            [Tooltip("How many animated enemy GameObjects to spawn in this BoxCollider.")]
            [SerializeField] private int count = 3;
            [Tooltip("When enabled, enemies are placed on the bottom plane of the BoxCollider.")]
            [SerializeField] private bool spawnOnBoxColliderBottom = true;

            public GameObject EnemyPrefab => enemyPrefab;
            public BoxCollider SpawnBoxCollider => spawnBoxCollider;
            public int Count => Mathf.Max(0, count);
            public bool SpawnOnBoxColliderBottom => spawnOnBoxColliderBottom;
            public bool HasAnyEnemyPrefab => enemyPrefab != null || CountValidEnemyPrefabs() > 0;

            public GameObject GetEnemyPrefab(int spawnIndex)
            {
                int validPrefabCount = CountValidEnemyPrefabs();
                if (validPrefabCount <= 0)
                {
                    return enemyPrefab;
                }

                int selectedValidIndex = enemyDistribution == VisualDistribution.Sequential
                    ? spawnIndex % validPrefabCount
                    : UnityEngine.Random.Range(0, validPrefabCount);

                int currentValidIndex = 0;
                for (int i = 0; i < enemyPrefabs.Count; i++)
                {
                    GameObject prefab = enemyPrefabs[i];
                    if (prefab == null)
                    {
                        continue;
                    }

                    if (currentValidIndex == selectedValidIndex)
                    {
                        return prefab;
                    }

                    currentValidIndex++;
                }

                return enemyPrefab;
            }

            private int CountValidEnemyPrefabs()
            {
                if (enemyPrefabs == null)
                {
                    return 0;
                }

                int validPrefabCount = 0;
                for (int i = 0; i < enemyPrefabs.Count; i++)
                {
                    if (enemyPrefabs[i] != null)
                    {
                        validPrefabCount++;
                    }
                }

                return validPrefabCount;
            }
        }

        [Header("Source")]
        [Tooltip("Multiple visual variants. Each valid entry draws with its own baked mesh and material.")]
        [SerializeField] private List<CrowdVisualSource> visualSources = new List<CrowdVisualSource>();
        [SerializeField] private VisualDistribution visualDistribution = VisualDistribution.Random;

        [Header("Legacy Single Source")]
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

        [Header("Spawn Areas")]
        [Tooltip("Optional spawn areas. Drag BoxColliders here to spawn inside their footprint. If empty, Spawn Shape below is used.")]
        [SerializeField] private List<BoxCollider> spawnBoxColliders = new List<BoxCollider>();
        [Tooltip("When enabled, instances are placed on the bottom plane of each BoxCollider. Disable to randomize height inside the full BoxCollider volume.")]
        [SerializeField] private bool spawnOnBoxColliderBottom = true;

        [Header("Animated Extra Enemies")]
        [Tooltip("Optional real GameObject enemies with Animator. These are spawned separately from GPU-instanced crowd meshes.")]
        [SerializeField] private List<AnimatedSpawnArea> animatedSpawnAreas = new List<AnimatedSpawnArea>();
        [Tooltip("When enabled, spawned animated enemies rotate on the Y axis to face the same Face Target as the GPU crowd.")]
        [SerializeField] private bool animatedEnemiesFaceTarget = true;
        [Tooltip("How quickly animated enemies rotate toward the Face Target. Use 0 or less for instant rotation.")]
        [SerializeField] private float animatedEnemyTurnSpeed = 720f;
        [Tooltip("Randomizes each spawned Animator's normalized playback time so identical enemies do not animate in sync.")]
        [SerializeField] private bool randomizeAnimatedAnimatorTime = true;

        [Header("Fallback Shape")]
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

        [Header("Facing")]
        [Tooltip("Target that every crowd instance should face on the Y axis. Assign the Player transform here.")]
        [SerializeField] private Transform faceTarget;
        [Tooltip("Used only when Face Target is empty.")]
        [SerializeField] private string faceTargetTag = "Player";
        [Tooltip("Extra Y rotation offset for baked meshes whose forward axis is not +Z.")]
        [SerializeField] private float faceYawOffset;

        [Header("Hit Detection")]
        [Tooltip("Horizontal radius used by custom ray/projectile hit tests. GPU instances do not have Physics colliders.")]
        [SerializeField] private float hitRadius = 0.45f;
        [Tooltip("Approximate enemy body height used by custom ray/projectile hit tests.")]
        [SerializeField] private float hitHeight = 1.8f;
        [Tooltip("Optional effect spawned when an instance is killed.")]
        [SerializeField] private GameObject deathEffectPrefab;

        [Header("Rendering")]
        [SerializeField] private ShadowCastingMode shadowCastingMode = ShadowCastingMode.Off;
        [SerializeField] private bool receiveShadows;
        [SerializeField] private int layer;

        private readonly List<InstanceBatch> batches = new List<InstanceBatch>();
        private readonly List<RuntimeVisual> runtimeVisuals = new List<RuntimeVisual>();
        private static MethodInfo cachedBakeMeshMethod;
        private static MethodInfo cachedDrawMeshInstancedMethod;
        private readonly List<GameObject> spawnedAnimatedEnemies = new List<GameObject>();
        private bool faceTargetTagWarningLogged;
        private int[] firstBatchIndexByVisual;
        private InstanceData[] instances;
        private int[] matrixWriteOffsets;
        private float nextFaceTargetSearchTime;
        private Mesh runtimeBakedMesh;

        public int AliveCount { get; private set; }

        private void Start()
        {
            Build();
        }

        private void Update()
        {
            ResolveFaceTarget();
            UpdateAnimatedEnemyFacing();

            if (runtimeVisuals.Count == 0 || instances == null)
            {
                return;
            }

            UpdateMatrices();
            Draw();
        }

        private void OnDestroy()
        {
            ClearSpawnedAnimatedEnemies();
            DestroyRuntimeMaterials();
        }

        [ContextMenu("Build Instances")]
        public void Build()
        {
            ClearSpawnedAnimatedEnemies();
            DestroyRuntimeMaterials();
            ResolveVisualSources();
            ResolveFaceTarget();

            if (runtimeVisuals.Count == 0)
            {
                Debug.LogWarning($"{nameof(EnemyGpuInstancedCrowdRenderer)} needs at least one Mesh and Material pair, or a prefab with MeshRenderer/SkinnedMeshRenderer.", this);
                return;
            }

            CreateInstances();
            CreateBatches();
            UpdateMatrices();
            SpawnAnimatedEnemies();
        }

        public bool TryKillNearest(Ray ray, float maxDistance, out CrowdHit hit)
        {
            if (!TryGetNearestHit(ray, maxDistance, out hit))
            {
                return false;
            }

            return KillInstance(hit.InstanceIndex);
        }

        public bool TryGetNearestHit(Ray ray, float maxDistance, out CrowdHit hit)
        {
            hit = default;

            if (instances == null || instances.Length == 0 || maxDistance <= 0f)
            {
                return false;
            }

            bool found = false;
            float nearestDistance = maxDistance;
            int nearestIndex = -1;
            Vector3 nearestPosition = default;

            for (int i = 0; i < instances.Length; i++)
            {
                if (!instances[i].Alive)
                {
                    continue;
                }

                Vector3 worldPosition = transform.TransformPoint(instances[i].LocalPosition);
                if (!TryRaycastInstance(ray, maxDistance, worldPosition, out float distance))
                {
                    continue;
                }

                if (distance > nearestDistance)
                {
                    continue;
                }

                found = true;
                nearestDistance = distance;
                nearestIndex = i;
                nearestPosition = worldPosition;
            }

            if (!found)
            {
                return false;
            }

            hit = new CrowdHit(this, nearestIndex, nearestPosition, nearestDistance);
            return true;
        }

        public bool TryKillNearestAlongSegment(Vector3 start, Vector3 end, out CrowdHit hit)
        {
            Vector3 delta = end - start;
            float distance = delta.magnitude;
            if (distance <= 0.0001f)
            {
                hit = default;
                return false;
            }

            return TryKillNearest(new Ray(start, delta / distance), distance, out hit);
        }

        public bool KillInstance(int instanceIndex)
        {
            if (instances == null || instanceIndex < 0 || instanceIndex >= instances.Length || !instances[instanceIndex].Alive)
            {
                return false;
            }

            instances[instanceIndex].Alive = false;
            AliveCount = Mathf.Max(0, AliveCount - 1);

            Vector3 worldPosition = transform.TransformPoint(instances[instanceIndex].LocalPosition);
            if (deathEffectPrefab != null)
            {
                Instantiate(deathEffectPrefab, worldPosition, Quaternion.identity);
            }

            UpdateMatrices();
            return true;
        }

#if UNITY_EDITOR
        [ContextMenu("Bake Visual Prefab Pose")]
        private void BakeVisualPrefabPose()
        {
            if (visualPrefab == null)
            {
                Debug.LogWarning($"{nameof(EnemyGpuInstancedCrowdRenderer)} has no legacy visual prefab to bake.", this);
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
            Mesh bakedMesh = TryBakeEditorMeshAsset(skinnedMeshRenderer, visualPrefab, bakedSkinnedMesh);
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

        private void ResolveVisualSources()
        {
            runtimeVisuals.Clear();

            if (visualSources != null)
            {
                for (int i = 0; i < visualSources.Count; i++)
                {
                    CrowdVisualSource source = visualSources[i];
                    if (source == null || !source.HasAnySource)
                    {
                        continue;
                    }

                    RuntimeVisual visual = ResolveVisualSource(source);
                    if (visual != null)
                    {
                        runtimeVisuals.Add(visual);
                    }
                }
            }

            if (runtimeVisuals.Count > 0)
            {
                return;
            }

            RuntimeVisual legacyVisual = ResolveLegacyVisualSource();
            if (legacyVisual != null)
            {
                runtimeVisuals.Add(legacyVisual);
            }
        }

        private RuntimeVisual ResolveVisualSource(CrowdVisualSource source)
        {
            if (source.RenderPreset != null)
            {
                if (source.Mesh == null)
                {
                    source.Mesh = source.RenderPreset.Mesh;
                }

                if (source.Material == null)
                {
                    source.Material = source.RenderPreset.Material;
                }
            }

            if (source.Mesh == null && source.BakedSkinnedMesh != null)
            {
                source.Mesh = source.BakedSkinnedMesh;
            }

            if ((source.Mesh == null || source.Material == null) && source.VisualPrefab != null)
            {
                ResolveFromPrefab(source);
            }

            return CreateRuntimeVisual(source.Mesh, source.Material);
        }

        private RuntimeVisual ResolveLegacyVisualSource()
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

            if (mesh == null && bakedSkinnedMesh != null)
            {
                mesh = bakedSkinnedMesh;
            }

            if ((mesh == null || material == null) && visualPrefab != null)
            {
                CrowdVisualSource source = new CrowdVisualSource
                {
                    VisualPrefab = visualPrefab,
                    Mesh = mesh,
                    Material = material,
                    BakedSkinnedMesh = bakedSkinnedMesh
                };

                ResolveFromPrefab(source);
                mesh = source.Mesh;
                material = source.Material;
                bakedSkinnedMesh = source.BakedSkinnedMesh;
            }

            return CreateRuntimeVisual(mesh, material);
        }

        private RuntimeVisual CreateRuntimeVisual(Mesh sourceMesh, Material sourceMaterial)
        {
            if (sourceMesh == null || sourceMaterial == null)
            {
                return null;
            }

            Material runtimeMaterial = Application.isPlaying ? new Material(sourceMaterial) : sourceMaterial;
            if (SupportsDrawMeshInstanced())
            {
                runtimeMaterial.enableInstancing = true;
            }

            return new RuntimeVisual
            {
                Mesh = sourceMesh,
                Material = runtimeMaterial
            };
        }

        private void ResolveFromPrefab(CrowdVisualSource source)
        {
            GameObject temp = Instantiate(source.VisualPrefab);
            temp.hideFlags = HideFlags.HideAndDontSave;

            SkinnedMeshRenderer skinnedMeshRenderer = temp.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skinnedMeshRenderer != null)
            {
                PreparePrefabPose(temp);

                if (source.BakedSkinnedMesh != null)
                {
                    source.Mesh = source.BakedSkinnedMesh;
                }
                else
                {
#if UNITY_EDITOR
                    Mesh editorBakedMesh = Application.isPlaying ? null : TryBakeEditorMeshAsset(skinnedMeshRenderer, source.VisualPrefab, source.BakedSkinnedMesh);
                    if (editorBakedMesh != null)
                    {
                        source.BakedSkinnedMesh = editorBakedMesh;
                        source.Mesh = editorBakedMesh;
                        EditorUtility.SetDirty(this);
                    }
                    else
#endif
                    {
                        source.Mesh = TryExtractMeshFromSkinnedRenderer(skinnedMeshRenderer, source.VisualPrefab);
                    }
                }

                source.Material = skinnedMeshRenderer.sharedMaterial;
                DestroyTemp(temp);
                return;
            }

            MeshFilter meshFilter = temp.GetComponentInChildren<MeshFilter>();
            MeshRenderer meshRenderer = temp.GetComponentInChildren<MeshRenderer>();
            if (meshFilter != null && meshRenderer != null)
            {
                source.Mesh = meshFilter.sharedMesh;
                source.Material = meshRenderer.sharedMaterial;
            }

            DestroyTemp(temp);
        }

        private void CreateInstances()
        {
            int count = Mathf.Max(0, instanceCount);
            instances = new InstanceData[count];
            AliveCount = count;

            for (int i = 0; i < count; i++)
            {
                Vector3 localPosition = GetLocalSpawnPosition(i, count);
                float yaw = randomRotationY ? UnityEngine.Random.Range(0f, 360f) : 0f;
                float scale = UnityEngine.Random.Range(randomScale.x, randomScale.y);

                instances[i] = new InstanceData
                {
                    VisualIndex = GetVisualIndex(i),
                    LocalPosition = localPosition,
                    BaseRotation = Quaternion.Euler(0f, yaw, 0f),
                    Scale = Mathf.Max(0.01f, scale),
                    Phase = UnityEngine.Random.Range(0f, Mathf.PI * 2f),
                    Alive = true
                };
            }
        }

        private int GetVisualIndex(int instanceIndex)
        {
            if (runtimeVisuals.Count <= 1)
            {
                return 0;
            }

            return visualDistribution == VisualDistribution.Sequential
                ? instanceIndex % runtimeVisuals.Count
                : UnityEngine.Random.Range(0, runtimeVisuals.Count);
        }

        private void CreateBatches()
        {
            batches.Clear();
            if (firstBatchIndexByVisual == null || firstBatchIndexByVisual.Length != runtimeVisuals.Count)
            {
                firstBatchIndexByVisual = new int[runtimeVisuals.Count];
            }

            for (int visualIndex = 0; visualIndex < runtimeVisuals.Count; visualIndex++)
            {
                int visualInstanceCount = CountInstancesForVisual(visualIndex);
                int startIndex = 0;
                firstBatchIndexByVisual[visualIndex] = batches.Count;

                while (startIndex < visualInstanceCount)
                {
                    int batchSize = Mathf.Min(MaxInstancesPerDraw, visualInstanceCount - startIndex);
                    batches.Add(new InstanceBatch
                    {
                        VisualIndex = visualIndex,
                        Matrices = new Matrix4x4[batchSize]
                    });

                    startIndex += batchSize;
                }
            }

            matrixWriteOffsets = new int[runtimeVisuals.Count];
        }

        private int CountInstancesForVisual(int visualIndex)
        {
            int count = 0;
            for (int i = 0; i < instances.Length; i++)
            {
                if (instances[i].VisualIndex == visualIndex)
                {
                    count++;
                }
            }

            return count;
        }

        private void UpdateMatrices()
        {
            if (instances == null)
            {
                return;
            }

            float time = Time.time;
            Array.Clear(matrixWriteOffsets, 0, matrixWriteOffsets.Length);
            for (int i = 0; i < batches.Count; i++)
            {
                batches[i].MatrixCount = 0;
            }

            for (int instanceIndex = 0; instanceIndex < instances.Length; instanceIndex++)
            {
                InstanceData data = instances[instanceIndex];
                if (!data.Alive)
                {
                    continue;
                }

                int visualIndex = data.VisualIndex;
                int visualMatrixIndex = matrixWriteOffsets[visualIndex];
                int batchOffset = visualMatrixIndex / MaxInstancesPerDraw;
                int matrixOffset = visualMatrixIndex % MaxInstancesPerDraw;
                int batchIndex = firstBatchIndexByVisual[visualIndex] + batchOffset;

                batches[batchIndex].Matrices[matrixOffset] = CreateMatrix(data, time);
                batches[batchIndex].MatrixCount = Mathf.Max(batches[batchIndex].MatrixCount, matrixOffset + 1);
                matrixWriteOffsets[visualIndex]++;
            }
        }

        private Matrix4x4 CreateMatrix(InstanceData data, float time)
        {
            Vector3 localPosition = data.LocalPosition;

            if (bobMotion)
            {
                localPosition.y += Mathf.Sin(time * bobSpeed + data.Phase) * bobHeight;
            }

            Vector3 worldPosition = transform.TransformPoint(localPosition);
            Quaternion rotation = GetWorldRotation(data, worldPosition, time);

            return Matrix4x4.TRS(
                worldPosition,
                rotation,
                Vector3.one * data.Scale);
        }

        private Quaternion GetWorldRotation(InstanceData data, Vector3 worldPosition, float time)
        {
            if (faceTarget != null)
            {
                Vector3 direction = faceTarget.position - worldPosition;
                direction.y = 0f;

                if (direction.sqrMagnitude > 0.0001f)
                {
                    return Quaternion.LookRotation(direction.normalized, Vector3.up) * Quaternion.Euler(0f, faceYawOffset, 0f);
                }
            }

            Quaternion rotation = data.BaseRotation;
            if (rotateInPlace)
            {
                rotation *= Quaternion.Euler(0f, time * rotationSpeed, 0f);
            }

            return transform.rotation * rotation;
        }

        private bool TryRaycastInstance(Ray ray, float maxDistance, Vector3 worldPosition, out float distance)
        {
            float radius = Mathf.Max(0.01f, hitRadius);
            float height = Mathf.Max(radius * 2f, hitHeight);
            Vector3 capsuleBottom = worldPosition + Vector3.up * radius;
            Vector3 capsuleTop = worldPosition + Vector3.up * (height - radius);
            Vector3 direction = ray.direction.normalized;
            Vector3 rayEnd = ray.origin + direction * maxDistance;

            float sqrDistance = SegmentSegmentSqrDistance(
                ray.origin,
                rayEnd,
                capsuleBottom,
                capsuleTop,
                out float rayFactor);

            if (sqrDistance > radius * radius)
            {
                distance = 0f;
                return false;
            }

            distance = rayFactor * maxDistance;
            return distance >= 0f && distance <= maxDistance;
        }

        private static float SegmentSegmentSqrDistance(
            Vector3 firstStart,
            Vector3 firstEnd,
            Vector3 secondStart,
            Vector3 secondEnd,
            out float firstFactor)
        {
            Vector3 firstDirection = firstEnd - firstStart;
            Vector3 secondDirection = secondEnd - secondStart;
            Vector3 startOffset = firstStart - secondStart;

            float firstLengthSqr = Vector3.Dot(firstDirection, firstDirection);
            float secondLengthSqr = Vector3.Dot(secondDirection, secondDirection);
            if (firstLengthSqr <= Mathf.Epsilon || secondLengthSqr <= Mathf.Epsilon)
            {
                firstFactor = 0f;
                return (firstStart - secondStart).sqrMagnitude;
            }

            float directionDot = Vector3.Dot(firstDirection, secondDirection);
            float firstOffsetDot = Vector3.Dot(firstDirection, startOffset);
            float secondOffsetDot = Vector3.Dot(secondDirection, startOffset);
            float denominator = firstLengthSqr * secondLengthSqr - directionDot * directionDot;

            if (denominator > Mathf.Epsilon)
            {
                firstFactor = Mathf.Clamp01((directionDot * secondOffsetDot - firstOffsetDot * secondLengthSqr) / denominator);
            }
            else
            {
                firstFactor = 0f;
            }

            float secondFactor = (directionDot * firstFactor + secondOffsetDot) / secondLengthSqr;
            if (secondFactor < 0f)
            {
                secondFactor = 0f;
                firstFactor = Mathf.Clamp01(-firstOffsetDot / firstLengthSqr);
            }
            else if (secondFactor > 1f)
            {
                secondFactor = 1f;
                firstFactor = Mathf.Clamp01((directionDot - firstOffsetDot) / firstLengthSqr);
            }

            Vector3 firstClosest = firstStart + firstDirection * firstFactor;
            Vector3 secondClosest = secondStart + secondDirection * secondFactor;
            return (firstClosest - secondClosest).sqrMagnitude;
        }

        private void Draw()
        {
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
                InstanceBatch batch = batches[i];
                RuntimeVisual visual = runtimeVisuals[batch.VisualIndex];
                if (batch.MatrixCount <= 0)
                {
                    continue;
                }

                cachedDrawMeshInstancedMethod.Invoke(
                    null,
                    new object[]
                    {
                        visual.Mesh,
                        0,
                        visual.Material,
                        batch.Matrices,
                        batch.MatrixCount,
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
                InstanceBatch batch = batches[batchIndex];
                RuntimeVisual visual = runtimeVisuals[batch.VisualIndex];

                for (int i = 0; i < batch.MatrixCount; i++)
                {
                    Graphics.DrawMesh(visual.Mesh, batch.Matrices[i], visual.Material, layer);
                }
            }
        }

        private void ResolveFaceTarget()
        {
            if (faceTarget != null || string.IsNullOrWhiteSpace(faceTargetTag))
            {
                return;
            }

            if (Application.isPlaying && Time.unscaledTime < nextFaceTargetSearchTime)
            {
                return;
            }

            nextFaceTargetSearchTime = Time.unscaledTime + 0.5f;

            try
            {
                GameObject target = GameObject.FindGameObjectWithTag(faceTargetTag);
                if (target != null)
                {
                    faceTarget = target.transform;
                }
            }
            catch (UnityException exception)
            {
                if (!faceTargetTagWarningLogged)
                {
                    Debug.LogWarning($"{nameof(EnemyGpuInstancedCrowdRenderer)} could not find face target by tag '{faceTargetTag}'. Assign Face Target manually or create the tag. {exception.Message}", this);
                    faceTargetTagWarningLogged = true;
                }
            }
        }

        private Mesh TryExtractMeshFromSkinnedRenderer(SkinnedMeshRenderer skinnedMeshRenderer, GameObject prefab)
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
                    name = $"{prefab.name}_BakedPose"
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
        private Mesh TryBakeEditorMeshAsset(SkinnedMeshRenderer skinnedMeshRenderer, GameObject prefab, Mesh existingBakedMesh)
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
                name = $"{prefab.name}_BakedPose"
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

            string fileName = SanitizeFileName($"{gameObject.scene.name}_{name}_{prefab.name}_BakedPose.asset");
            string assetPath = AssetDatabase.GenerateUniqueAssetPath(Path.Combine(folderPath, fileName).Replace("\\", "/"));

            if (existingBakedMesh != null)
            {
                string existingPath = AssetDatabase.GetAssetPath(existingBakedMesh);
                if (!string.IsNullOrEmpty(existingPath))
                {
                    assetPath = existingPath;
                    EditorUtility.CopySerialized(bakedMesh, existingBakedMesh);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh();
                    DestroyImmediate(bakedMesh);
                    return existingBakedMesh;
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
            if (TryGetBoxColliderSpawnPosition(out Vector3 boxColliderPosition))
            {
                return boxColliderPosition;
            }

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

        private bool TryGetBoxColliderSpawnPosition(out Vector3 localPosition)
        {
            localPosition = default;

            if (spawnBoxColliders == null || spawnBoxColliders.Count == 0)
            {
                return false;
            }

            BoxCollider selectedCollider = SelectSpawnBoxCollider();
            if (selectedCollider == null)
            {
                return false;
            }

            Vector3 halfSize = selectedCollider.size * 0.5f;
            Vector3 colliderLocalPosition = selectedCollider.center + new Vector3(
                UnityEngine.Random.Range(-halfSize.x, halfSize.x),
                spawnOnBoxColliderBottom ? -halfSize.y : UnityEngine.Random.Range(-halfSize.y, halfSize.y),
                UnityEngine.Random.Range(-halfSize.z, halfSize.z));

            Vector3 worldPosition = selectedCollider.transform.TransformPoint(colliderLocalPosition);
            localPosition = transform.InverseTransformPoint(worldPosition);
            return true;
        }

        private void SpawnAnimatedEnemies()
        {
            if (!Application.isPlaying || animatedSpawnAreas == null || animatedSpawnAreas.Count == 0)
            {
                return;
            }

            for (int areaIndex = 0; areaIndex < animatedSpawnAreas.Count; areaIndex++)
            {
                AnimatedSpawnArea area = animatedSpawnAreas[areaIndex];
                if (area == null || !area.HasAnyEnemyPrefab || area.SpawnBoxCollider == null)
                {
                    continue;
                }

                for (int i = 0; i < area.Count; i++)
                {
                    GameObject prefab = area.GetEnemyPrefab(i);
                    if (prefab == null)
                    {
                        continue;
                    }

                    Vector3 position = GetRandomWorldPositionInBoxCollider(area.SpawnBoxCollider, area.SpawnOnBoxColliderBottom);
                    Quaternion rotation = randomRotationY
                        ? Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f)
                        : transform.rotation;

                    GameObject enemy = Instantiate(prefab, position, rotation, transform);
                    float scale = UnityEngine.Random.Range(randomScale.x, randomScale.y);
                    enemy.transform.localScale = Vector3.one * Mathf.Max(0.01f, scale);
                    RandomizeAnimatedEnemyAnimators(enemy);
                    spawnedAnimatedEnemies.Add(enemy);
                }
            }
        }

        private void UpdateAnimatedEnemyFacing()
        {
            if (!animatedEnemiesFaceTarget || faceTarget == null || spawnedAnimatedEnemies.Count == 0)
            {
                return;
            }

            for (int i = spawnedAnimatedEnemies.Count - 1; i >= 0; i--)
            {
                GameObject enemy = spawnedAnimatedEnemies[i];
                if (enemy == null)
                {
                    spawnedAnimatedEnemies.RemoveAt(i);
                    continue;
                }

                Vector3 direction = faceTarget.position - enemy.transform.position;
                direction.y = 0f;
                if (direction.sqrMagnitude <= 0.0001f)
                {
                    continue;
                }

                Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, Vector3.up) * Quaternion.Euler(0f, faceYawOffset, 0f);
                enemy.transform.rotation = animatedEnemyTurnSpeed <= 0f
                    ? targetRotation
                    : Quaternion.RotateTowards(enemy.transform.rotation, targetRotation, animatedEnemyTurnSpeed * Time.deltaTime);
            }
        }

        private void RandomizeAnimatedEnemyAnimators(GameObject enemy)
        {
            if (!randomizeAnimatedAnimatorTime || enemy == null)
            {
                return;
            }

            Animator[] animators = enemy.GetComponentsInChildren<Animator>();
            for (int animatorIndex = 0; animatorIndex < animators.Length; animatorIndex++)
            {
                Animator animator = animators[animatorIndex];
                if (animator == null || animator.runtimeAnimatorController == null || animator.layerCount == 0)
                {
                    continue;
                }

                animator.Update(0f);
                for (int layerIndex = 0; layerIndex < animator.layerCount; layerIndex++)
                {
                    AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(layerIndex);
                    if (stateInfo.fullPathHash == 0)
                    {
                        continue;
                    }

                    animator.Play(stateInfo.fullPathHash, layerIndex, UnityEngine.Random.value);
                }

                animator.Update(0f);
            }
        }

        private void ClearSpawnedAnimatedEnemies()
        {
            for (int i = spawnedAnimatedEnemies.Count - 1; i >= 0; i--)
            {
                GameObject enemy = spawnedAnimatedEnemies[i];
                if (enemy == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    Destroy(enemy);
                }
                else
                {
                    DestroyImmediate(enemy);
                }
            }

            spawnedAnimatedEnemies.Clear();
        }

        private static Vector3 GetRandomWorldPositionInBoxCollider(BoxCollider boxCollider, bool onBottomPlane)
        {
            Vector3 halfSize = boxCollider.size * 0.5f;
            Vector3 colliderLocalPosition = boxCollider.center + new Vector3(
                UnityEngine.Random.Range(-halfSize.x, halfSize.x),
                onBottomPlane ? -halfSize.y : UnityEngine.Random.Range(-halfSize.y, halfSize.y),
                UnityEngine.Random.Range(-halfSize.z, halfSize.z));

            return boxCollider.transform.TransformPoint(colliderLocalPosition);
        }

        private BoxCollider SelectSpawnBoxCollider()
        {
            float totalArea = 0f;

            for (int i = 0; i < spawnBoxColliders.Count; i++)
            {
                BoxCollider spawnBoxCollider = spawnBoxColliders[i];
                if (spawnBoxCollider == null)
                {
                    continue;
                }

                totalArea += GetBoxColliderFootprintArea(spawnBoxCollider);
            }

            if (totalArea <= 0f)
            {
                return null;
            }

            float targetArea = UnityEngine.Random.Range(0f, totalArea);
            float cumulativeArea = 0f;

            for (int i = 0; i < spawnBoxColliders.Count; i++)
            {
                BoxCollider spawnBoxCollider = spawnBoxColliders[i];
                if (spawnBoxCollider == null)
                {
                    continue;
                }

                cumulativeArea += GetBoxColliderFootprintArea(spawnBoxCollider);
                if (targetArea <= cumulativeArea)
                {
                    return spawnBoxCollider;
                }
            }

            return null;
        }

        private static float GetBoxColliderFootprintArea(BoxCollider spawnBoxCollider)
        {
            Vector3 scaledSize = Vector3.Scale(spawnBoxCollider.size, spawnBoxCollider.transform.lossyScale);
            return Mathf.Abs(scaledSize.x * scaledSize.z);
        }

        private Vector3 GetCirclePosition(int index, int count)
        {
            float angle = index * Mathf.PI * 2f / Mathf.Max(1, count);
            float radius = circleRadius * Mathf.Sqrt(UnityEngine.Random.value);
            return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        private Vector3 GetRectanglePosition()
        {
            float x = UnityEngine.Random.Range(-rectangleSize.x * 0.5f, rectangleSize.x * 0.5f);
            float z = UnityEngine.Random.Range(-rectangleSize.y * 0.5f, rectangleSize.y * 0.5f);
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

        private void DestroyRuntimeMaterials()
        {
            if (!Application.isPlaying)
            {
                runtimeVisuals.Clear();
                return;
            }

            for (int i = 0; i < runtimeVisuals.Count; i++)
            {
                Material materialToDestroy = runtimeVisuals[i].Material;
                if (materialToDestroy != null)
                {
                    Destroy(materialToDestroy);
                }
            }

            runtimeVisuals.Clear();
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
            public int VisualIndex;
            public Vector3 LocalPosition;
            public Quaternion BaseRotation;
            public float Scale;
            public float Phase;
            public bool Alive;
        }
    }
}
