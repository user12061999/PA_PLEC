using System.Collections.Generic;
using UnityEngine;

namespace EnemyPerformanceTools
{
    public sealed class CrowdBulletProjectile : MonoBehaviour
    {
        [SerializeField] private float speed = 30f;
        [SerializeField] private float maxDistance = 50f;
        [SerializeField] private float lifeTime = 3f;
        [SerializeField] private bool destroyOnHit = true;
        [SerializeField] private LayerMask obstacleMask = ~0;
        [SerializeField] private QueryTriggerInteraction obstacleTriggerInteraction = QueryTriggerInteraction.Ignore;
        [SerializeField] private GameObject wallImpactEffectPrefab;
        [SerializeField] private float wallImpactActiveTime = 1f;
        [SerializeField] private List<EnemyGpuInstancedCrowdRenderer> enemyRenderers = new List<EnemyGpuInstancedCrowdRenderer>();
        [SerializeField] private List<Collider> additionalTargetColliders = new List<Collider>();
        [SerializeField] private QueryTriggerInteraction targetTriggerInteraction = QueryTriggerInteraction.Collide;

        private Vector3 direction = Vector3.forward;
        private Vector3 startPosition;
        private float spawnTime;
        private bool initialized;

        public void Initialize(
            Vector3 shootDirection,
            float projectileSpeed,
            float projectileMaxDistance,
            IReadOnlyList<EnemyGpuInstancedCrowdRenderer> targets,
            IReadOnlyList<Collider> targetColliders,
            QueryTriggerInteraction projectileTargetTriggerInteraction,
            LayerMask projectileObstacleMask,
            QueryTriggerInteraction projectileObstacleTriggerInteraction,
            GameObject projectileWallImpactEffectPrefab,
            float projectileWallImpactActiveTime)
        {
            direction = shootDirection.sqrMagnitude > 0.0001f ? shootDirection.normalized : transform.forward;
            speed = projectileSpeed;
            maxDistance = projectileMaxDistance;
            targetTriggerInteraction = projectileTargetTriggerInteraction;
            obstacleMask = projectileObstacleMask;
            obstacleTriggerInteraction = projectileObstacleTriggerInteraction;
            wallImpactEffectPrefab = projectileWallImpactEffectPrefab;
            wallImpactActiveTime = projectileWallImpactActiveTime;
            startPosition = transform.position;
            spawnTime = Time.time;
            initialized = true;

            enemyRenderers.Clear();
            additionalTargetColliders.Clear();

            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (targets[i] != null)
                    {
                        enemyRenderers.Add(targets[i]);
                    }
                }
            }

            if (targetColliders == null)
            {
                return;
            }

