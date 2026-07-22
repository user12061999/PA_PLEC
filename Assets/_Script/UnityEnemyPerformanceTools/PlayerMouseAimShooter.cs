using System.Collections.Generic;
using UnityEngine;

namespace EnemyPerformanceTools
{
    public sealed class PlayerMouseAimShooter : MonoBehaviour
    {
        [Header("Aim")]
        [SerializeField] private Transform yawRoot;
        [SerializeField] private Transform aimOriginPoint;
        [SerializeField] private Camera aimCamera;
        [SerializeField] private float turnSpeed = 720f;
        [SerializeField] private float aimDeadZoneDistance = 0.25f;
        [SerializeField] private float aimResumeDistance = 0.75f;

        [Header("Fire")]
        [SerializeField] private Transform firePoint;
        [SerializeField] private GameObject projectilePrefab;
        [SerializeField] private float projectileSpeed = 30f;
        [SerializeField] private float maxShootDistance = 50f;
        [SerializeField] private float fireCooldown = 0.12f;
        [SerializeField] private bool useRandomAutoFire;
        [SerializeField] private Vector2 randomAutoFireRotationYRange = new Vector2(0f, 360f);

        [Header("Obstacles")]
        [SerializeField] private LayerMask obstacleMask = ~0;
        [SerializeField] private QueryTriggerInteraction obstacleTriggerInteraction = QueryTriggerInteraction.Ignore;
        [SerializeField] private GameObject wallImpactEffectPrefab;
        [SerializeField] private float wallImpactActiveTime = 1f;

        [Header("Targets")]
        [SerializeField] private bool autoFindEnemyRenderers = true;
        [SerializeField] private List<EnemyGpuInstancedCrowdRenderer> enemyRenderers = new List<EnemyGpuInstancedCrowdRenderer>();
        [SerializeField] private List<Collider> additionalTargetColliders = new List<Collider>();
        [SerializeField] private QueryTriggerInteraction targetTriggerInteraction = QueryTriggerInteraction.Collide;

        private float nextFireTime;
        private Vector3 lastAimDirection = Vector3.forward;
        private bool hasLastAimDirection;
        private bool isAimInDeadZone;

        private void Awake()
        {
            ResolveReferences();
        }

        private void LateUpdate()
        {
            ResolveReferences();

            if (useRandomAutoFire)
            {
                TryRandomAutoFire();
                return;
            }

            AimAtMouse();

            if (Input.GetMouseButtonDown(0))
            {
                TryFire();
            }
        }

        private void ResolveReferences()
        {
            if (yawRoot == null)
            {
                yawRoot = transform;
            }

            if (aimCamera == null)
            {
                aimCamera = Camera.main;
            }

            if (firePoint == null)
            {
                firePoint = yawRoot;
            }

         
        }

        private void AimAtMouse()
        {
            if (aimCamera == null || yawRoot == null)
            {
                return;
            }

            Vector3 aimOrigin = GetAimOriginPosition();
            if (!TryGetStableAimDirection(aimOrigin, out Vector3 lookDirection))
            {
                return;
            }

            Quaternion targetRotation = Quaternion.LookRotation(lookDirection, Vector3.up);
            yawRoot.rotation = turnSpeed <= 0f
                ? targetRotation
                : Quaternion.RotateTowards(yawRoot.rotation, targetRotation, turnSpeed * Time.deltaTime);
        }

        private void TryRandomAutoFire()
        {
            if (Time.time < nextFireTime)
            {
                return;
            }

            float minRotationY = Mathf.Min(randomAutoFireRotationYRange.x, randomAutoFireRotationYRange.y);
            float maxRotationY = Mathf.Max(randomAutoFireRotationYRange.x, randomAutoFireRotationYRange.y);
            float rotationY = Random.Range(minRotationY, maxRotationY);
            Vector3 shootDirection = Quaternion.Euler(0f, rotationY, 0f) * Vector3.forward;

            if (yawRoot != null)
            {
                yawRoot.rotation = Quaternion.LookRotation(shootDirection, Vector3.up);
            }

            TryFire(shootDirection);
        }

