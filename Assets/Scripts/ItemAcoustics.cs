using System.Collections;
using System.Collections.Generic;
using Player.Movement;
using SteamAudio;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace Game.Audio
{
    [DisallowMultipleComponent]
    public sealed class ItemAcoustics : MonoBehaviour
    {
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private SteamAudioSource acousticSource;
        private static readonly Stack<ItemAcoustics> oneShotPool = new();
        private float nextRefresh;
        private Coroutine returnRoutine;
        private bool isInPool;
        private SceneAcoustics.SourceProfile sourceBaseline;
        private bool hasSourceBaseline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOneShotPool() => oneShotPool.Clear();

        private void OnEnable()
        {
            SceneAcoustics.Changed += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            SceneAcoustics.Changed -= Refresh;
            if (returnRoutine != null)
            {
                StopCoroutine(returnRoutine);
                returnRoutine = null;
            }
            if (acousticSource == null) return;
            acousticSource.pathing = false;
            acousticSource.pathingProbeBatch = null;
            SceneAcoustics.RestoreSourceProfile(acousticSource, ref sourceBaseline, ref hasSourceBaseline);
        }

        private void Update()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            Refresh();
        }

        private void Refresh()
        {
            if (audioSource == null || acousticSource == null) return;
            Transform listener = CameraMovement.Instance != null ? CameraMovement.Instance.AudioListenerTransform : null;
            float range = audioSource.maxDistance;
            float activeRange = range + 4f;
            bool withinAudibleRange = audioSource.isActiveAndEnabled && !audioSource.mute &&
                listener != null && (transform.position - listener.position).sqrMagnitude <= activeRange * activeRange;
            if (!withinAudibleRange)
            {
                acousticSource.pathing = false;
                acousticSource.pathingProbeBatch = null;
                acousticSource.occlusion = false;
                acousticSource.transmission = false;
                return;
            }

            SceneAcoustics.TryGetAtPosition(gameObject.scene, transform.position, out SceneAcoustics environment);
            SceneAcoustics.ApplySourceProfile(acousticSource, environment, ref sourceBaseline, ref hasSourceBaseline);
            acousticSource.occlusion = true;
            acousticSource.transmission = true;
            acousticSource.pathingProbeBatch = environment != null ? environment.ProbeBatch : null;
            // Inventory owns mute/playback; acoustic binding must never unmute a stored item.
            acousticSource.pathing = environment != null && environment.Contains(listener.position) &&
                (transform.position - listener.position).sqrMagnitude < range * range;
        }

        public static void Configure(SteamAudioSource source)
        {
            source.distanceAttenuation = true;
            source.distanceAttenuationInput = DistanceAttenuationInput.CurveDriven;
            source.interpolation = HRTFInterpolation.Bilinear;
            source.occlusion = true;
            source.transmission = true;
            source.transmissionType = TransmissionType.FrequencyDependent;
            source.maxTransmissionSurfaces = 2;
            source.directMixLevel = 1f;
            source.pathingMixLevel = 0.8f;
            source.pathing = false;
            source.pathingProbeBatch = null;
            source.pathValidation = true;
            source.findAlternatePaths = true;
            source.applyHRTFToPathing = true;
            source.reflections = false;
        }

        public static void PlayAt(AudioClip clip, Vector3 position, AudioSource template)
        {
            if (clip == null || template == null) return;

            ItemAcoustics binding = null;
            while (oneShotPool.Count > 0)
            {
                ItemAcoustics candidate = oneShotPool.Pop();
                if (candidate != null)
                {
                    binding = candidate;
                    break;
                }
            }

            AudioSource audio;
            if (binding == null)
            {
                var emitter = new GameObject("Item one-shot audio");
                emitter.SetActive(false);
                DontDestroyOnLoad(emitter);
                audio = emitter.AddComponent<AudioSource>();
                var acoustic = emitter.AddComponent<SteamAudioSource>();
                Configure(acoustic);
                binding = emitter.AddComponent<ItemAcoustics>();
                binding.audioSource = audio;
                binding.acousticSource = acoustic;
            }
            else
            {
                audio = binding.audioSource;
            }

            binding.isInPool = false;
            binding.transform.position = position;
            audio.clip = clip;
            audio.time = 0f;
            audio.loop = false;
            audio.mute = false;
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.spatialize = true;
            audio.spatializePostEffects = true;
            audio.dopplerLevel = 0f;
            audio.volume = template.volume;
            audio.pitch = template.pitch;
            audio.priority = template.priority;
            audio.outputAudioMixerGroup = template.outputAudioMixerGroup;
            audio.minDistance = template.minDistance;
            audio.maxDistance = template.maxDistance;
            audio.rolloffMode = template.rolloffMode;
            if (audio.rolloffMode == AudioRolloffMode.Custom)
                audio.SetCustomCurve(AudioSourceCurveType.CustomRolloff, template.GetCustomCurve(AudioSourceCurveType.CustomRolloff));

            binding.gameObject.SetActive(true);
            audio.Play();
            float duration = clip.length / Mathf.Max(0.01f, Mathf.Abs(audio.pitch)) + 0.25f;
            binding.returnRoutine = binding.StartCoroutine(binding.ReturnToPoolAfter(duration));
        }

        private IEnumerator ReturnToPoolAfter(float delay)
        {
            yield return new WaitForSeconds(delay);
            returnRoutine = null;
            if (audioSource != null)
            {
                audioSource.Stop();
                audioSource.clip = null;
            }
            gameObject.SetActive(false);
            if (!isInPool)
            {
                isInPool = true;
                oneShotPool.Push(this);
            }
        }
    }
}
