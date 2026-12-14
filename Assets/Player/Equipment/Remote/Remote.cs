using Player.Movement;
using Unity.Netcode;
using UnityEngine;

namespace Player.Equipment.Remote
{
    public sealed class Remote : Item
    {
        [Header("Remote Settings")]
        [SerializeField, Min(0.1f)] private float maxRange = 10f;
        [SerializeField, Min(0f)] private float aimAssistRadius = 0.25f;
        [SerializeField, Min(0.05f)] private float useCooldown = 0.35f;
        [SerializeField] private LayerMask itemLayer = 1 << 6;
        [Tooltip("Used only to validate the sender's camera origin against nearby walls; the remote signal itself passes through walls.")]
        [SerializeField] private LayerMask wallLayer = 1;

        [Header("Presentation")]
        [SerializeField] private Animator buttonAnimator;
        [SerializeField] private Renderer antennaIndicator;
        [SerializeField] private Color idleIndicatorColor = new(0.915f, 0.525f, 0f, 1f);
        [SerializeField] private Color targetIndicatorColor = new(0.25f, 0.95f, 0.55f, 1f);
        [SerializeField] private Color signalSuccessColor = new(0.15f, 1f, 0.25f, 1f);
        [SerializeField] private Color signalMissColor = new(1f, 0.25f, 0.15f, 1f);
        [SerializeField, Min(0.05f)] private float signalFlashDuration = 0.25f;

        private static readonly int PressStateHash = Animator.StringToHash("Press");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private readonly RaycastHit[] hitBuffer = new RaycastHit[24];
        private MaterialPropertyBlock indicatorProperties;
        private Color lastAppliedColor;
        private bool hasAppliedIndicatorColor;
        private float nextLocalUseTime;
        private float nextServerUseTime;
        private float signalFlashUntil;
        private Color activeFlashColor;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            nextLocalUseTime = 0f;
            nextServerUseTime = 0f;
            signalFlashUntil = 0f;
            hasAppliedIndicatorColor = false;
            SetIndicatorColor(idleIndicatorColor);
        }

        public override void OnNetworkDespawn()
        {
            signalFlashUntil = 0f;
            SetIndicatorColor(idleIndicatorColor);
            base.OnNetworkDespawn();
        }

        protected override void OnDisable()
        {
            signalFlashUntil = 0f;
            SetIndicatorColor(idleIndicatorColor);
            base.OnDisable();
        }

        private void Update()
        {
            if (!IsSpawned) return;

            if (Time.time < signalFlashUntil)
            {
                SetIndicatorColor(activeFlashColor);
                return;
            }

            if (IsClient && NetworkManager != null && IsHeldByClient(NetworkManager.LocalClientId))
            {
                CameraMovement aimCamera = CameraMovement.Instance;
                if (aimCamera != null &&
                    TryFindTarget(aimCamera.transform.position, aimCamera.transform.forward, out _))
                {
                    SetIndicatorColor(targetIndicatorColor);
                    return;
                }
            }

            SetIndicatorColor(idleIndicatorColor);
        }

