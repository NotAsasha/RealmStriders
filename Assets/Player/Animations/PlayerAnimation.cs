using System.Collections;
using Player.Movement;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Player
{
    public class PlayerAnimation : NetworkBehaviour
    {
        [Header("References")]
        [SerializeField] private Animator animator;
        [SerializeField] private CharacterController characterController;
        [SerializeField] private Rig handWeight;
        [SerializeField] private Inventory inventory;
        [SerializeField] private PlayerMovement movement;
        [SerializeField] private Human human;

        [Header("Settings")]
        [Tooltip("Швидкість підняття/опускання рук")]
        [SerializeField] private float handAnimationSpeed = 10f;
        [Tooltip("Множник швидкості аніматора (дільник реальної швидкості)")]
        [SerializeField] private float speedModifier = 0.25f;
        [Tooltip("Затримка перед переходом у позу польоту при падінні з уступу без стрибка (сек)")]
        [SerializeField, Min(0f)] private float fallAnimationDelay = 0.12f;
        [Tooltip("Тривалість переходу при старті або перезапуску анімації стрибка (сек)")]
        [SerializeField, Min(0f)] private float jumpRestartBlendDuration = 0.06f;

        private Coroutine weightLerpCoroutine;
        private static readonly int Crouched = Animator.StringToHash("Crouched");
        private static readonly int Moving = Animator.StringToHash("Moving");
        private static readonly int InAir = Animator.StringToHash("InAir");
        private static readonly int StandingSpeed = Animator.StringToHash("StandingSpeed");
        private static readonly int CrouchMoveSpeed = Animator.StringToHash("CrouchMoveSpeed");
        private static readonly int JumpState = Animator.StringToHash("Jump");
        private float standingAnimationSpeed;
        private float ungroundedTimer;
        private bool jumpedThisAirborne;
        private int lastJumpFrame = -1;

        private readonly NetworkVariable<float> netSpeed = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner
        );

        private readonly NetworkVariable<bool> netInAir = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner
        );

        private readonly NetworkVariable<int> netJumpSequence = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner
        );

        private void Awake()
        {
            if (animator == null) animator = GetComponent<Animator>();
            if (characterController == null) characterController = GetComponent<CharacterController>();
        }

        public override void OnNetworkSpawn()
        {
            netJumpSequence.OnValueChanged += OnJumpSequenceChanged;

            if (IsOwner)
            {
                if (movement != null)
                {
                    movement.OnJumped += HandleOwnerJumped;
                    movement.OnMovementStateReset += HandleOwnerMovementReset;
                }
                if (human != null)
                {
                    human.isDead.OnValueChanged += OnOwnerDeathChanged;
                }
            }

            if (animator != null)
            {
                animator.SetBool(InAir, netInAir.Value);
            }

            if (inventory == null) return;
            inventory.isHoldingItem.OnValueChanged += OnHoldingItemNetworkChanged;
            ApplyHandWeight(inventory.isHoldingItem.Value);
        }

        public override void OnNetworkDespawn()
        {
            netJumpSequence.OnValueChanged -= OnJumpSequenceChanged;

            if (movement != null)
            {
                movement.OnJumped -= HandleOwnerJumped;
                movement.OnMovementStateReset -= HandleOwnerMovementReset;
            }
            if (human != null)
            {
                human.isDead.OnValueChanged -= OnOwnerDeathChanged;
            }
            if (inventory != null)
                inventory.isHoldingItem.OnValueChanged -= OnHoldingItemNetworkChanged;
            if (weightLerpCoroutine != null) StopCoroutine(weightLerpCoroutine);
            weightLerpCoroutine = null;
            ungroundedTimer = 0f;
            jumpedThisAirborne = false;
            lastJumpFrame = -1;
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsOwner)
            {
                UpdateOwnerLocomotionState();
            }

            UpdateAnimatorSpeed();
        }

        private void UpdateOwnerLocomotionState()
        {
            bool isDead = human != null && human.isDead.Value;
            if (isDead || (movement != null && movement.IsNonGameplayScene) ||
                characterController == null || !characterController.enabled)
            {
                netSpeed.Value = 0f;
                ClearOwnerAirborneState();
                return;
            }

            bool frozen = human != null && human.IsEffectActive(EffectType.Freeze);
            if (frozen)
            {
                netSpeed.Value = 0f;
                return;
            }

            Vector3 velocity = characterController.velocity;
            netSpeed.Value = new Vector2(velocity.x, velocity.z).magnitude;

            if (characterController.isGrounded && Time.frameCount != lastJumpFrame)
            {
                ClearOwnerAirborneState();
                return;
            }

            if (jumpedThisAirborne)
            {
                if (!netInAir.Value) netInAir.Value = true;
                return;
            }

            ungroundedTimer += Time.deltaTime;
            if (ungroundedTimer >= fallAnimationDelay && !netInAir.Value)
            {
                netInAir.Value = true;
            }
        }

        private void HandleOwnerJumped()
        {
            if (!IsSpawned || !IsOwner) return;
            lastJumpFrame = Time.frameCount;
            ungroundedTimer = 0f;
            jumpedThisAirborne = true;
            if (!netInAir.Value) netInAir.Value = true;
            netJumpSequence.Value++;
        }

        private void HandleOwnerMovementReset()
        {
            if (!IsSpawned || !IsOwner) return;
            ClearOwnerAirborneState();
        }

        private void OnOwnerDeathChanged(bool previousValue, bool isDead)
        {
            if (!IsSpawned || !IsOwner || !isDead) return;
            ClearOwnerAirborneState();
        }

        private void ClearOwnerAirborneState()
        {
            ungroundedTimer = 0f;
            jumpedThisAirborne = false;
            if (netInAir.Value) netInAir.Value = false;
        }

        private void OnJumpSequenceChanged(int previousValue, int newValue)
        {
            if (animator == null || !animator.enabled) return;
            if (human != null && (human.isDead.Value || human.IsEffectActive(EffectType.Freeze))) return;

            animator.SetBool(InAir, true);
            animator.CrossFadeInFixedTime(JumpState, jumpRestartBlendDuration, 0, 0f);
        }

        private void UpdateAnimatorSpeed()
        {
            if (animator == null) return;

            bool frozen = human != null && human.IsEffectActive(EffectType.Freeze);
            animator.speed = frozen ? 0f : 1f;
            if (frozen) return;
            float targetAnimationSpeed = Mathf.Max(0f, netSpeed.Value * speedModifier);
            standingAnimationSpeed = Mathf.Lerp(standingAnimationSpeed, targetAnimationSpeed, Time.deltaTime * 15f);
            animator.SetFloat(StandingSpeed, standingAnimationSpeed);
            animator.SetFloat(CrouchMoveSpeed, Mathf.Max(0.1f, netSpeed.Value / 2.5f));
            animator.SetBool(Crouched, movement != null && movement.IsCrouching);
            animator.SetBool(Moving, netSpeed.Value > 0.1f);
            animator.SetBool(InAir, netInAir.Value);
        }

        #region Item Rig Weight Lerping

        private void OnItemChanged(bool isHoldingSmth)
        {
            ApplyHandWeight(isHoldingSmth);
        }

        private void OnHoldingItemNetworkChanged(bool previousValue, bool newValue)
        {
            ApplyHandWeight(newValue);
        }

        private void ApplyHandWeight(bool isHolding)
        {
            float targetRigWeight = isHolding ? 1f : 0f;

            if (weightLerpCoroutine != null)
            {
                StopCoroutine(weightLerpCoroutine);
            }
            weightLerpCoroutine = StartCoroutine(AnimateRigWeightCoroutine(targetRigWeight));
        }

        private IEnumerator AnimateRigWeightCoroutine(float targetRigWeight)
        {
            float currentRigWeight = handWeight != null ? handWeight.weight : 0f;

            while (handWeight != null && Mathf.Abs(currentRigWeight - targetRigWeight) > 0.001f)
            {
                float dt = Time.deltaTime * handAnimationSpeed;
                currentRigWeight = Mathf.Lerp(currentRigWeight, targetRigWeight, dt);
                handWeight.weight = currentRigWeight;
                yield return null;
            }

            if (handWeight != null) handWeight.weight = targetRigWeight;
            weightLerpCoroutine = null;
        }

        #endregion
    }
}
