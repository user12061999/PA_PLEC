using UnityEngine;

namespace EnemyPerformanceTools
{
    public sealed class AutoDisableAfterSeconds : MonoBehaviour
    {
        [SerializeField] private float duration = 1f;

        private float disableTime;

        public static void AttachOrRestart(GameObject target, float activeTime)
        {
            if (target == null)
            {
                return;
            }

            AutoDisableAfterSeconds autoDisable = target.GetComponent<AutoDisableAfterSeconds>();
            if (autoDisable == null)
            {
                autoDisable = target.AddComponent<AutoDisableAfterSeconds>();
            }

            autoDisable.Restart(activeTime);
        }

        public void Restart(float activeTime)
        {
            duration = Mathf.Max(0f, activeTime);
            disableTime = Time.time + duration;
            enabled = true;
        }

        private void OnEnable()
        {
            disableTime = Time.time + Mathf.Max(0f, duration);
        }

        private void Update()
        {
            if (Time.time < disableTime)
            {
                return;
            }

            gameObject.SetActive(false);
        }
    }
}
