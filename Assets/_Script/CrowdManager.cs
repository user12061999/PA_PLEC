using System;
using System.Collections.Generic;
using UnityEngine;

public class CrowdManager : MonoBehaviour
{
    [Serializable]
    public class CrowdAgent
    {
        public GameObject root;
        public Animator animator;
        public SkinnedMeshRenderer[] skinnedMeshes;
        public Renderer[] extraRenderers;

        [NonSerialized] public Transform cachedTransform;
        [NonSerialized] public CrowdState currentState = CrowdState.Unknown;
    }

    public enum CrowdState
    {
        Unknown = -1,
        Full = 0,
        Reduced = 1,
        Culled = 2
    }

    [Header("Target")]
    public Transform focusTarget;
    public bool fallbackToMainCamera = true;

    [Header("Discovery")]
    public bool autoCollectChildrenOnStart = true;
    public bool includeInactiveChildren = true;
    public List<CrowdAgent> agents = new List<CrowdAgent>();

    [Header("Tick")]
    [Min(0.05f)] public float updateInterval = 0.15f;
    [Min(1)] public int agentsPerTick = 12;

    [Header("Distance")]
    [Min(0f)] public float fullAnimationDistance = 8f;
    [Min(0f)] public float reducedAnimationDistance = 16f;
    [Min(0f)] public float visibleDistance = 24f;

    [Header("Animation")]
    public float fullAnimationSpeed = 1f;
    public float reducedAnimationSpeed = 0.35f;
    public AnimatorCullingMode animatorCullingMode = AnimatorCullingMode.CullUpdateTransforms;

    [Header("Facing")]
    public bool faceTarget = true;
    public bool faceTargetOnlyWhenAnimated = true;
    [Min(0f)] public float turnSpeed = 360f;

    [Header("Renderer")]
    public bool disableFarRenderers = false;
    public bool disableShadowsForManagedAgents = true;
    public bool disableMotionVectorsForSkinnedMeshes = true;

    private float _nextUpdateTime;
    private int _nextAgentIndex;
    private Transform _cachedFallbackTarget;

    private void Start()
    {
        if (autoCollectChildrenOnStart)
        {
            CollectChildren();
        }

        CacheTarget();
        PrepareAgents();
        ApplyAllAgentsImmediately();
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < _nextUpdateTime)
        {
            return;
        }

        _nextUpdateTime = Time.unscaledTime + updateInterval;

        if (!TryGetFocusTarget(out Transform target))
        {
            return;
        }

        if (agents.Count == 0)
        {
            return;
        }

        int processedCount = Mathf.Min(agentsPerTick, agents.Count);
        Vector3 targetPosition = target.position;

