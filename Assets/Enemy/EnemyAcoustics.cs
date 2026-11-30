using System;
using Game.Audio;
using Player.Movement;
using SteamAudio;
using Unity.Netcode;
using UnityEngine;

namespace Enemy
{
    [DisallowMultipleComponent]
    public sealed class EnemyAcoustics : NetworkBehaviour
    {
        [Serializable]
        public sealed class Emitter
        {
            public AudioSource audioSource;
            public SteamAudioSource acousticSource;
        }

        [SerializeField] private Emitter[] emitters = Array.Empty<Emitter>();
        [SerializeField, Min(0.05f)] private float refreshInterval = 0.1f;
        private float nextRefresh;

        public override void OnNetworkSpawn()
        {
            if (!IsClient)
            {
                Clear();
                return;
            }
            SceneAcoustics.Changed += Refresh;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            SceneAcoustics.Changed -= Refresh;
            Clear();
        }

        private void Update()
        {
            if (!IsSpawned || !IsClient || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + refreshInterval;
            Refresh();
        }

        private void Refresh()
        {
            SceneAcoustics.TryGet(gameObject.scene, out SceneAcoustics environment);
            CameraMovement camera = CameraMovement.Instance;
            Transform listener = camera != null
                ? (camera.AudioListenerTransform != null ? camera.AudioListenerTransform : camera.transform)
                : null;
            bool listenerCovered = listener != null && environment != null && environment.Contains(listener.position);
            for (int i = 0; i < emitters.Length; i++)
            {
                Emitter emitter = emitters[i];
                if (emitter.audioSource == null || emitter.acousticSource == null) continue;

                float range = emitter.audioSource.maxDistance + 2f;
                float activeRange = range + 2f;
                bool withinActiveRange = listener != null &&
                    emitter.audioSource.isActiveAndEnabled &&
                    !emitter.audioSource.mute &&
                    (emitter.audioSource.transform.position - listener.position).sqrMagnitude <= activeRange * activeRange;

                if (!withinActiveRange)
                {
                    emitter.acousticSource.pathing = false;
                    emitter.acousticSource.pathingProbeBatch = null;
                    emitter.acousticSource.occlusion = false;
                    emitter.acousticSource.transmission = false;
                    continue;
                }

                emitter.acousticSource.occlusion = true;
                emitter.acousticSource.transmission = true;
                bool covered = listenerCovered && environment.Contains(emitter.audioSource.transform.position);
                bool nearby = covered && (emitter.audioSource.transform.position - listener.position).sqrMagnitude <= range * range;
                emitter.acousticSource.pathingProbeBatch = environment != null ? environment.ProbeBatch : null;
                // Keep direct spatial audio outside a baked mission, and avoid computing
                // inaudible routes for distant enemies. No scene/component searches.
                emitter.acousticSource.pathing = nearby;
            }
        }

        private void Clear()
        {
            for (int i = 0; i < emitters.Length; i++)
            {
                SteamAudioSource source = emitters[i].acousticSource;
                if (source == null) continue;
                source.pathing = false;
                source.pathingProbeBatch = null;
                source.occlusion = false;
                source.transmission = false;
            }
        }
    }
}
