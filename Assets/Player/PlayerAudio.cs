using System;
using Game.Audio;
using Player.Movement;
using SteamAudio;
using Unity.Netcode;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace Player
{
    [DisallowMultipleComponent]
    public sealed class PlayerAudio : NetworkBehaviour
    {
        private const float MinStepPitch = 0.72f;
        private const float MaxStepPitch = 1.25f;
        private const float MinStepVolumeScale = 0.2f;
        private const float MaxStepVolumeScale = 1.3f;

        [Serializable]
        public sealed class Emitter
        {
            public AudioSource audioSource;
            public SteamAudioSource acousticSource;
        }

        [SerializeField] private Human human;
        [Header("Footsteps")]
        [SerializeField] private AudioSource footstepSource;
        [SerializeField] private AudioClip[] footstepClips = Array.Empty<AudioClip>();
        [SerializeField, Min(0.1f)] private float minimumNetworkStepInterval = 0.24f;
        [Header("Acoustics")]
        [SerializeField] private Emitter[] emitters = Array.Empty<Emitter>();
        [SerializeField, Min(0.05f)] private float refreshInterval = 0.1f;

        private float nextLocalStep;
        private float lastLocalStepTime = float.NegativeInfinity;
        private double nextServerStep;
        private float nextRefresh;
        private int lastFootstepClipIndex = -1;
        private SceneAcoustics.SourceProfile[] emitterBaselines;
        private bool[] hasEmitterBaseline;

        private void EnsureBaselineBuffers()
        {
            if (emitterBaselines == null || emitterBaselines.Length != emitters.Length)
            {
                emitterBaselines = new SceneAcoustics.SourceProfile[emitters.Length];
                hasEmitterBaseline = new bool[emitters.Length];
            }
        }

        public override void OnNetworkSpawn()
        {
            nextLocalStep = 0f;
            lastLocalStepTime = float.NegativeInfinity;
            nextServerStep = 0d;
            nextRefresh = 0f;
            lastFootstepClipIndex = -1;

            for (int i = 0; i < emitters.Length; i++)
            {
                Emitter emitter = emitters[i];
                if (emitter == null || emitter.audioSource == null) continue;

                // The owner keeps personal feedback; other players are physical sound sources.
                bool spatial = IsClient && !IsOwner;
                emitter.audioSource.spatialBlend = spatial ? 1f : 0f;
                emitter.audioSource.spatialize = spatial;
                emitter.audioSource.spatializePostEffects = spatial;
                if (emitter.acousticSource != null)
                {
                    emitter.acousticSource.enabled = spatial;
                }
            }

            if (!IsClient || IsOwner) return;
            SceneAcoustics.Changed += RefreshAcoustics;
            RefreshAcoustics();
        }

        public override void OnNetworkDespawn()
        {
            SceneAcoustics.Changed -= RefreshAcoustics;
            EnsureBaselineBuffers();
            for (int i = 0; i < emitters.Length; i++)
            {
                Emitter emitter = emitters[i];
                if (emitter == null) continue;

                if (emitter.audioSource != null)
                {
                    emitter.audioSource.Stop();
                }

                if (emitter.acousticSource != null)
                {
                    emitter.acousticSource.pathing = false;
                    emitter.acousticSource.pathingProbeBatch = null;
                    SceneAcoustics.RestoreSourceProfile(emitter.acousticSource, ref emitterBaselines[i], ref hasEmitterBaseline[i]);
                    emitter.acousticSource.enabled = false;
                }
            }
        }

        public void PlayFootstep(float interval, float volumeScale = 1f)
        {
            float now = Time.unscaledTime;
            if (!IsSpawned || !IsClient || !IsOwner || !CanStep() || now < nextLocalStep || footstepClips.Length == 0) return;

            int clipIndex = ChooseNextClipIndex();
            float pitch = UnityEngine.Random.Range(0.85f, 1.18f);
            float clampedVolume = Mathf.Clamp(volumeScale, MinStepVolumeScale, MaxStepVolumeScale);

            lastLocalStepTime = now;
            nextLocalStep = now + Mathf.Max(minimumNetworkStepInterval, interval);
            PlayStep(clipIndex, pitch, clampedVolume);
            RequestFootstepRpc(clipIndex, pitch, clampedVolume);
        }

        public void PlayLandingFootstep(float impactSpeed)
        {
            float now = Time.unscaledTime;
            if (!IsSpawned || !IsClient || !IsOwner || !CanStep() || footstepClips.Length == 0) return;
            if (now < lastLocalStepTime + minimumNetworkStepInterval) return;

            int clipIndex = ChooseNextClipIndex();
            float impactT = Mathf.InverseLerp(2.5f, 16f, impactSpeed);
            float pitch = Mathf.Lerp(0.92f, 0.76f, impactT) + UnityEngine.Random.Range(-0.04f, 0.04f);
            pitch = Mathf.Clamp(pitch, MinStepPitch, MaxStepPitch);
            float volumeScale = Mathf.Lerp(0.65f, 1.25f, impactT);

            lastLocalStepTime = now;
            nextLocalStep = now + minimumNetworkStepInterval;
            PlayStep(clipIndex, pitch, volumeScale);
            RequestFootstepRpc(clipIndex, pitch, volumeScale);
        }

        private int ChooseNextClipIndex()
        {
            if (footstepClips.Length <= 1) return 0;

            int clipIndex = UnityEngine.Random.Range(0, footstepClips.Length);
            if (clipIndex == lastFootstepClipIndex)
            {
                clipIndex = (clipIndex + 1 + UnityEngine.Random.Range(0, footstepClips.Length - 1)) % footstepClips.Length;
            }
            lastFootstepClipIndex = clipIndex;
            return clipIndex;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner, Delivery = RpcDelivery.Unreliable)]
        private void RequestFootstepRpc(int clipIndex, float pitch, float volumeScale)
        {
            if (!IsServer || !IsSpawned || !CanStep() || Time.unscaledTimeAsDouble < nextServerStep ||
                clipIndex < 0 || clipIndex >= footstepClips.Length || footstepClips[clipIndex] == null ||
                !float.IsFinite(pitch) || pitch < MinStepPitch || pitch > MaxStepPitch ||
                !float.IsFinite(volumeScale) || volumeScale < MinStepVolumeScale || volumeScale > MaxStepVolumeScale)
            {
                return;
            }

            nextServerStep = Time.unscaledTimeAsDouble + minimumNetworkStepInterval;
            PlayFootstepRpc(clipIndex, pitch, volumeScale);
        }

        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server, Delivery = RpcDelivery.Unreliable)]
        private void PlayFootstepRpc(int clipIndex, float pitch, float volumeScale)
        {
            // Prediction already played the owner's step, including when the owner is the host.
            if (!IsClient || IsOwner || !CanStep()) return;
            PlayStep(clipIndex, pitch, volumeScale);
        }

        private bool CanStep()
        {
            return human == null || (!human.isDead.Value && !human.IsBeingCaptured && !human.IsEffectActive(EffectType.Freeze));
        }

        private void PlayStep(int clipIndex, float pitch, float volumeScale)
        {
            if (footstepSource == null || clipIndex < 0 || clipIndex >= footstepClips.Length || footstepClips[clipIndex] == null) return;
            footstepSource.pitch = pitch;
            footstepSource.PlayOneShot(footstepClips[clipIndex], Mathf.Clamp(volumeScale, MinStepVolumeScale, MaxStepVolumeScale));
        }

        private void Update()
        {
            if (!IsSpawned || !IsClient || IsOwner || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + refreshInterval;
            RefreshAcoustics();
        }

        private void RefreshAcoustics()
        {
            if (IsOwner) return;
            CameraMovement camera = CameraMovement.Instance;
            Transform listener = camera != null
                ? (camera.AudioListenerTransform != null ? camera.AudioListenerTransform : camera.transform)
                : null;
            EnsureBaselineBuffers();

            Vector3 bodySamplePosition = transform.position + Vector3.up;
            SceneAcoustics.TryGetAtPosition(gameObject.scene, bodySamplePosition, out SceneAcoustics bodyEnvironment);
            bool bodyListenerCovered = listener != null && bodyEnvironment != null && bodyEnvironment.Contains(listener.position);

            for (int i = 0; i < emitters.Length; i++)
            {
                Emitter emitter = emitters[i];
                if (emitter == null || emitter.audioSource == null || emitter.acousticSource == null) continue;

                Vector3 emitterPosition = emitter.audioSource.transform.position;
                float range = emitter.audioSource.maxDistance + 2f;
                float activeRange = range + 2f;
                float sqrDist = listener != null
                    ? (emitterPosition - listener.position).sqrMagnitude
                    : float.PositiveInfinity;
                bool audible = listener != null && emitter.audioSource.isActiveAndEnabled &&
                    !emitter.audioSource.mute && sqrDist <= activeRange * activeRange;
                if (!audible)
                {
                    emitter.acousticSource.pathing = false;
                    emitter.acousticSource.pathingProbeBatch = null;
                    emitter.acousticSource.occlusion = false;
                    emitter.acousticSource.transmission = false;
                    continue;
                }

                SceneAcoustics environment = bodyEnvironment;
                bool listenerCovered = bodyListenerCovered;
                if (environment == null || !environment.Contains(emitterPosition))
                {
                    SceneAcoustics.TryGetAtPosition(gameObject.scene, emitterPosition, out environment);
                    listenerCovered = listener != null && environment != null && environment.Contains(listener.position);
                }

                SceneAcoustics.ApplySourceProfile(emitter.acousticSource, environment, ref emitterBaselines[i], ref hasEmitterBaseline[i]);
                emitter.acousticSource.occlusion = true;
                emitter.acousticSource.transmission = true;
                bool covered = listenerCovered && environment != null && environment.Contains(emitterPosition);
                emitter.acousticSource.pathingProbeBatch = environment != null ? environment.ProbeBatch : null;
                emitter.acousticSource.pathing = covered && sqrDist <= range * range;
            }
        }
    }
}
