using System.IO;
using UnityEditor;
using UnityEngine;

namespace EnemyPerformanceTools.Editor
{
    public sealed class EnemyCrowdMeshBakerWindow : EditorWindow
    {
        private const string DefaultOutputFolder = "Assets/Generated/EnemyPerformanceTools";

        [SerializeField] private GameObject sourcePrefab;
        [SerializeField] private string outputFolder = DefaultOutputFolder;
        [SerializeField] private bool duplicateMaterialAsset = true;
        [SerializeField] private EnemyGpuInstancedCrowdRenderer targetRenderer;

        [MenuItem("Tools/Enemy Performance Tools/Crowd Mesh Baker")]
        private static void OpenWindow()
        {
            GetWindow<EnemyCrowdMeshBakerWindow>("Crowd Mesh Baker");
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Source", EditorStyles.boldLabel);
            sourcePrefab = (GameObject)EditorGUILayout.ObjectField("Visual Prefab", sourcePrefab, typeof(GameObject), false);
            targetRenderer = (EnemyGpuInstancedCrowdRenderer)EditorGUILayout.ObjectField("Apply To Renderer", targetRenderer, typeof(EnemyGpuInstancedCrowdRenderer), true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
            outputFolder = EditorGUILayout.TextField("Output Folder", outputFolder);
            duplicateMaterialAsset = EditorGUILayout.Toggle("Duplicate Material", duplicateMaterialAsset);

            using (new EditorGUI.DisabledScope(sourcePrefab == null))
            {
                if (GUILayout.Button("Bake Crowd Assets"))
                {
                    BakeCrowdAssets();
                }
            }
        }

        private void BakeCrowdAssets()
        {
            if (sourcePrefab == null)
            {
                ShowNotification(new GUIContent("Assign a prefab first."));
                return;
            }

            string normalizedFolder = NormalizeFolder(outputFolder);
            EnsureFolderExists(normalizedFolder);

            GameObject temp = Instantiate(sourcePrefab);
            temp.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                temp.SetActive(true);
                PreparePrefabPose(temp);

                SkinnedMeshRenderer skinnedMeshRenderer = temp.GetComponentInChildren<SkinnedMeshRenderer>();
                MeshFilter meshFilter = temp.GetComponentInChildren<MeshFilter>();
                Mesh bakedMesh = null;
                Material material = null;

                if (skinnedMeshRenderer != null)
                {
                    bakedMesh = BakeSkinnedMesh(skinnedMeshRenderer, sourcePrefab.name);
                    material = skinnedMeshRenderer.sharedMaterial;
                }
                else if (meshFilter != null)
                {
                    bakedMesh = Instantiate(meshFilter.sharedMesh);
                    bakedMesh.name = $"{sourcePrefab.name}_StaticMesh";

                    MeshRenderer meshRenderer = temp.GetComponentInChildren<MeshRenderer>();
                    if (meshRenderer != null)
                    {
                        material = meshRenderer.sharedMaterial;
                    }
                }

                if (bakedMesh == null || material == null)
                {
                    Debug.LogError($"Could not extract a mesh/material from prefab {sourcePrefab.name}.", sourcePrefab);
                    return;
                }

                string baseName = SanitizeFileName(sourcePrefab.name);
                string meshPath = AssetDatabase.GenerateUniqueAssetPath($"{normalizedFolder}/{baseName}_CrowdMesh.asset");
                AssetDatabase.CreateAsset(bakedMesh, meshPath);
                Mesh meshAsset = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);

                Material materialAsset = material;
                if (duplicateMaterialAsset)
                {
                    materialAsset = new Material(material);
                    materialAsset.name = $"{sourcePrefab.name}_CrowdMaterial";
                    string materialPath = AssetDatabase.GenerateUniqueAssetPath($"{normalizedFolder}/{baseName}_CrowdMaterial.mat");
                    AssetDatabase.CreateAsset(materialAsset, materialPath);
                    materialAsset = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                }

                EnemyCrowdRenderPreset preset = CreatePresetAsset(normalizedFolder, baseName, sourcePrefab, meshAsset, materialAsset);

                if (targetRenderer != null)
                {
                    ApplyPresetToRenderer(targetRenderer, preset);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Selection.activeObject = preset;
                EditorGUIUtility.PingObject(preset);

                Debug.Log($"Created crowd preset for {sourcePrefab.name} at {AssetDatabase.GetAssetPath(preset)}.", preset);
            }
            finally
            {
                DestroyImmediate(temp);
            }
        }

        private static Mesh BakeSkinnedMesh(SkinnedMeshRenderer skinnedMeshRenderer, string prefabName)
        {
            Mesh bakedMesh = new Mesh
            {
                name = $"{prefabName}_BakedPose"
            };

            skinnedMeshRenderer.BakeMesh(bakedMesh);
            return bakedMesh;
        }

        private static void PreparePrefabPose(GameObject instance)
        {
            Animator animator = instance.GetComponentInChildren<Animator>();
            if (animator == null)
            {
                return;
            }

            animator.Rebind();
            animator.Update(0f);
        }

        private static EnemyCrowdRenderPreset CreatePresetAsset(string folder, string baseName, GameObject prefab, Mesh mesh, Material material)
        {
            EnemyCrowdRenderPreset preset = CreateInstance<EnemyCrowdRenderPreset>();
            preset.name = $"{baseName}_CrowdPreset";
            preset.SetData(prefab, mesh, material);

            string presetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{baseName}_CrowdPreset.asset");
            AssetDatabase.CreateAsset(preset, presetPath);
            return AssetDatabase.LoadAssetAtPath<EnemyCrowdRenderPreset>(presetPath);
        }

        private static void ApplyPresetToRenderer(EnemyGpuInstancedCrowdRenderer renderer, EnemyCrowdRenderPreset preset)
        {
            SerializedObject serializedObject = new SerializedObject(renderer);
            SerializedProperty visualSourcesProperty = serializedObject.FindProperty("visualSources");
            int newIndex = visualSourcesProperty.arraySize;
            visualSourcesProperty.InsertArrayElementAtIndex(newIndex);

            SerializedProperty visualSourceProperty = visualSourcesProperty.GetArrayElementAtIndex(newIndex);
            visualSourceProperty.FindPropertyRelative("renderPreset").objectReferenceValue = preset;
            visualSourceProperty.FindPropertyRelative("visualPrefab").objectReferenceValue = preset.SourcePrefab;
            visualSourceProperty.FindPropertyRelative("mesh").objectReferenceValue = preset.Mesh;
            visualSourceProperty.FindPropertyRelative("material").objectReferenceValue = preset.Material;

            if (newIndex == 0)
            {
                serializedObject.FindProperty("renderPreset").objectReferenceValue = preset;
                serializedObject.FindProperty("mesh").objectReferenceValue = preset.Mesh;
                serializedObject.FindProperty("material").objectReferenceValue = preset.Material;
            }

            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(renderer);
        }

        private static string NormalizeFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return DefaultOutputFolder;
            }

            string normalized = folder.Replace("\\", "/").TrimEnd('/');
            return normalized.StartsWith("Assets") ? normalized : $"{DefaultOutputFolder}";
        }

        private static void EnsureFolderExists(string folder)
        {
            string[] parts = folder.Split('/');
            string current = parts[0];

            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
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
    }
}