        private void TryFire(Vector3? overrideDirection = null)
        {
            if (Time.time < nextFireTime || firePoint == null)
            {
                return;
            }

            nextFireTime = Time.time + fireCooldown;

            Vector3 origin = firePoint.position;
            Vector3 direction = overrideDirection.HasValue
                ? overrideDirection.Value
                : GetShootDirection(GetAimOriginPosition());

            direction.y = 0f;
            if (direction.sqrMagnitude <= 0.0001f && yawRoot != null)
            {
                direction = yawRoot.forward.normalized;
            }
            else
            {
                direction.Normalize();
            }

            if (projectilePrefab != null)
            {
                GameObject projectile = Instantiate(projectilePrefab, origin, Quaternion.LookRotation(direction, Vector3.up));
                projectile.SetActive(true);
                CrowdBulletProjectile crowdBullet = projectile.GetComponent<CrowdBulletProjectile>();
                if (crowdBullet == null)
                {
                    crowdBullet = projectile.AddComponent<CrowdBulletProjectile>();
                }

                crowdBullet.Initialize(
                    direction,
                    projectileSpeed,
                    maxShootDistance,
                    enemyRenderers,
                    additionalTargetColliders,
                    targetTriggerInteraction,
                    obstacleMask,
                    obstacleTriggerInteraction,
                    wallImpactEffectPrefab,
                    wallImpactActiveTime);
                return;
            }

            Ray shootRay = new Ray(origin, direction);
            float targetDistance = maxShootDistance;
            if (TryGetObstacleHit(shootRay, maxShootDistance, out RaycastHit obstacleHit))
            {
                targetDistance = obstacleHit.distance;
            }

            bool killedTarget = TryKillNearestTarget(shootRay, targetDistance);
            if (!killedTarget && obstacleHit.collider != null)
            {
                SpawnWallImpact(obstacleHit.point, obstacleHit.normal);
            }
        }

        private bool TryGetMouseAimPoint(float planeY, out Vector3 aimPoint)
        {
            aimPoint = default;
            if (aimCamera == null)
            {
                return false;
            }

            Ray mouseRay = aimCamera.ScreenPointToRay(Input.mousePosition);
            Plane aimPlane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            if (!aimPlane.Raycast(mouseRay, out float enter))
            {
                return false;
            }

            aimPoint = mouseRay.GetPoint(enter);
            aimPoint.y = planeY;
            return true;
        }

        private Vector3 GetShootDirection(Vector3 origin)
        {
            return TryGetStableAimDirection(origin, out Vector3 direction) ? direction : Vector3.zero;
        }

        private Vector3 GetAimOriginPosition()
        {
            if (aimOriginPoint != null)
            {
                return aimOriginPoint.position;
            }

            if (firePoint != null)
            {
                return firePoint.position;
            }

            return yawRoot != null ? yawRoot.position : transform.position;
        }

        private bool TryGetStableAimDirection(Vector3 origin, out Vector3 direction)
        {
            direction = default;
            if (!TryGetMouseAimPoint(origin.y, out Vector3 aimPoint))
            {
                return false;
            }

            Vector3 rawDirection = aimPoint - origin;
            rawDirection.y = 0f;

            float deadZoneDistance = Mathf.Max(aimDeadZoneDistance, 0f);
            float resumeDistance = Mathf.Max(aimResumeDistance, deadZoneDistance);
            float activeThreshold = isAimInDeadZone ? resumeDistance : deadZoneDistance;

            if (rawDirection.sqrMagnitude <= activeThreshold * activeThreshold)
            {
                isAimInDeadZone = true;

                if (hasLastAimDirection)
                {
                    direction = lastAimDirection;
                    return true;
                }

                if (yawRoot == null)
                {
                    return false;
                }

                direction = yawRoot.forward;
                direction.y = 0f;
                if (direction.sqrMagnitude <= 0.0001f)
                {
                    return false;
                }

                direction.Normalize();
                lastAimDirection = direction;
                hasLastAimDirection = true;
                return true;
            }

            isAimInDeadZone = false;
            direction = rawDirection.normalized;
            lastAimDirection = direction;
            hasLastAimDirection = true;
            return true;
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
                if (hit.collider == null || IsOwnCollider(hit.collider) || IsAdditionalTargetCollider(hit.collider))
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

        private bool IsOwnCollider(Collider hitCollider)
        {
            Transform hitTransform = hitCollider.transform;
            return hitTransform == transform ||
                   hitTransform.IsChildOf(transform) ||
                   yawRoot != null && hitTransform.IsChildOf(yawRoot);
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

        private bool TryKillNearestTarget(Ray ray, float maxDistance)
        {
            bool foundCrowd = TryGetNearestCrowdHit(ray, maxDistance, out EnemyGpuInstancedCrowdRenderer.CrowdHit crowdHit);
            bool foundCollider = TryGetNearestAdditionalColliderHit(ray, maxDistance, out RaycastHit colliderHit);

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

        private bool TryGetNearestCrowdHit(Ray ray, float maxDistance, out EnemyGpuInstancedCrowdRenderer.CrowdHit nearestHit)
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

                if (!renderer.TryGetNearestHit(ray, maxDistance, out EnemyGpuInstancedCrowdRenderer.CrowdHit hit))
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

        private bool TryGetNearestAdditionalColliderHit(Ray ray, float maxDistance, out RaycastHit nearestHit)
        {
            nearestHit = default;
            RaycastHit[] hits = Physics.RaycastAll(ray, maxDistance, ~0, targetTriggerInteraction);
            bool found = false;
            float nearestDistance = maxDistance;

            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == null || IsOwnCollider(hit.collider) || !IsAdditionalTargetCollider(hit.collider))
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
    }
}