        for (int i = 0; i < processedCount; i++)
        {
            if (_nextAgentIndex >= agents.Count)
            {
                _nextAgentIndex = 0;
            }

            CrowdAgent agent = agents[_nextAgentIndex];
            _nextAgentIndex++;

            if (agent == null || agent.root == null)
            {
                continue;
            }

            if (agent.cachedTransform == null)
            {
                agent.cachedTransform = agent.root.transform;
            }

            float sqrDistance = (agent.cachedTransform.position - targetPosition).sqrMagnitude;
            CrowdState nextState = EvaluateState(sqrDistance);
            ApplyState(agent, nextState);
            UpdateFacing(agent, targetPosition, nextState);
        }
    }

    [ContextMenu("Collect Children")]
    public void CollectChildren()
    {
        agents.Clear();

        Animator[] childAnimators = GetComponentsInChildren<Animator>(includeInactiveChildren);
        for (int i = 0; i < childAnimators.Length; i++)
        {
            Animator animator = childAnimators[i];
            if (animator == null)
            {
                continue;
            }

            CrowdAgent agent = new CrowdAgent
            {
                root = animator.gameObject,
                animator = animator,
                skinnedMeshes = animator.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactiveChildren),
                extraRenderers = CollectNonSkinnedRenderers(animator.gameObject)
            };

            agents.Add(agent);
        }
    }

    [ContextMenu("Prepare Agents")]
    public void PrepareAgents()
    {
        for (int i = 0; i < agents.Count; i++)
        {
            CrowdAgent agent = agents[i];
            if (agent == null || agent.root == null)
            {
                continue;
            }

            agent.cachedTransform = agent.root.transform;

            if (agent.animator == null)
            {
                agent.animator = agent.root.GetComponent<Animator>();
            }

            if ((agent.skinnedMeshes == null || agent.skinnedMeshes.Length == 0) && agent.root != null)
            {
                agent.skinnedMeshes = agent.root.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactiveChildren);
            }

            if ((agent.extraRenderers == null || agent.extraRenderers.Length == 0) && agent.root != null)
            {
                agent.extraRenderers = CollectNonSkinnedRenderers(agent.root);
            }

            if (agent.animator != null)
            {
                agent.animator.cullingMode = animatorCullingMode;
                agent.animator.applyRootMotion = false;
            }

            if (agent.skinnedMeshes != null)
            {
                for (int meshIndex = 0; meshIndex < agent.skinnedMeshes.Length; meshIndex++)
                {
                    SkinnedMeshRenderer mesh = agent.skinnedMeshes[meshIndex];
                    if (mesh == null)
                    {
                        continue;
                    }

                    if (disableShadowsForManagedAgents)
                    {
                        mesh.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        mesh.receiveShadows = false;
                    }

                    if (disableMotionVectorsForSkinnedMeshes)
                    {
                        mesh.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    }
                }
            }

            if (disableShadowsForManagedAgents && agent.extraRenderers != null)
            {
                for (int rendererIndex = 0; rendererIndex < agent.extraRenderers.Length; rendererIndex++)
                {
                    Renderer cachedRenderer = agent.extraRenderers[rendererIndex];
                    if (cachedRenderer == null)
                    {
                        continue;
                    }

                    cachedRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    cachedRenderer.receiveShadows = false;
                }
            }

            agent.currentState = CrowdState.Unknown;
        }
    }

    [ContextMenu("Apply All Agents Immediately")]
    public void ApplyAllAgentsImmediately()
    {
        if (!TryGetFocusTarget(out Transform target))
        {
            return;
        }

        Vector3 targetPosition = target.position;

        for (int i = 0; i < agents.Count; i++)
        {
            CrowdAgent agent = agents[i];
            if (agent == null || agent.root == null)
            {
                continue;
            }

            if (agent.cachedTransform == null)
            {
                agent.cachedTransform = agent.root.transform;
            }

            float sqrDistance = (agent.cachedTransform.position - targetPosition).sqrMagnitude;
            CrowdState nextState = EvaluateState(sqrDistance);
            ApplyState(agent, nextState, true);
            UpdateFacing(agent, targetPosition, nextState, true);
        }
    }

    private CrowdState EvaluateState(float sqrDistance)
    {
        float fullDistanceSqr = fullAnimationDistance * fullAnimationDistance;
        if (sqrDistance <= fullDistanceSqr)
        {
            return CrowdState.Full;
        }

        float reducedDistanceSqr = reducedAnimationDistance * reducedAnimationDistance;
        if (sqrDistance <= reducedDistanceSqr)
        {
            return CrowdState.Reduced;
        }

        float visibleDistanceSqr = visibleDistance * visibleDistance;
        if (sqrDistance <= visibleDistanceSqr)
        {
            return CrowdState.Culled;
        }

        return CrowdState.Culled;
    }

    private void ApplyState(CrowdAgent agent, CrowdState nextState, bool forceApply = false)
    {
        if (!forceApply && agent.currentState == nextState)
        {
            return;
        }

        if (agent.animator != null)
        {
            switch (nextState)
            {
                case CrowdState.Full:
                    agent.animator.enabled = true;
                    agent.animator.speed = fullAnimationSpeed;
                    break;
                case CrowdState.Reduced:
                    agent.animator.enabled = true;
                    agent.animator.speed = reducedAnimationSpeed;
                    break;
                default:
                    agent.animator.enabled = false;
                    break;
            }
        }

        if (disableFarRenderers)
        {
            bool shouldRender = nextState != CrowdState.Culled;
            SetRendererState(agent.skinnedMeshes, shouldRender);
            SetRendererState(agent.extraRenderers, shouldRender);
        }

        agent.currentState = nextState;
    }

    private void UpdateFacing(CrowdAgent agent, Vector3 targetPosition, CrowdState state, bool forceApply = false)
    {
        if (!faceTarget || agent == null || agent.cachedTransform == null)
        {
            return;
        }

        if (faceTargetOnlyWhenAnimated && state == CrowdState.Culled)
        {
            return;
        }

        Vector3 lookDirection = targetPosition - agent.cachedTransform.position;
        lookDirection.y = 0f;

        if (lookDirection.sqrMagnitude <= 0.0001f)
        {
            return;
        }

        Quaternion targetRotation = Quaternion.LookRotation(lookDirection.normalized, Vector3.up);
        if (forceApply || turnSpeed <= 0f)
        {
            agent.cachedTransform.rotation = targetRotation;
            return;
        }

        float maxDegreesDelta = turnSpeed * updateInterval;
        agent.cachedTransform.rotation = Quaternion.RotateTowards(
            agent.cachedTransform.rotation,
            targetRotation,
            maxDegreesDelta
        );
    }

    private bool TryGetFocusTarget(out Transform target)
    {
        if (focusTarget != null)
        {
            target = focusTarget;
            return true;
        }

        if (fallbackToMainCamera)
        {
            CacheTarget();
        }

        target = _cachedFallbackTarget;
        return target != null;
    }

    private void CacheTarget()
    {
        if (_cachedFallbackTarget == null && Camera.main != null)
        {
            _cachedFallbackTarget = Camera.main.transform;
        }
    }

    private static Renderer[] CollectNonSkinnedRenderers(GameObject root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        List<Renderer> result = new List<Renderer>(renderers.Length);

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] is SkinnedMeshRenderer)
            {
                continue;
            }

            result.Add(renderers[i]);
        }

        return result.ToArray();
    }

    private static void SetRendererState(Renderer[] renderers, bool isEnabled)
    {
        if (renderers == null)
        {
            return;
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null)
            {
                continue;
            }

            renderers[i].enabled = isEnabled;
        }
    }
}
