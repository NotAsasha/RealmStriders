using System;
using System.Collections.Generic;
using SteamAudio;
using UnityEngine;
using UnityEngine.SceneManagement;
using Vector3 = UnityEngine.Vector3;
using Scene = UnityEngine.SceneManagement.Scene;

namespace Game.Audio
{
    [DisallowMultipleComponent]
    public sealed class SceneAcoustics : MonoBehaviour
    {
        public struct SourceProfile
        {
            public OcclusionType occlusionType;
            public float occlusionRadius;
            public int occlusionSamples;
            public int maxTransmissionSurfaces;
            public float directMixLevel;
            public float pathingMixLevel;
            public bool normalizePathingEQ;

            public static SourceProfile Capture(SteamAudioSource source)
            {
                return new SourceProfile
                {
                    occlusionType = source.occlusionType,
                    occlusionRadius = source.occlusionRadius,
                    occlusionSamples = source.occlusionSamples,
                    maxTransmissionSurfaces = source.maxTransmissionSurfaces,
                    directMixLevel = source.directMixLevel,
                    pathingMixLevel = source.pathingMixLevel,
                    normalizePathingEQ = source.normalizePathingEQ
                };
            }

            public void ApplyTo(SteamAudioSource source)
            {
                source.occlusionType = occlusionType;
                source.occlusionRadius = occlusionRadius;
                source.occlusionSamples = occlusionSamples;
                source.maxTransmissionSurfaces = maxTransmissionSurfaces;
                source.directMixLevel = directMixLevel;
                source.pathingMixLevel = pathingMixLevel;
                source.normalizePathingEQ = normalizePathingEQ;
            }
        }

        [SerializeField] private SteamAudioProbeBatch probeBatch;

        [Header("Optional Scene Source Profile")]
        [SerializeField] private bool overrideSourceProfile;
        [SerializeField] private OcclusionType occlusionType = OcclusionType.Volumetric;
        [SerializeField, Range(0f, 4f)] private float occlusionRadius = 0.45f;
        [SerializeField, Range(1, 128)] private int occlusionSamples = 16;
        [SerializeField, Range(1, 8)] private int maxTransmissionSurfaces = 2;
        [SerializeField, Range(0f, 1f)] private float directMixLevel = 0.75f;
        [SerializeField, Range(0f, 10f)] private float pathingMixLevel = 1.65f;
        [SerializeField] private bool normalizePathingEQ = true;

        private static readonly Dictionary<ulong, SceneAcoustics> Environments = new Dictionary<ulong, SceneAcoustics>();
        public static event Action Changed;
        public SteamAudioProbeBatch ProbeBatch => probeBatch;
        public bool OverridesSourceProfile => overrideSourceProfile;

        public static void ApplySourceProfile(
            SteamAudioSource source,
            SceneAcoustics environment,
            ref SourceProfile baseline,
            ref bool hasBaseline)
        {
            if (source == null) return;
            if (!hasBaseline)
            {
                baseline = SourceProfile.Capture(source);
                hasBaseline = true;
            }

            if (environment != null && environment.overrideSourceProfile)
            {
                source.occlusionType = environment.occlusionType;
                source.occlusionRadius = environment.occlusionRadius;
                source.occlusionSamples = environment.occlusionSamples;
                source.maxTransmissionSurfaces = environment.maxTransmissionSurfaces;
                source.directMixLevel = environment.directMixLevel;
                source.pathingMixLevel = environment.pathingMixLevel;
                source.normalizePathingEQ = environment.normalizePathingEQ;
            }
            else
            {
                baseline.ApplyTo(source);
            }
        }

        public static void RestoreSourceProfile(
            SteamAudioSource source,
            ref SourceProfile baseline,
            ref bool hasBaseline)
        {
            if (source == null || !hasBaseline) return;
            baseline.ApplyTo(source);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry()
        {
            Environments.Clear();
            Changed = null;
        }

        private void OnEnable()
        {
            if (probeBatch == null) return;
            Environments[gameObject.scene.handle.GetRawData()] = this;
            Changed?.Invoke();
        }

        private void OnDisable()
        {
            if (Environments.TryGetValue(gameObject.scene.handle.GetRawData(), out SceneAcoustics current) && current == this)
            {
                Environments.Remove(gameObject.scene.handle.GetRawData());
                Changed?.Invoke();
            }
        }

        public static bool TryGet(Scene scene, out SceneAcoustics environment)
        {
            return Environments.TryGetValue(scene.handle.GetRawData(), out environment);
        }

        public static bool TryGetAtPosition(Scene preferredScene, Vector3 position, out SceneAcoustics environment)
        {
            if (TryGet(preferredScene, out environment) && environment.Contains(position)) return true;
            // Persistent players can enter an additive mission without changing their owning scene.
            foreach (SceneAcoustics candidate in Environments.Values)
            {
                if (candidate == null || !candidate.Contains(position)) continue;
                environment = candidate;
                return true;
            }
            environment = null;
            return false;
        }

        public bool Contains(Vector3 position)
        {
            Vector3 local = probeBatch.transform.InverseTransformPoint(position);
            return Mathf.Abs(local.x) <= 0.5f && Mathf.Abs(local.y) <= 0.5f && Mathf.Abs(local.z) <= 0.5f;
        }
    }
}
