using Enemy;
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
        private EntityDetector detector;
        private float nextShotTimeLocal;
        private float nextShotTimeServer;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            detector = GetComponent<EntityDetector>();
            nextShotTimeLocal = 0f;
            nextShotTimeServer = 0f;
        }

        protected override void ExecuteItemAction(GameObject player)
        {
            if (!IsClient || !IsSpawned || Time.time < nextShotTimeLocal) return;

            nextShotTimeLocal = Time.time + ShotInterval;
            PlayShot();
            FireServerRpc(detector.EyePosition, transform.forward);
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

            PlayShotRpc(excludedFxClientId);
            return true;
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void PlayShotRpc(ulong sender)
        {
            if (NetworkManager.LocalClientId != sender) PlayShot();
        }

        private void PlayShot()
        {
            if (particle != null) particle.Play();
        }
    }
}
