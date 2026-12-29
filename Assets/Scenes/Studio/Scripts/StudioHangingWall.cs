using UnityEngine;
using UnityEngine.AI;

namespace Game.Studio
{
    /// <summary>
    /// Movable stage-winch plywood wall that lowers into a corridor during ON AIR phases
    /// and raises overhead near the ceiling trusses during commercial breaks.
    /// Dynamically toggles its <see cref="NavMeshObstacle"/> carving so enemies reroute around lowered walls.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioHangingWall : MonoBehaviour
    {
        [Header("Group & Positions")]
        [Tooltip("0 = Group A, 1 = Group B. StudioBroadcastController alternates which group drops during ON AIR.")]
        [SerializeField, Range(0, 1)] private int wallGroup;
        [SerializeField] private Transform movingRoot;
        [SerializeField] private float loweredLocalY = 0f;
        [SerializeField] private float raisedLocalY = 6.25f;
        [SerializeField, Min(0.2f)] private float moveDuration = 1.65f;

        [Header("Navigation & Collision")]
        [SerializeField] private NavMeshObstacle navObstacle;
        [SerializeField] private Collider[] blockingColliders;

        [Header("Optional Audio (leave clip empty until authored)")]
        [SerializeField] private AudioSource winchAudioSource;
        [SerializeField] private AudioClip winchMoveClip;
        [SerializeField, Range(0f, 0.25f)] private float winchPitchVariance = 0.08f;
        [SerializeField, Range(0f, 0.25f)] private float winchMaxStaggerDelay = 0.14f;

        public int WallGroup => wallGroup;

        private bool isLowered;
        private float baseWinchPitch = 1f;
        private float currentNormalized = 1f; // 0 = lowered, 1 = raised
        private float targetNormalized = 1f;
        private bool hasInitialized;

        private void Awake()
        {
            if (movingRoot == null) movingRoot = transform;
            if (winchAudioSource != null) baseWinchPitch = winchAudioSource.pitch;
            if (!hasInitialized)
            {
                SetLowered(false, instant: true);
            }
        }

        public void SetLowered(bool lowered, bool instant)
        {
            if (movingRoot == null) movingRoot = transform;

            bool stateChanged = !hasInitialized || isLowered != lowered;
            hasInitialized = true;
            isLowered = lowered;
            targetNormalized = lowered ? 0f : 1f;

            if (instant)
            {
                currentNormalized = targetNormalized;
                ApplyHeight(currentNormalized);
                UpdateNavigationState();
                return;
            }

            if (stateChanged)
            {
                PlayWinchSound();
                UpdateNavigationState();
            }
        }

        private void Update()
        {
            if (Mathf.Approximately(currentNormalized, targetNormalized)) return;

            float step = Time.deltaTime / Mathf.Max(0.1f, moveDuration);
            currentNormalized = Mathf.MoveTowards(currentNormalized, targetNormalized, step);

            // Smooth mechanical winch ease-in/out
            float eased = Mathf.SmoothStep(0f, 1f, currentNormalized);
            ApplyHeight(eased);

            if (Mathf.Approximately(currentNormalized, targetNormalized))
            {
                UpdateNavigationState();
            }
        }

        private void ApplyHeight(float normalizedRaised)
        {
            Vector3 pos = movingRoot.localPosition;
            pos.y = Mathf.Lerp(loweredLocalY, raisedLocalY, normalizedRaised);
            movingRoot.localPosition = pos;
        }

        private void UpdateNavigationState()
        {
            // Carve NavMesh & enable corridor colliders whenever the wall is lowered (or mostly lowered).
            bool blocking = isLowered || currentNormalized < 0.65f;

            if (navObstacle != null)
            {
                navObstacle.enabled = blocking;
            }

            if (blockingColliders != null)
            {
                for (int i = 0; i < blockingColliders.Length; i++)
                {
                    if (blockingColliders[i] != null)
                    {
                        blockingColliders[i].enabled = blocking;
                    }
                }
            }
        }

        private void PlayWinchSound()
        {
            if (winchAudioSource == null || winchMoveClip == null) return;

            float pitchOffset = Random.Range(-winchPitchVariance, winchPitchVariance);
            winchAudioSource.pitch = Mathf.Clamp(baseWinchPitch + pitchOffset, 0.35f, 1.8f);

            float delay = winchMaxStaggerDelay > 0.001f ? Random.Range(0f, winchMaxStaggerDelay) : 0f;
            if (delay > 0.005f)
            {
                winchAudioSource.clip = winchMoveClip;
                winchAudioSource.PlayDelayed(delay);
            }
            else
            {
                winchAudioSource.PlayOneShot(winchMoveClip);
            }
        }
    }
}
