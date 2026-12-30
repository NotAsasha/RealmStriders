using System;
using System.Collections;
using Base.Alarm;
using Base.BaseUpgrader;
using Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Animations.Rigging;

namespace Enemy.Casino
{
    public class CasinoMonster : Enemy
    {
        [SerializeField] private bool isStatic;

        [SerializeField] private float legSpacing = 3.5f;
        [SerializeField] private float legRotation = 60f;
        [SerializeField] private float stepLength = 2f;
        [SerializeField] private float speed = 4f;

        [SerializeField] private Animator casinoAnimator;
        //[SerializeField] private Rig rig;

        //public float legHeight;

        [SerializeField] private LayerMask ground;

        //All the legs (0 - Front Left, 1 - Front Right, 2 - Back Left, 3 - Back Right)
        [SerializeField] private ChainIKConstraint[] ikComponents = new ChainIKConstraint[4];
        [SerializeField] private Transform centralBody;

        private Transform[] legsTargets = new Transform[4];
        private Vector3[] currentTargets = new Vector3[4];
        private readonly float[] legsRotation = new float[4];
        private Vector3 lastSampledRootPos = new(float.PositiveInfinity, 0f, 0f);
        private float lastSampledYaw = float.PositiveInfinity;
        private RigBuilder rigBuilder;
        private BoneRenderer boneRenderer;



        private bool _isSpawned;
        private bool isSpawned
        {
            get => _isSpawned;
            set
            {
                _isSpawned = value;
                if (value) OnSpawn?.Invoke();
            }
        }
        public event Action OnSpawn;
        public override bool CanBeDiscoveredBySight => base.CanBeDiscoveredBySight && !(isStatic && IsEffectActive(EffectType.Asleep));

        protected override void Awake()
        {
            animator = casinoAnimator;
            base.Awake();
            rigBuilder = GetComponentInChildren<RigBuilder>(true);
            boneRenderer = GetComponentInChildren<BoneRenderer>(true);
            if (boneRenderer != null) boneRenderer.enabled = false;
            //rig.weight = 0f;

            if (isStatic)
            {
                if (animator != null)
                {
                    animator.speed = 0f;
                    animator.Update(0f);
                    animator.enabled = false;
                }
                if (rigBuilder != null) rigBuilder.enabled = false;
            }
            else
            {
                if (animator != null) animator.speed = 0f;
                isSpawned = true;
                StartCoroutine(WakeAnimation());
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer && isStatic)
            {
                effects[EffectType.Asleep].Value = true;
                effects[EffectType.Invincible].Value = true;
            }
        
        }

        public override void OnNetworkDespawn()
        {
            CleanupLegTargets();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            CleanupLegTargets();
            base.OnDestroy();
        }

        private void CleanupLegTargets()
        {
            for (int i = 0; i < legsTargets.Length; i++)
            {
                if (legsTargets[i] != null)
                {
                    Destroy(legsTargets[i].gameObject);
                    legsTargets[i] = null;
                }
            }
        }

        protected override void Update()
        {
            if (IsEffectActive(EffectType.Asleep)) return;
            base.Update();
        }

        protected override void OnFreezeStateChange(bool oldV, bool isFreezed)
        {
            if (animator != null)
            {
                animator.speed = (isFreezed || !isSpawned) ? 0f : 1f;
            }
            if (agent != null)
            {
                agent.speed = isFreezed ? 0f : defaultSpeed;
            }
        }


        [ClientRpc]
        public void WakeUpClientRpc()
        {
            if (isSpawned)
            {
                Debug.LogError($"---CasinoMonster: Trying to play animation on active monster.");
                return;
            }
            isSpawned = true;
            StartCoroutine(WakeAnimation());
        }
        private IEnumerator WakeAnimation()
        {
            Debug.Log($"---CasinoMonster: Waking up");
            if (animator != null)
            {
                animator.enabled = true;
                animator.speed = 1f;
            }
            //rig.weight = 1f;
    
            yield return new WaitForSeconds(4f);

            for (int i = 0; i < legsTargets.Length; i++)
            {
                GameObject newTarget = new GameObject($"Target{i}");
                newTarget.transform.position = ikComponents[i].data.tip.position;

                var data = ikComponents[i].data;
                data.target = newTarget.transform;
                ikComponents[i].data = data;

                legsTargets[i] = newTarget.transform;
                currentTargets[i] = newTarget.transform.position;
            }
            if (rigBuilder != null)
            {
                rigBuilder.enabled = true;
                rigBuilder.Build();
            }

            if (IsServer)
            {
                effects[EffectType.Asleep].Value = false;
                effects[EffectType.Invincible].Value = false;

                // Notify alarm system — this monster is now active and may be inside the base
                BaseAlarmManager.Instance?.NotifyCasinoMonsterWoke(this);
            }
        }

        protected override void KillEntity()
        {
            base.KillEntity();

            // Static (in-base) CasinoMonster is not tracked by GameManager.activeEnemies,
            // so nobody will Despawn/Destroy it — we have to do it ourselves.
            if (isStatic && IsServer)
            {
                StartCoroutine(DespawnAfterDelay());
            }
        }

        private IEnumerator DespawnAfterDelay()
        {
            // Brief pause so all clients receive isDead=true before the object disappears.
            yield return new WaitForSeconds(1.5f);

            if (!IsSpawned) yield break;

            // Notify BaseManager so it can start the respawn countdown.
            BaseManager.Instance?.NotifyCasinoDied();

            NetworkObject.Despawn(true);
        }


