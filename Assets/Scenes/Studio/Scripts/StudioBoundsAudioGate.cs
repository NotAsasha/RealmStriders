using Player.Movement;
using UnityEngine;

namespace Game.Studio
{
    /// <summary>
    /// Keeps Studio-specific AudioReverbZones and overhead 3D PA AudioSources strictly confined
    /// to listeners physically inside the Studio hangar bounds, preventing any bleed into
    /// additively loaded Lobby below (y = -47).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StudioBoundsAudioGate : MonoBehaviour
    {
        [Header("Studio World Bounds")]
        [SerializeField] private Vector3 boundsCenter = new(0f, 5f, 0f);
        [SerializeField] private Vector3 boundsSize = new(204f, 32f, 204f);
        [SerializeField, Min(0.05f)] private float checkInterval = 0.15f;

        [Header("Gated Studio Audio")]
        [SerializeField] private AudioReverbZone[] gatedReverbZones;
        [SerializeField] private AudioSource[] gatedAudioSources;

        private float nextCheckTime;
        private bool hasApplied;
        private bool lastInside;
        private Transform cachedFallbackListener;

        private void OnEnable()
        {
            hasApplied = false;
            nextCheckTime = 0f;
            EvaluateGate();
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheckTime) return;
            nextCheckTime = Time.unscaledTime + checkInterval;
            EvaluateGate();
        }

        private void EvaluateGate()
        {
            Transform listener = ResolveListenerTransform();
            bool inside = listener != null && IsInsideStudio(listener.position);

            if (hasApplied && inside == lastInside) return;
            hasApplied = true;
            lastInside = inside;

            if (gatedReverbZones != null)
            {
                for (int i = 0; i < gatedReverbZones.Length; i++)
                {
                    if (gatedReverbZones[i] != null)
                    {
                        gatedReverbZones[i].enabled = inside;
                    }
                }
            }

            if (gatedAudioSources != null)
            {
                for (int i = 0; i < gatedAudioSources.Length; i++)
                {
                    if (gatedAudioSources[i] != null)
                    {
                        gatedAudioSources[i].mute = !inside;
                    }
                }
            }
        }

        private Transform ResolveListenerTransform()
        {
            CameraMovement cam = CameraMovement.Instance;
            if (cam != null)
            {
                return cam.AudioListenerTransform != null ? cam.AudioListenerTransform : cam.transform;
            }

            if (cachedFallbackListener == null)
            {
                AudioListener al = FindAnyObjectByType<AudioListener>();
                if (al != null) cachedFallbackListener = al.transform;
            }

            return cachedFallbackListener;
        }

        private bool IsInsideStudio(Vector3 worldPos)
        {
            Vector3 half = boundsSize * 0.5f;
            Vector3 delta = worldPos - boundsCenter;
            return Mathf.Abs(delta.x) <= half.x
                && Mathf.Abs(delta.y) <= half.y
                && Mathf.Abs(delta.z) <= half.z;
        }
    }
}