        protected override void ExecuteItemAction(GameObject player)
        {
            if (!IsClient || !IsSpawned || Time.time < nextLocalUseTime) return;

            CameraMovement aimCamera = CameraMovement.Instance;
            if (aimCamera == null) return;

            nextLocalUseTime = Time.time + useCooldown;
            PlayPressAnimation();
            ActivateRemoteServerRpc(aimCamera.transform.position, aimCamera.transform.forward);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void ActivateRemoteServerRpc(Vector3 origin, Vector3 forward, RpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (!TryGetUsableHolderServer(sender, out Inventory holder) ||
                Time.time < nextServerUseTime ||
                !IsValidAim(holder, origin, forward, wallLayer))
            {
                return;
            }

            nextServerUseTime = Time.time + useCooldown;
            UpdateRemoteHeldPose();

            bool activated = TryFindTarget(origin, forward, out Item target) && target.TryRemoteActivateServer();
            PlayUseFeedbackClientRpc(sender, activated);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void PlayUseFeedbackClientRpc(ulong senderClientId, bool activated)
        {
            if (NetworkManager != null && NetworkManager.LocalClientId != senderClientId)
            {
                PlayPressAnimation();
                PlayRemoteClickSound();
            }

            activeFlashColor = activated ? signalSuccessColor : signalMissColor;
            signalFlashUntil = Time.time + signalFlashDuration;
            SetIndicatorColor(activeFlashColor);
        }

        private bool TryFindTarget(Vector3 origin, Vector3 forward, out Item bestTarget)
        {
            bestTarget = null;
            if (forward.sqrMagnitude <= Mathf.Epsilon) return false;
            forward.Normalize();

            // Query only itemLayer with triggers ignored so walls never block the radio signal.
            int directCount = Physics.RaycastNonAlloc(
                origin,
                forward,
                hitBuffer,
                maxRange,
                itemLayer,
                QueryTriggerInteraction.Ignore);

            float closestDistance = float.PositiveInfinity;
            for (int i = 0; i < directCount; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider == null) continue;
                Item candidate = hit.collider.GetComponentInParent<Item>();
                if (candidate == null || candidate == this || !candidate.CanBeRemotelyActivated) continue;

                if (hit.distance < closestDistance)
                {
                    closestDistance = hit.distance;
                    bestTarget = candidate;
                }
            }

            if (bestTarget != null || aimAssistRadius <= 0f) return bestTarget != null;

            int assistCount = Physics.SphereCastNonAlloc(
                origin,
                aimAssistRadius,
                forward,
                hitBuffer,
                maxRange,
                itemLayer,
                QueryTriggerInteraction.Ignore);

            float bestPerpSqr = float.PositiveInfinity;
            float bestRayDistance = float.PositiveInfinity;
            float maxDistanceSqr = (maxRange + aimAssistRadius) * (maxRange + aimAssistRadius);

            for (int i = 0; i < assistCount; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider == null) continue;
                Item candidate = hit.collider.GetComponentInParent<Item>();
                if (candidate == null || candidate == this || !candidate.CanBeRemotelyActivated) continue;

                Vector3 toCandidate = candidate.transform.position - origin;
                if (toCandidate.sqrMagnitude > maxDistanceSqr) continue;

                float alongRay = Vector3.Dot(toCandidate, forward);
                if (alongRay < 0f || alongRay > maxRange + aimAssistRadius) continue;

                Vector3 closestPointOnRay = origin + forward * Mathf.Clamp(alongRay, 0f, maxRange);
                float perpSqr = (candidate.transform.position - closestPointOnRay).sqrMagnitude;

                if (perpSqr < bestPerpSqr - 0.0001f ||
                    (Mathf.Abs(perpSqr - bestPerpSqr) <= 0.0001f && hit.distance < bestRayDistance))
                {
                    bestPerpSqr = perpSqr;
                    bestRayDistance = hit.distance;
                    bestTarget = candidate;
                }
            }

            return bestTarget != null;
        }

        private void PlayPressAnimation()
        {
            if (buttonAnimator != null)
            {
                buttonAnimator.Play(PressStateHash, 0, 0f);
            }
        }

        private void PlayRemoteClickSound()
        {
            if (clickSounds == null || clickSounds.Length == 0 || audioSource == null) return;

            float pitchOffset = Random.Range(-pitchVariation, pitchVariation);
            audioSource.pitch = Mathf.Clamp(1.0f + pitchOffset, 0.5f, 2.0f);
            audioSource.PlayOneShot(clickSounds[Random.Range(0, clickSounds.Length)]);
        }

        private void SetIndicatorColor(Color color)
        {
            if (antennaIndicator == null || (hasAppliedIndicatorColor && color == lastAppliedColor)) return;

            indicatorProperties ??= new MaterialPropertyBlock();
            antennaIndicator.GetPropertyBlock(indicatorProperties);
            indicatorProperties.SetColor(BaseColorId, color);
            indicatorProperties.SetColor(ColorId, color);
            indicatorProperties.SetColor(EmissionColorId, color);
            antennaIndicator.SetPropertyBlock(indicatorProperties);
            lastAppliedColor = color;
            hasAppliedIndicatorColor = true;
        }
    }
}
