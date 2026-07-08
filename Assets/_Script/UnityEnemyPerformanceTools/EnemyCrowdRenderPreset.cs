using UnityEngine;

namespace EnemyPerformanceTools
{
    [CreateAssetMenu(
        fileName = "EnemyCrowdRenderPreset",
        menuName = "Enemy Performance Tools/Crowd Render Preset")]
    public sealed class EnemyCrowdRenderPreset : ScriptableObject
    {
        [SerializeField] private GameObject sourcePrefab;
        [SerializeField] private Mesh mesh;
        [SerializeField] private Material material;

        public GameObject SourcePrefab => sourcePrefab;
        public Mesh Mesh => mesh;
        public Material Material => material;

        public void SetData(GameObject prefab, Mesh bakedMesh, Material bakedMaterial)
        {
            sourcePrefab = prefab;
            mesh = bakedMesh;
            material = bakedMaterial;
        }
    }
}
