using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using Player.Movement;
using Unity.Netcode;
using Unity.Netcode.Components;

namespace Player
{

    public class Human : Entity
    {
        private Animator animator;
        public CharacterController characterController;
        public AudioSource source;
        private PlayerMovement playerMovement;
        private Rigidbody[] ragdollBodies;
        private Coroutine lobbySpawnTeleportRoutine;

        public void KillForMissionEnd(bool timeExpired)
        {
            if (!IsServer || !IsSpawned || isDead.Value) return;
            isDead.Value = true;
        }


        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!IsOwner || SceneManager.GetActiveScene().name != "Lobby") return;

            if (GameManager.Instance != null)
            {
                ToSpawnPoint();
            }
            else
            {
                playerMovement?.ResetMovementState();
                lobbySpawnTeleportRoutine = StartCoroutine(WaitForGameManagerAndTeleportToSpawn());
            }
        }

        private IEnumerator WaitForGameManagerAndTeleportToSpawn()
        {
            float elapsed = 0f;
            while (GameManager.Instance == null && elapsed < 5f)
            {
                if (!IsSpawned || !IsOwner || SceneManager.GetActiveScene().name != "Lobby")
                {
                    lobbySpawnTeleportRoutine = null;
                    yield break;
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            lobbySpawnTeleportRoutine = null;
            if (IsSpawned && IsOwner && SceneManager.GetActiveScene().name == "Lobby" && GameManager.Instance != null)
            {
                ToSpawnPoint();
            }
        }

        public override void OnNetworkDespawn()
        {
            if (lobbySpawnTeleportRoutine != null)
            {
                StopCoroutine(lobbySpawnTeleportRoutine);
                lobbySpawnTeleportRoutine = null;
            }
            base.OnNetworkDespawn();
        }

        protected override void Awake()
        {
            base.Awake();

            animator = GetComponent<Animator>();
            characterController = GetComponent<CharacterController>();
            playerMovement = GetComponent<PlayerMovement>();
            ragdollBodies = animator.GetBoneTransform(HumanBodyBones.Hips).GetComponentsInChildren<Rigidbody>();
            ToggleRagdoll(false);
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (IsOwner && scene.name == "Lobby")
            {
                ToSpawnPoint();
            }
        }

        public void Teleport(Vector3 position, Quaternion? rotation = null)
        {
            Quaternion targetRotation = rotation ?? transform.rotation;

            if (IsOwner)
            {
                ApplyTeleportLocal(position, targetRotation);
            }
            else if (IsServer)
            {
                TeleportOwnerRpc(position, targetRotation);
            }
        }

        private void ApplyTeleportLocal(Vector3 position, Quaternion rotation)
        {
            if (characterController != null) characterController.enabled = false;

            if (TryGetComponent<NetworkTransform>(out var netTransform))
            {
                netTransform.Teleport(position, rotation, transform.localScale);
            }
            else
            {
                transform.SetPositionAndRotation(position, rotation);
            }

            if (characterController != null) characterController.enabled = true;

            if (playerMovement != null)
            {
                playerMovement.ResetMovementState();
            }
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void TeleportOwnerRpc(Vector3 position, Quaternion rotation)
        {
            ApplyTeleportLocal(position, rotation);
        }

        public void ToSpawnPoint()
        {
            Vector3 targetPos = GameManager.Instance != null ? GameManager.Instance.spawnPoint : transform.position;
            Teleport(targetPos);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        public void TakeDamageRpc(float damage)
        {
            if (isDead.Value || !(damage > 0f) || float.IsInfinity(damage)) return;
            AddHealth(-damage);
        }

        override protected void KillEntity()
        {
            StatusVisuals?.OnDeath();
            ToggleRagdoll(true);
            PlayDeathSound();
            if (IsServer && GameManager.Instance != null) GameManager.Instance.HandlePlayerDeathServer(this);
        }
        override protected void ReviveEntity()
        {
            Debug.Log($"---Human: Reviving myself");
            if (source != null && source.isPlaying) source.Stop();
            ToggleRagdoll(false);
            if (IsOwner)
            {
                ToSpawnPoint();
            }
            StatusVisuals?.SetDead(false);
        }

        override protected void OnFreezeStateChange(bool oldV, bool isFreezed)
        {
            if (animator != null) animator.speed = isFreezed ? 0 : 1;
        }

        private void ToggleRagdoll(bool isActive)
        {
            if (IsOwner)
            {
                playerMovement.enabled = !isActive;
                if (isActive)
                    playerMovement.SwitchToInteractionControls();
                else
                    playerMovement.SwitchToGameplayControls();
            }
            animator.enabled = !isActive;
            characterController.enabled = !isActive;

            // The animated bones overlap the live character capsule.
            foreach (var body in ragdollBodies)
            {
                body.isKinematic = !isActive;
                body.detectCollisions = isActive;
                if (isActive)
                    body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            }
        }

        private void PlayDeathSound()
        {
            if (source != null) source.Play();
        }
    }
}
