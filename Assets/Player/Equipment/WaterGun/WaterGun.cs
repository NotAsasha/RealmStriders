using Enemy;
using Player.Movement;
using Unity.Netcode;
using UnityEngine;

namespace Player.Equipment.WaterGun
{
    [RequireComponent(typeof(EntityDetector))]
    public class WaterGun : Item
    {
        [SerializeField] private float effectTime = 2f;
        [SerializeField] private ParticleSystem particle;

        private const float ShotInterval = 0.1f;
        private const float DefaultVisualSprayRange = 14f;
        private static readonly Vector3 NozzleLocalOffset = new Vector3(0f, 0.04f, 0.38f);
        private EntityDetector detector;
        private WaterStreamVisuals streamVisuals;
        private float nextShotTimeLocal;
        private float nextShotTimeServer;

        public override void Awake()
        {
            base.Awake();
            streamVisuals = GetComponent<WaterStreamVisuals>();
            if (streamVisuals == null)
            {
                streamVisuals = gameObject.AddComponent<WaterStreamVisuals>();
            }
            streamVisuals.SetMuzzleLocalOffset(NozzleLocalOffset);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            detector = GetComponent<EntityDetector>();
            nextShotTimeLocal = 0f;
            nextShotTimeServer = 0f;
        }

        protected override void ExecuteItemAction(GameObject player)
        {
            if (!IsClient || !IsSpawned || Time.time < nextShotTimeLocal || detector == null) return;

            nextShotTimeLocal = Time.time + ShotInterval;
            var camera = CameraMovement.Instance;
            Vector3 origin = camera != null ? camera.transform.position : detector.EyePosition;
            Vector3 forward = camera != null ? camera.transform.forward : transform.forward;
            Transform ignoredRoot = player != null ? player.transform : null;
            GameObject predictedTarget = detector.EntityInSight(origin, forward, true, ignoredRoot);
            Vector3 endpoint = ResolveWaterEndpoint(origin, forward, predictedTarget, out bool hitSurface);
            PlayShot(endpoint, hitSurface);
            FireServerRpc(origin, forward);
        }

        public override bool CanBeRemotelyActivated => CanAcceptRemoteActivation;

        public override bool TryRemoteActivateServer()
        {
            if (!IsServer || !CanAcceptRemoteActivation) return false;
            return TryFireServer(detector != null ? detector.EyePosition : transform.position, transform.forward,
                ignoredRoot: null, excludedFxClientId: ulong.MaxValue);
        }

        [Rpc(SendTo.Server)]
        private void FireServerRpc(Vector3 origin, Vector3 forward, RpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (detector == null || !TryGetUsableHolderServer(sender, out var holder) ||
                !IsValidAim(holder, origin, forward, detector.WallLayer)) return;

            TryFireServer(origin, forward, holder.transform, sender);
        }

        private bool TryFireServer(Vector3 origin, Vector3 forward, Transform ignoredRoot, ulong excludedFxClientId)
        {
            if (detector == null || Time.time < nextShotTimeServer) return false;

            nextShotTimeServer = Time.time + ShotInterval;
            GameObject target = detector.EntityInSight(origin, forward, true, ignoredRoot);
            if (target != null && target.TryGetComponent<Entity>(out var entity) && entity.IsSpawned)
            {
                entity.ApplyEffect(EffectType.Water, effectTime);
            }

            Vector3 endpoint = ResolveWaterEndpoint(origin, forward, target, out bool hitSurface);
            PlayShotRpc(excludedFxClientId, endpoint, hitSurface);
            return true;
        }

        private Vector3 ResolveWaterEndpoint(Vector3 origin, Vector3 forward, GameObject detectedTarget, out bool hitSurface)
        {
            float sprayRange = detector != null ? Mathf.Max(8f, detector.ViewDistance) : DefaultVisualSprayRange;
            if (detectedTarget != null && detectedTarget.TryGetComponent<Entity>(out var entity))
            {
                hitSurface = true;
                return entity.GetVisualCenterWorld();
            }

            if (detector != null && Physics.Raycast(origin, forward, out RaycastHit wallHit, sprayRange, detector.WallLayer, QueryTriggerInteraction.Ignore))
            {
                hitSurface = true;
                return wallHit.point;
            }

            hitSurface = false;
            return origin + forward * Mathf.Min(sprayRange, 12f);
        }

        private Vector3 GetMuzzleWorldPosition()
        {
            return transform.TransformPoint(NozzleLocalOffset);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void PlayShotRpc(ulong sender, Vector3 endpoint, bool hitSurface)
        {
            if (NetworkManager.LocalClientId != sender) PlayShot(endpoint, hitSurface);
        }

        private void PlayShot(Vector3 endpoint, bool hitSurface)
        {
            if (streamVisuals == null)
            {
                streamVisuals = GetComponent<WaterStreamVisuals>() ?? gameObject.AddComponent<WaterStreamVisuals>();
                streamVisuals.SetMuzzleLocalOffset(NozzleLocalOffset);
            }
            streamVisuals.PlayStream(GetMuzzleWorldPosition(), endpoint, hitSurface);
            PlayShotAudio();
        }

        private void PlayShotAudio()
        {
            if (audioSource == null) TryGetComponent(out audioSource);
            if (audioSource == null || !audioSource.isActiveAndEnabled) return;

            AudioClip clip = audioSource.clip;
            if (clip == null) return;

            float pitchOffset = Random.Range(-pitchVariation, pitchVariation);
            audioSource.pitch = Mathf.Clamp(1f + pitchOffset, 0.5f, 2f);
            audioSource.PlayOneShot(clip);
        }
    }
}
