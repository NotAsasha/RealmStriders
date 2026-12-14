using Player;
using UnityEngine;

namespace Enemy.Grinder
{
    /// <summary>
    /// GrinderCage — living monster compass trophy.
    /// Its miniature Eye locks onto the nearest living enemy, while its hand-crank spins faster
    /// as that threat gets closer.
    /// </summary>
    public class GrinderCage : EnemyCage
    {
        [Header("Monster Compass")]
        [SerializeField] private Transform eyeTransform;
        [SerializeField] private Transform crankTransform;
        [SerializeField] private Transform grinderSpinTop;
        [SerializeField] private Transform grinderSpinBottom;
        [SerializeField] private Transform stalkBone;
        [SerializeField, Min(5f)] private float compassRange = 45f;
        [SerializeField, Min(0.5f)] private float closeDangerDistance = 4f;
        [SerializeField, Min(0.05f)] private float targetScanInterval = 0.12f;
        [SerializeField, Min(1f)] private float eyeTurnSpeed = 8f;
        [SerializeField, Min(0f)] private float idleCrankSpeed = 18f;
        [SerializeField, Min(0f)] private float maxCrankSpeed = 520f;
        [SerializeField, Range(0f, 25f)] private float stalkSwayAngle = 8f;

        private Vector3 crankLocalAxis = Vector3.forward;
        private Vector3 topRollerLocalAxis = Vector3.left;
        private Vector3 bottomRollerLocalAxis = Vector3.left;
        private Quaternion stalkInitialLocalRot;
        private Vector3 stalkLocalForward = Vector3.forward;
        private bool hasStalkPose;

        private Enemy trackedEnemy;
        private float nextScanTime;
        private float swayPhase;

        public override void Awake()
        {
            base.Awake();
            if (crankTransform != null)
            {
                Vector3 axis = crankTransform.InverseTransformDirection(transform.right);
                crankLocalAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.forward;
            }

            if (grinderSpinTop != null)
            {
                Vector3 axis = grinderSpinTop.InverseTransformDirection(transform.right);
                topRollerLocalAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.left;
            }

            if (grinderSpinBottom != null)
            {
                Vector3 axis = grinderSpinBottom.InverseTransformDirection(transform.right);
                bottomRollerLocalAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.left;
            }

            if (stalkBone != null)
            {
                stalkInitialLocalRot = stalkBone.localRotation;
                Vector3 fwd = stalkBone.InverseTransformDirection(transform.forward);
                stalkLocalForward = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
                hasStalkPose = true;
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (Time.time >= nextScanTime)
            {
                nextScanTime = Time.time + targetScanInterval;
                trackedEnemy = FindNearestLivingEnemy();
            }

            float proximity = 0f;
            if (trackedEnemy != null)
            {
                if (trackedEnemy.isDead.Value || trackedEnemy.IsBeingCaptured || !trackedEnemy.isActiveAndEnabled)
                {
                    trackedEnemy = null;
                }
                else
                {
                    Vector3 targetPoint = trackedEnemy.transform.position + Vector3.up * 1.2f;
                    float dist = Vector3.Distance(transform.position, targetPoint);
                    if (dist <= compassRange)
                    {
                        proximity = 1f - Mathf.InverseLerp(closeDangerDistance, compassRange, dist);

                        if (eyeTransform != null)
                        {
                            Vector3 dir = targetPoint - eyeTransform.position;
                            if (dir.sqrMagnitude > 0.0001f)
                            {
                                Quaternion desired = Quaternion.LookRotation(dir.normalized, Vector3.up);
                                eyeTransform.rotation = Quaternion.Slerp(eyeTransform.rotation, desired, eyeTurnSpeed * dt);
                            }
                        }
                    }
                    else
                    {
                        trackedEnemy = null;
                    }
                }
            }

            if (trackedEnemy == null && eyeTransform != null)
            {
                Quaternion rest = Quaternion.LookRotation(transform.forward, transform.up);
                eyeTransform.rotation = Quaternion.Slerp(eyeTransform.rotation, rest, 3f * dt);
            }

            float spinSpeed = Mathf.Lerp(idleCrankSpeed, maxCrankSpeed, proximity * proximity);
            if (crankTransform != null)
            {
                crankTransform.Rotate(crankLocalAxis, spinSpeed * dt, Space.Self);
            }
            if (grinderSpinTop != null)
            {
                grinderSpinTop.Rotate(topRollerLocalAxis, spinSpeed * 1.6f * dt, Space.Self);
            }
            if (grinderSpinBottom != null)
            {
                grinderSpinBottom.Rotate(bottomRollerLocalAxis, -spinSpeed * 1.6f * dt, Space.Self);
            }

            if (hasStalkPose && stalkBone != null)
            {
                float freq = Mathf.Lerp(0.6f, 2.6f, proximity);
                swayPhase += dt * freq * Mathf.PI * 2f;
                float angle = Mathf.Sin(swayPhase) * stalkSwayAngle * Mathf.Lerp(0.35f, 1.2f, proximity);
                stalkBone.localRotation = stalkInitialLocalRot * Quaternion.AngleAxis(angle, stalkLocalForward);
            }
        }

        private Enemy FindNearestLivingEnemy()
        {
            var entities = Entity.SpawnedEntities;
            Enemy nearest = null;
            float bestDistSq = compassRange * compassRange;
            Vector3 origin = transform.position;

            for (int i = 0; i < entities.Count; i++)
            {
                if (entities[i] is Enemy candidate &&
                    candidate.isActiveAndEnabled &&
                    !candidate.isDead.Value &&
                    !candidate.IsBeingCaptured)
                {
                    float distSq = (candidate.transform.position - origin).sqrMagnitude;
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        nearest = candidate;
                    }
                }
            }

            return nearest;
        }
    }
}
