using UnityEngine;

namespace EnemyPerformanceTools
{
    /// <summary>
    /// Optional global frame-rate cap. This can reduce heat/CPU usage, but the main
    /// optimization for crowded enemies should still be Animator throttling.
    /// </summary>
    public sealed class WebGLFrameRateSetter : MonoBehaviour
    {
        [SerializeField] private int targetFrameRate = 30;

        private void Awake()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = targetFrameRate;
        }
    }
}
