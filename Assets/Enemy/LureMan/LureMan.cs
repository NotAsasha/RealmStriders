using Player;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;


namespace Enemy.LureMan
{
    public class LureMan : Enemy
    {
        [Header("Lure Settings")]
        [SerializeField] private float triggerDistance = 7f;
        [SerializeField] private AudioSource musicSource;
        [SerializeField] private AudioClip jumpScreamClip;

        [Header("Procedural Spin")]
        [Tooltip("Трансформ балерини / Armature для процедурного обертання")]
        [SerializeField] private Transform ballerinaTransform;
        [SerializeField] private float spinSpeed = 90f;

        [Header("Jump Setup")]
        [SerializeField] private Animator ballerinaAnimator;
        [SerializeField] private Transform musicBoxTransform;
        [SerializeField] private float jumpAnimationDuration = 2.5f;
        [SerializeField] private string jumpTriggerName = "Jump";

        private bool isAwakened;
        private bool isWakingUp;

        protected override void Start()
        {
            base.Start();

            if (ballerinaAnimator != null)
            {
                animator = ballerinaAnimator;
                animator.enabled = false;
            }


            if (musicSource != null)
            {
                musicSource.loop = true;
                musicSource.Play();
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (IsServer)
            {
                effects[EffectType.Asleep].Value = true;
                effects[EffectType.Invincible].Value = true;
            }
        }

        public override void OnNetworkDespawn()
        {
            CleanupMusicBox();
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            CleanupMusicBox();
            base.OnDestroy();
        }

        private void CleanupMusicBox()
        {
            if (musicBoxTransform != null)
            {
                Destroy(musicBoxTransform.gameObject);
                musicBoxTransform = null;
            }
        }

        protected override void Update()
        {
            base.Update();

            // Процедурне обертання балерини навколо осі Y, поки скринька заведена
            if (!isAwakened && ballerinaTransform != null)
            {
                ballerinaTransform.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.Self);
            }
        }

        protected override void Think()
        {
            if (!isAwakened || isWakingUp)
            {
                if (!isAwakened)
                {
                    CheckForNearbyPlayers();
                }

                return;
            }

            // first priority, run
            if (enemyState == EnemyState.IsRunning)
            {
                if (agent.remainingDistance > agent.stoppingDistance) return;
                enemyState = EnemyState.IsMoving;
            }

            // second priority, search for player
            if (ChasePlayer(overAggresive)) return;
        }

        public override void Lure(Vector3 coords)
        {
            AwakenServer();
            base.Lure(coords);
        }

        private void CheckForNearbyPlayers()
        {
            var detectedPlayer = vision.EntityInHearing();
            if (detectedPlayer != null)
            {
                float distance = Vector3.Distance(transform.position, detectedPlayer.transform.position);
                if (distance <= triggerDistance)
                {
                    AwakenServer();
                }
            }
        }

        private void AwakenServer()
        {
            if (isAwakened || isWakingUp) return;
            isAwakened = true;
            isWakingUp = true;

            if (agent != null && agent.isOnNavMesh)
            {
                agent.ResetPath();
                agent.isStopped = true;
            }

            WakeUpClientRpc();
            StartCoroutine(WakeUpSequence());
        }

        [ClientRpc]
        private void WakeUpClientRpc()
        {
            isAwakened = true;
            animator.enabled = true;
            if (musicSource != null)
            {
                musicSource.Stop();
                if (jumpScreamClip != null)
                {
                    musicSource.PlayOneShot(jumpScreamClip);
                }
            }

            if (musicBoxTransform != null)
            {
                musicBoxTransform.SetParent(null);
                if (GameManager.Instance != null && GameManager.Instance.missionScene.IsValid())
                {
                    SceneManager.MoveGameObjectToScene(musicBoxTransform.gameObject, GameManager.Instance.missionScene);
                }
            }

            if (animator != null)
            {
                animator.SetTrigger(jumpTriggerName);
            }
        }

        private IEnumerator WakeUpSequence()
        {
            yield return new WaitForSeconds(jumpAnimationDuration);

            if (IsServer)
            {
                isWakingUp = false;
                if (agent != null)
                {
                    agent.isStopped = false;
                }

                effects[EffectType.Asleep].Value = false;
                effects[EffectType.Invincible].Value = false;

                enemyState = EnemyState.IsMoving;
                ChasePlayer(overAggresive);
            }
        }

        protected override void OnCaptureStruggleServer(int stage, Vector3 capturerCenter)
        {
            // LureMan's distress resonance pulls distant monsters into the encounter.
            BeginStruggleBurstServer(38f);
            TryPerformLateralJukeServer(capturerCenter, 7.5f, preferSharpLateral: false);
        }
    }
}