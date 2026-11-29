using UnityEngine;

namespace Enemy.Casino
{
    [DisallowMultipleComponent]
    public sealed class CasinoSpinPresentation : MonoBehaviour
    {
        private const float FastClickInterval = 0.075f;
        private const float SlowClickInterval = 0.28f;
        private const float SlowdownStartProgress = 0.35f;
        private const float DefaultHandleDuration = 1.4583334f;

        private static readonly AnimationCurve HandleAngleYCurve = CreateLinearCurve(
            (0f, 0f), (0.33333334f, -74.291f), (0.5416667f, -70.291f), (1.4583334f, 0f));
        private static readonly AnimationCurve HandleOffsetXCurve = CreateLinearCurve(
            (0f, 0f), (0.33333334f, 0.000522526f), (0.5416667f, 0.000522526f), (1.4583334f, 0f));
        private static readonly AnimationCurve HandleOffsetYCurve = CreateLinearCurve(
            (0f, 0f), (0.33333334f, -0.000349f), (0.5416667f, -0.000349f), (1.4583334f, 0f));
        private static readonly AnimationCurve HandleOffsetZCurve = CreateLinearCurve(
            (0f, 0f), (0.33333334f, 0.0144385f), (0.5416667f, 0.0144385f), (1.4583334f, 0f));

        [SerializeField] private Transform handle;
        [SerializeField] private AnimationClip handleClip;
        [SerializeField] private AudioSource effectsAudio;
        [SerializeField] private AudioSource drumAudio;
        [SerializeField] private AudioClip handleSound;
        [SerializeField] private AudioClip drumClick;
        [SerializeField] private AudioClip stopSound;

        private Vector3 handleRestPosition;
        private Quaternion handleRestRotation;
        private float handleTime;
        private float handleDuration = DefaultHandleDuration;
        private float nextDrumClickTime = float.PositiveInfinity;
        private bool animatingHandle;

        private static AnimationCurve CreateLinearCurve(params (float time, float value)[] keys)
        {
            var keyframes = new Keyframe[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                float inTangent = 0f;
                if (i > 0)
                {
                    float dt = keys[i].time - keys[i - 1].time;
                    if (dt > 0f) inTangent = (keys[i].value - keys[i - 1].value) / dt;
                }

                float outTangent = 0f;
                if (i < keys.Length - 1)
                {
                    float dt = keys[i + 1].time - keys[i].time;
                    if (dt > 0f) outTangent = (keys[i + 1].value - keys[i].value) / dt;
                }

                keyframes[i] = new Keyframe(keys[i].time, keys[i].value, inTangent, outTangent);
            }
            return new AnimationCurve(keyframes);
        }

        private void Awake()
        {
            if (handle != null)
            {
                handleRestPosition = handle.localPosition;
                handleRestRotation = handle.localRotation;
            }
        }

        public void BeginSpin()
        {
            StopSpin();
            handleTime = 0f;
            handleDuration = handleClip != null && handleClip.length > 0.01f ? handleClip.length : DefaultHandleDuration;
            nextDrumClickTime = FastClickInterval;
            animatingHandle = handle != null;
            if (effectsAudio != null && handleSound != null) effectsAudio.PlayOneShot(handleSound);
        }

        public void UpdateDrumClicks(float elapsedTime, float progress)
        {
            if (elapsedTime < nextDrumClickTime || progress >= 1f || drumAudio == null || drumClick == null) return;

            drumAudio.PlayOneShot(drumClick);
            float slowdown = Mathf.InverseLerp(SlowdownStartProgress, 1f, progress);
            nextDrumClickTime = elapsedTime + Mathf.SmoothStep(FastClickInterval, SlowClickInterval, slowdown);
        }

        public void CompleteSpin()
        {
            StopSpin();
            if (effectsAudio != null && stopSound != null) effectsAudio.PlayOneShot(stopSound);
        }

        public void StopSpin()
        {
            animatingHandle = false;
            nextDrumClickTime = float.PositiveInfinity;
            if (handle != null)
            {
                handle.localPosition = handleRestPosition;
                handle.localRotation = handleRestRotation;
            }
            if (effectsAudio != null) effectsAudio.Stop();
            if (drumAudio != null) drumAudio.Stop();
        }

        private void LateUpdate()
        {
            if (!animatingHandle || handle == null) return;
            handleTime = Mathf.Min(handleTime + Time.deltaTime, handleDuration);
            if (handleTime >= handleDuration)
            {
                handle.localPosition = handleRestPosition;
                handle.localRotation = handleRestRotation;
                animatingHandle = false;
                return;
            }

            float sampleTime = handleDuration > 0f ? (handleTime / handleDuration) * DefaultHandleDuration : DefaultHandleDuration;
            Vector3 offset = new(
                HandleOffsetXCurve.Evaluate(sampleTime),
                HandleOffsetYCurve.Evaluate(sampleTime),
                HandleOffsetZCurve.Evaluate(sampleTime));
            handle.localPosition = handleRestPosition + offset;
            handle.localRotation = handleRestRotation * Quaternion.Euler(0f, HandleAngleYCurve.Evaluate(sampleTime), 0f);
        }

        private void OnDisable()
        {
            StopSpin();
        }
    }
}
