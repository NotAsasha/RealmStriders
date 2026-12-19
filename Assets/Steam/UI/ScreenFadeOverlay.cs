using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;

namespace Steam
{
    public sealed class ScreenFadeOverlay : MonoBehaviour
    {
        [SerializeField] private CanvasGroup fadeGroup;
        [SerializeField] private AudioSource[] managedAudioSources = Array.Empty<AudioSource>();
        [SerializeField] private bool startOpaque = true;
        [SerializeField, Min(0.05f)] private float defaultFadeInDuration = 1.1f;
        [SerializeField, Min(0.05f)] private float defaultFadeOutDuration = 0.75f;

        private float[] authoredVolumes = Array.Empty<float>();
        private Coroutine activeFade;

        public float CurrentAlpha => fadeGroup != null ? fadeGroup.alpha : 0f;
        public bool IsFading => activeFade != null;

        private void Awake()
        {
            CacheAudioVolumes();
            if (startOpaque)
                SetImmediate(1f, blockInput: true);
            else
                SetImmediate(0f, blockInput: false);
        }

        private void CacheAudioVolumes()
        {
            if (managedAudioSources == null || managedAudioSources.Length == 0)
            {
                authoredVolumes = Array.Empty<float>();
                return;
            }

            authoredVolumes = new float[managedAudioSources.Length];
            for (int i = 0; i < managedAudioSources.Length; i++)
                authoredVolumes[i] = managedAudioSources[i] != null ? managedAudioSources[i].volume : 0f;
        }

        public void SetImmediate(float alpha, bool blockInput)
        {
            StopActiveFade();
            ApplyVisuals(Mathf.Clamp01(alpha), blockInput);
        }

        public Coroutine FadeFromBlack(float duration = -1f, Action onComplete = null)
        {
            StopActiveFade();
            float effectiveDuration = duration > 0f ? duration : defaultFadeInDuration;
            activeFade = StartCoroutine(FadeRoutine(
                fromAlpha: CurrentAlpha > 0.01f ? CurrentAlpha : 1f,
                toAlpha: 0f,
                duration: effectiveDuration,
                skipFirstFrameDelta: true,
                blockWhileFading: false,
                blockAfterFade: false,
                onComplete: onComplete));
            return activeFade;
        }

        public Coroutine FadeToBlack(float duration = -1f, Action onComplete = null)
        {
            StopActiveFade();
            float effectiveDuration = duration > 0f ? duration : defaultFadeOutDuration;
            activeFade = StartCoroutine(FadeRoutine(
                fromAlpha: CurrentAlpha,
                toAlpha: 1f,
                duration: effectiveDuration,
                skipFirstFrameDelta: false,
                blockWhileFading: true,
                blockAfterFade: true,
                onComplete: onComplete));
            return activeFade;
        }

        public Task FadeToBlackAsync(float duration = -1f)
        {
            var completion = new TaskCompletionSource<bool>();
            if (!isActiveAndEnabled)
            {
                SetImmediate(1f, blockInput: true);
                completion.TrySetResult(true);
                return completion.Task;
            }

            FadeToBlack(duration, () => completion.TrySetResult(true));
            return completion.Task;
        }

        public IEnumerator FadeToBlackRoutine(float duration = -1f)
        {
            StopActiveFade();
            float effectiveDuration = duration > 0f ? duration : defaultFadeOutDuration;
            yield return FadeRoutine(
                fromAlpha: CurrentAlpha,
                toAlpha: 1f,
                duration: effectiveDuration,
                skipFirstFrameDelta: false,
                blockWhileFading: true,
                blockAfterFade: true,
                onComplete: null);
        }

        private void StopActiveFade()
        {
            if (activeFade == null) return;
            StopCoroutine(activeFade);
            activeFade = null;
        }

        private IEnumerator FadeRoutine(
            float fromAlpha,
            float toAlpha,
            float duration,
            bool skipFirstFrameDelta,
            bool blockWhileFading,
            bool blockAfterFade,
            Action onComplete)
        {
            ApplyVisuals(fromAlpha, blockWhileFading || fromAlpha > 0.5f);

            // Scene loads can inflate the first frame's deltaTime; wait one clean frame before revealing.
            if (skipFirstFrameDelta)
                yield return null;

            float elapsed = 0f;
            float safeDuration = Mathf.Max(0.01f, duration);
            while (elapsed < safeDuration)
            {
                float progress = Mathf.Clamp01(elapsed / safeDuration);
                float eased = Mathf.SmoothStep(0f, 1f, progress);
                float alpha = Mathf.Lerp(fromAlpha, toAlpha, eased);
                ApplyVisuals(alpha, blockWhileFading || alpha > 0.45f);
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                yield return null;
            }

            ApplyVisuals(toAlpha, blockAfterFade);
            activeFade = null;
            onComplete?.Invoke();
        }

        private void ApplyVisuals(float alpha, bool blockInput)
        {
            if (fadeGroup != null)
            {
                fadeGroup.alpha = alpha;
                fadeGroup.blocksRaycasts = blockInput;
                fadeGroup.interactable = blockInput;
            }

            if (managedAudioSources == null || authoredVolumes.Length != managedAudioSources.Length)
                return;

            float audioGain = 1f - alpha;
            for (int i = 0; i < managedAudioSources.Length; i++)
            {
                if (managedAudioSources[i] != null)
                    managedAudioSources[i].volume = authoredVolumes[i] * audioGain;
            }
        }
    }
}
