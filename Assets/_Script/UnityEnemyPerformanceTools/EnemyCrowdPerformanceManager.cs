using System.Collections.Generic;
using UnityEngine;

namespace EnemyPerformanceTools
{
    /// <summary>
    /// Assigns animation budgets to visible enemies. Useful for WebGL scenes with many
    /// SkinnedMeshRenderer enemies near the camera.
    /// </summary>
    public sealed class EnemyCrowdPerformanceManager : MonoBehaviour
    {
        private static readonly List<EnemyAnimationBudgetAgent> RegisteredAgents = new List<EnemyAnimationBudgetAgent>(256);

        [Header("Camera")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private bool useScreenCenterPriority = true;

        [Header("Animation Budget")]
        [Tooltip("Enemies closest to the screen center. They use normal Unity Animator updates.")]
        [SerializeField] private int fullAnimationCount = 18;
        [Tooltip("Enemies after the full group. They use manual Animator updates at mediumAnimationFps.")]
        [SerializeField] private int mediumAnimationCount = 42;
        [SerializeField] private int mediumAnimationFps = 20;
        [SerializeField] private int lowAnimationFps = 8;
        [SerializeField] private int invisibleAnimationFps = 0;

        [Header("Optional Logic Budget")]
        [SerializeField] private int fullLogicFps = 60;
        [SerializeField] private int mediumLogicFps = 20;
        [SerializeField] private int lowLogicFps = 10;
        [SerializeField] private int invisibleLogicFps = 0;

        [Header("Refresh")]
        [Tooltip("How often the manager re-sorts enemies into quality groups.")]
        [SerializeField] private float rebudgetInterval = 0.25f;
        [SerializeField] private bool hideEnemiesOutsideCamera = false;

        private readonly List<ScoredAgent> scoredAgents = new List<ScoredAgent>(256);
        private float nextRebudgetTime;

        public static void Register(EnemyAnimationBudgetAgent agent)
        {
            if (agent != null && !RegisteredAgents.Contains(agent))
            {
                RegisteredAgents.Add(agent);
            }
        }

        public static void Unregister(EnemyAnimationBudgetAgent agent)
        {
            RegisteredAgents.Remove(agent);
        }

        private void Awake()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < nextRebudgetTime)
            {
                return;
            }

            nextRebudgetTime = Time.unscaledTime + Mathf.Max(0.02f, rebudgetInterval);
            Rebudget();
        }

        [ContextMenu("Rebudget Now")]
        public void Rebudget()
        {
            if (targetCamera == null)
            {
                targetCamera = Camera.main;
            }

            scoredAgents.Clear();

            for (int i = RegisteredAgents.Count - 1; i >= 0; i--)
            {
                EnemyAnimationBudgetAgent agent = RegisteredAgents[i];
                if (agent == null)
                {
                    RegisteredAgents.RemoveAt(i);
                    continue;
                }

                bool insideCamera = IsInsideCamera(agent.WorldPosition);
                bool rendererVisible = agent.IsVisibleByAnyRenderer();
                bool visible = insideCamera && rendererVisible;

                if (!visible && hideEnemiesOutsideCamera)
                {
                    agent.ApplyBudget(invisibleAnimationFps, invisibleLogicFps, false);
                    continue;
                }

                float score = CalculatePriorityScore(agent.WorldPosition, insideCamera);
                scoredAgents.Add(new ScoredAgent(agent, score, visible));
            }

            scoredAgents.Sort((a, b) => b.Score.CompareTo(a.Score));

            for (int i = 0; i < scoredAgents.Count; i++)
            {
                EnemyAnimationBudgetAgent agent = scoredAgents[i].Agent;

                if (!scoredAgents[i].Visible)
                {
                    agent.ApplyBudget(invisibleAnimationFps, invisibleLogicFps, true);
                }
                else if (i < fullAnimationCount)
                {
                    agent.ApplyBudget(60, fullLogicFps, true);
                }
                else if (i < fullAnimationCount + mediumAnimationCount)
                {
                    agent.ApplyBudget(mediumAnimationFps, mediumLogicFps, true);
                }
                else
                {
                    agent.ApplyBudget(lowAnimationFps, lowLogicFps, true);
                }
            }
        }

        private bool IsInsideCamera(Vector3 worldPosition)
        {
            if (targetCamera == null)
            {
                return true;
            }

            Vector3 viewportPoint = targetCamera.WorldToViewportPoint(worldPosition);
            return viewportPoint.z > 0f &&
                   viewportPoint.x >= 0f && viewportPoint.x <= 1f &&
                   viewportPoint.y >= 0f && viewportPoint.y <= 1f;
        }

        private float CalculatePriorityScore(Vector3 worldPosition, bool insideCamera)
        {
            if (targetCamera == null)
            {
                return insideCamera ? 1f : 0f;
            }

            Vector3 viewportPoint = targetCamera.WorldToViewportPoint(worldPosition);

            if (useScreenCenterPriority)
            {
                Vector2 fromCenter = new Vector2(viewportPoint.x - 0.5f, viewportPoint.y - 0.5f);
                float centerScore = 1f - Mathf.Clamp01(fromCenter.magnitude * 2f);
                float depthScore = 1f / Mathf.Max(1f, viewportPoint.z);
                return (insideCamera ? 10f : 0f) + centerScore * 5f + depthScore;
            }

            return (insideCamera ? 10f : 0f) + 1f / Mathf.Max(1f, viewportPoint.z);
        }

        private struct ScoredAgent
        {
            public readonly EnemyAnimationBudgetAgent Agent;
            public readonly float Score;
            public readonly bool Visible;

            public ScoredAgent(EnemyAnimationBudgetAgent agent, float score, bool visible)
            {
                Agent = agent;
                Score = score;
                Visible = visible;
            }
        }
    }
}