        protected override void LateUpdate()
        {
            base.LateUpdate();
            if (isDead.Value || IsBeingCaptured || IsEffectActive(EffectType.Asleep)) return;
            UpdateLegPosition();
            UpdateBodyPosition();
        }

        protected override void OnCaptureStruggleServer(int stage, Vector3 capturerCenter)
        {
            BeginStruggleBurstServer(26f);
            TryPerformLateralJukeServer(capturerCenter, 6f, preferSharpLateral: false);
        }
        private float[] lerp = { 1f, 1f };
        private void UpdateLegPosition()
        {
            if (legsTargets[0] == null) return;

            if (lerp[0] >= 1f && lerp[1] >= 1f)
            {
                if ((transform.position - lastSampledRootPos).sqrMagnitude < 0.0025f &&
                    Mathf.Abs(Mathf.DeltaAngle(transform.eulerAngles.y, lastSampledYaw)) < 1f)
                {
                    return;
                }
            }

            //First Pair
            legsRotation[0] = transform.eulerAngles.y + legRotation;
            legsRotation[1] = transform.eulerAngles.y + 180 + legRotation;

            //Second Pair
            legsRotation[2] = transform.eulerAngles.y - legRotation;
            legsRotation[3] = transform.eulerAngles.y + 180 - legRotation;


            for (int i = 0; i < 2; i++)
            {
                int otherGroup = (i + 1) % 2;
                if (lerp[otherGroup] < 1) continue;


                int firstLeg = i * 2;
                int secondLeg = i * 2 + 1;


                if (lerp[i] >= 1)
                {
                    Vector3 target1 = RaycastToTarget(CalculateTargetOffset(legsRotation[firstLeg], legSpacing));
                    Vector3 target2 = RaycastToTarget(CalculateTargetOffset(legsRotation[secondLeg], legSpacing));

                    if (Vector3.Distance(target1, currentTargets[firstLeg]) > stepLength ||
                        Vector3.Distance(target2, currentTargets[secondLeg]) > stepLength)
                    {
                        lerp[i] = 0; 
                        currentTargets[firstLeg] = target1;
                        currentTargets[secondLeg] = target2;
                    }
                }
                if (lerp[i] < 1)
                {
                    lerp[i] += Time.deltaTime * speed;
                    MoveLeg(firstLeg, i);
                    MoveLeg(secondLeg, i);
                }
            }

            if (lerp[0] >= 1f && lerp[1] >= 1f)
            {
                lastSampledRootPos = transform.position;
                lastSampledYaw = transform.eulerAngles.y;
            }
        }
        void MoveLeg(int legIdx, int groupIdx)
        {
            if (legsTargets[legIdx] == null) return;
            Vector3 tempPos = Vector3.Lerp(legsTargets[legIdx].position, currentTargets[legIdx], lerp[groupIdx]);
            tempPos.y += Mathf.Sin(Mathf.PI * lerp[groupIdx]) * 0.2f;
            legsTargets[legIdx].position = tempPos;
        }


        private void UpdateBodyPosition()
        {
            if (legsTargets[0] == null || centralBody == null) return;
            float sum = 0;
            for (int i = 0; i < legsTargets.Length; i++)
            {
                if (legsTargets[i] == null) return;
                sum += legsTargets[i].position.y;
            }
            float bodyHeight = Mathf.Lerp(centralBody.position.y, (sum / 4) + 1f, Time.deltaTime);
            centralBody.position = new Vector3(centralBody.position.x, bodyHeight, centralBody.position.z);
        }


        private IEnumerator MoveLeg(int legIndex)
        {
            yield return new WaitForSeconds(1f);
        }

        private Vector3 CalculateTargetOffset(float rotation, float legOffset)
        {
            return transform.position + new Vector3(
                Mathf.Sin(rotation * Mathf.Deg2Rad) * legOffset, 0f,
                Mathf.Cos((rotation) * Mathf.Deg2Rad) * legOffset);
        }

        private Vector3 RaycastToTarget(Vector3 target)
        {
            if (NavMesh.SamplePosition(target, out NavMeshHit navHit, stepLength * 3, 1 << 0))
            {
                return navHit.position;
            }
            if (Physics.Raycast(target, Vector3.down, out var hit, stepLength * 2, ground))
            {
                return hit.point;
            }
            return target;
        
        }

        private void OnDrawGizmosSelected()
        {
            legsRotation[0] = transform.eulerAngles.y + legRotation;
            legsRotation[1] = transform.eulerAngles.y + 180 - legRotation;
            legsRotation[2] = transform.eulerAngles.y - legRotation;
            legsRotation[3] = transform.eulerAngles.y + 180 + legRotation;

            for (int i = 0; i < legsTargets.Length; i++)
            {
                Gizmos.color = Color.red;
                Gizmos.DrawSphere(CalculateTargetOffset(legsRotation[i], legSpacing), 0.2f);
                Gizmos.color = Color.blue;
                Gizmos.DrawSphere(RaycastToTarget(CalculateTargetOffset(legsRotation[i], legSpacing)), 0.2f);

                Gizmos.color = Color.green;
                Gizmos.DrawSphere(currentTargets[i], 0.2f);
            }
        }
    }
}