            for (int i = 0; i < targetColliders.Count; i++)
            {
                if (targetColliders[i] != null)
                {
                    additionalTargetColliders.Add(targetColliders[i]);
                }
            }
        }

        private void Start()
        {
            if (initialized)
            {
                return;
            }

            direction = transform.forward.normalized;
            startPosition = transform.position;
            spawnTime = Time.time;
            initialized = true;
        }

        private void Update()
        {
            Vector3 previousPosition = transform.position;
            Vector3 nextPosition = previousPosition + direction * (speed * Time.deltaTime);
            Vector3 segment = nextPosition - previousPosition;
            float segmentDistance = segment.magnitude;

            if (segmentDistance <= 0.0001f)
            {
                return;
            }

            Ray segmentRay = new Ray(previousPosition, segment / segmentDistance);
            bool hitObstacle = TryGetObstacleHit(segmentRay, segmentDistance, out RaycastHit obstacleHit);
            float crowdCheckDistance = hitObstacle ? obstacleHit.distance : segmentDistance;

            if (TryHitTarget(segmentRay, crowdCheckDistance))
            {
                if (destroyOnHit)
                {
                    DeactivateProjectile();
                }

                return;
            }

            if (hitObstacle)
            {
                SpawnWallImpact(obstacleHit.point, obstacleHit.normal);
                if (destroyOnHit)
                {
                    DeactivateProjectile();
                }

                return;
            }

            transform.position = nextPosition;

            if ((transform.position - startPosition).sqrMagnitude >= maxDistance * maxDistance ||
                Time.time - spawnTime >= lifeTime)
            {
                DeactivateProjectile();
            }
        }

        private bool TryGetObstacleHit(Ray ray, float maxDistance, out RaycastHit nearestHit)
        {
            nearestHit = default;
            RaycastHit[] hits = Physics.RaycastAll(ray, maxDistance, obstacleMask, obstacleTriggerInteraction);
            bool found = false;
            float nearestDistance = maxDistance;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || IsAdditionalTargetCollider(hit.collider))
                {
                    continue;
                }

                if (hit.distance > nearestDistance)
                {
                    continue;
                }

                nearestHit = hit;
                nearestDistance = hit.distance;
                found = true;
            }

            return found;
        }

        private bool IsAdditionalTargetCollider(Collider hitCollider)
        {
            if (hitCollider == null)
            {
                return false;
            }

            for (int i = additionalTargetColliders.Count - 1; i >= 0; i--)
            {
                Collider targetCollider = additionalTargetColliders[i];
                if (targetCollider == null)
                {
                    additionalTargetColliders.RemoveAt(i);
                    continue;
                }

                if (targetCollider == hitCollider)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryHitTarget(Ray segmentRay, float segmentDistance)
        {
            bool foundCrowd = TryGetNearestCrowdHit(segmentRay, segmentDistance, out EnemyGpuInstancedCrowdRenderer.CrowdHit crowdHit);
            bool foundCollider = TryGetNearestAdditionalColliderHit(segmentRay, segmentDistance, out RaycastHit colliderHit);

            if (!foundCrowd && !foundCollider)
            {
                return false;
            }

            if (foundCollider && (!foundCrowd || colliderHit.distance <= crowdHit.Distance))
            {
                colliderHit.collider.gameObject.SetActive(false);
                return true;
            }

            return crowdHit.Renderer != null && crowdHit.Renderer.KillInstance(crowdHit.InstanceIndex);
        }

        private bool TryGetNearestCrowdHit(Ray segmentRay, float segmentDistance, out EnemyGpuInstancedCrowdRenderer.CrowdHit nearestHit)
        {
            nearestHit = default;
            bool found = false;

            for (int i = enemyRenderers.Count - 1; i >= 0; i--)
            {
                EnemyGpuInstancedCrowdRenderer renderer = enemyRenderers[i];
                if (renderer == null)
                {
                    enemyRenderers.RemoveAt(i);
                    continue;
                }

                if (segmentDistance <= 0.0001f)
                {
                    continue;
                }

                if (!renderer.TryGetNearestHit(segmentRay, segmentDistance, out EnemyGpuInstancedCrowdRenderer.CrowdHit hit))
                {
                    continue;
                }

                if (found && hit.Distance >= nearestHit.Distance)
                {
                    continue;
                }

                nearestHit = hit;
                found = true;
            }

            return found;
        }

        private bool TryGetNearestAdditionalColliderHit(Ray segmentRay, float segmentDistance, out RaycastHit nearestHit)
        {
            nearestHit = default;
            if (segmentDistance <= 0.0001f)
            {
                return false;
            }

            RaycastHit[] hits = Physics.RaycastAll(segmentRay, segmentDistance, ~0, targetTriggerInteraction);
            bool found = false;
            float nearestDistance = segmentDistance;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || !IsAdditionalTargetCollider(hit.collider))
                {
                    continue;
                }

                if (hit.distance > nearestDistance)
                {
                    continue;
                }

                nearestHit = hit;
                nearestDistance = hit.distance;
                found = true;
            }

            return found;
        }

        private void SpawnWallImpact(Vector3 position, Vector3 normal)
        {
            if (wallImpactEffectPrefab == null)
            {
                return;
            }

            Quaternion rotation = normal.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(normal, Vector3.up)
                : Quaternion.identity;
            GameObject wallImpact = Instantiate(wallImpactEffectPrefab, position, rotation);
            wallImpact.SetActive(true);
            AutoDisableAfterSeconds.AttachOrRestart(wallImpact, wallImpactActiveTime);
        }

        private void DeactivateProjectile()
        {
            gameObject.SetActive(false);
        }
    }
}
