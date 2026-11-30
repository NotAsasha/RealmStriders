using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace Enemy
{
    public class SoundProducer : NetworkBehaviour
    {
        [SerializeField] Transform soundEmitor;
        [SerializeField] float soundRadius = 20.0f;
        [SerializeField] float continuousNoiseInterval = 0.35f;
        [SerializeField] float refreshedNoiseTimeout = 0.5f;
        [SerializeField] LayerMask entityLayer;
        //[SerializeField] LayerMask wallLayer;

        [SerializeField] AudioSource source;
        [SerializeField] List<AudioClip> clip;

        bool continuousNoiseRequested;
        bool continuousNoisePersistent;
        float lastNoiseRefreshTime = float.NegativeInfinity;
        float nextContinuousNoiseTime;
        private Collider[] hitColliders = new Collider[32];
        private readonly HashSet<Enemy> luredInTick = new();

        public void EmitSoundServer(int soundIndex = 0, bool singleLure = false)
        {
            if (!IsServer) return;
            if (!soundEmitor) soundEmitor = transform;

            if (source != null && clip != null && soundIndex >= 0 && soundIndex < clip.Count)
            {
                source.clip = clip[soundIndex];
                source.Play();
                EmitSoundClientRpc(soundIndex);
            }

            LureEnemies(soundEmitor.position, singleLure);
        }

        public void StartContinuousNoise()
        {
            if (!IsServer) return;
            if (continuousNoiseRequested && continuousNoisePersistent) return;

            continuousNoiseRequested = true;
            continuousNoisePersistent = true;
            nextContinuousNoiseTime = 0f;
        }

        public void RefreshContinuousNoise()
        {
            if (!IsServer) return;

            continuousNoiseRequested = true;
            continuousNoisePersistent = false;
            lastNoiseRefreshTime = Time.time;
        }

        public void StopContinuousNoise()
        {
            if (!IsServer) return;

            continuousNoiseRequested = false;
            continuousNoisePersistent = false;
        }

        private void Update()
        {
            if (!IsServer || !continuousNoiseRequested) return;
            if (!continuousNoisePersistent && Time.time > lastNoiseRefreshTime + refreshedNoiseTimeout)
            {
                continuousNoiseRequested = false;
                return;
            }

            if (Time.time < nextContinuousNoiseTime) return;

            nextContinuousNoiseTime = Time.time + Mathf.Max(continuousNoiseInterval, 0.05f);
            LureEnemies(soundEmitor != null ? soundEmitor.position : transform.position, false);
        }

        private void LureEnemies(Vector3 position, bool singleLure)
        {
            int count = Physics.OverlapSphereNonAlloc(position, soundRadius, hitColliders, entityLayer);
            while (count == hitColliders.Length)
            {
                System.Array.Resize(ref hitColliders, hitColliders.Length * 2);
                count = Physics.OverlapSphereNonAlloc(position, soundRadius, hitColliders, entityLayer);
            }

            luredInTick.Clear();
            for (int i = 0; i < count; i++)
            {
                Collider entity = hitColliders[i];
                hitColliders[i] = null;
                if (entity == null || entity.gameObject == gameObject) continue;

                var enemy = entity.GetComponentInParent<Enemy>();
                if (enemy != null && luredInTick.Add(enemy))
                {
                    enemy.Lure(position);
                    if (singleLure)
                    {
                        for (int j = i + 1; j < count; j++)
                        {
                            hitColliders[j] = null;
                        }
                        break;
                    }
                }
            }
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        private void EmitSoundClientRpc(int soundIndex)
        {
            if (IsServer || source == null || clip == null || soundIndex < 0 || soundIndex >= clip.Count) return;

            source.clip = clip[soundIndex];
            source.Play();
        }

        public void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.blueViolet;
            if (soundEmitor == null || soundRadius == 0) return;
            Gizmos.DrawWireSphere(soundEmitor.position, soundRadius);
        }
    }
}
