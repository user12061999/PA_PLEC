using UnityEngine;

namespace EnemyPerformanceTools
{
    /// <summary>
    /// Put this on each enemy root. It lets a central manager lower Animator update rate
    /// for less important enemies while keeping the enemy visible.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyAnimationBudgetAgent : MonoBehaviour
    {
        [Header("Auto Cache")]
        [SerializeField] private bool cacheChildrenOnAwake = true;
        [SerializeField] private Animator[] animators;
        [SerializeField] private Renderer[] renderers;

        [Header("Optional Logic Throttle")]
        [Tooltip("Optional scripts such as AI/targeting scripts. These are enabled only on logic ticks when logic FPS is lower than the game FPS.")]
        [SerializeField] private MonoBehaviour[] scriptsToThrottle;

        private bool useManualAnimator;
        private bool pauseAnimator;
        private float animationStep = 1f / 30f;
        private float animationAccumulator;

        private int logicFrameInterval = 1;
        private int logicFrameOffset;

        public Renderer[] Renderers => renderers;
        public Vector3 WorldPosition => transform.position;

        private void Awake()
        {
            if (cacheChildrenOnAwake)
            {
                CacheChildren();
            }

            logicFrameOffset = Random.Range(0, 16);
        }

        private void OnEnable()
        {
            EnemyCrowdPerformanceManager.Register(this);
        }

        private void OnDisable()
        {
            EnemyCrowdPerformanceManager.Unregister(this);
        }

        private void Update()
        {
            TickManualAnimator();
            TickLogicThrottle();
        }

        [ContextMenu("Cache Children")]
        public void CacheChildren()
        {
            animators = GetComponentsInChildren<Animator>(true);
            renderers = GetComponentsInChildren<Renderer>(true);
        }

        public bool IsVisibleByAnyRenderer()
        {
            if (renderers == null || renderers.Length == 0)
            {
                return true;
            }

            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].isVisible)
                {
                    return true;
                }
            }

            return false;
        }

        public void ApplyBudget(int animationFps, int logicFps, bool visible)
        {
            SetRenderersVisible(visible);

            if (!visible || animationFps <= 0)
            {
                pauseAnimator = true;
                useManualAnimator = false;
                SetAnimatorsEnabled(false);
            }
            else if (animationFps >= 55)
            {
                pauseAnimator = false;
                useManualAnimator = false;
                SetAnimatorsEnabled(true);
            }
            else
            {
                pauseAnimator = false;
                useManualAnimator = true;
                animationStep = 1f / Mathf.Max(1, animationFps);
                SetAnimatorsEnabled(false);
            }

            if (logicFps <= 0)
            {
                logicFrameInterval = int.MaxValue;
            }
            else if (logicFps >= 55)
            {
                logicFrameInterval = 1;
            }
            else
            {
                logicFrameInterval = Mathf.Max(1, Mathf.RoundToInt(60f / logicFps));
            }
        }

        private void TickManualAnimator()
        {
            if (pauseAnimator || !useManualAnimator || animators == null || animators.Length == 0)
            {
                return;
            }

            animationAccumulator += Time.deltaTime;
            if (animationAccumulator < animationStep)
            {
                return;
            }

            float delta = animationAccumulator;
            animationAccumulator = 0f;

            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null)
                {
                    animators[i].Update(delta);
                }
            }
        }

        private void TickLogicThrottle()
        {
            if (scriptsToThrottle == null || scriptsToThrottle.Length == 0)
            {
                return;
            }

            bool shouldRun = logicFrameInterval <= 1 ||
                             (Time.frameCount + logicFrameOffset) % logicFrameInterval == 0;

            for (int i = 0; i < scriptsToThrottle.Length; i++)
            {
                if (scriptsToThrottle[i] != null)
                {
                    scriptsToThrottle[i].enabled = shouldRun;
                }
            }
        }

        private void SetAnimatorsEnabled(bool enabled)
        {
            if (animators == null)
            {
                return;
            }

            for (int i = 0; i < animators.Length; i++)
            {
                if (animators[i] != null)
                {
                    animators[i].enabled = enabled;
                }
            }
        }

        private void SetRenderersVisible(bool visible)
        {
            if (renderers == null)
            {
                return;
            }

            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].enabled = visible;
                }
            }
        }
    }
}
