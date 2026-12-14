using Player.Movement;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Portals
{
    [DefaultExecutionOrder(100)]
    public class PortalCamera : MonoBehaviour {

        public Transform playerCamera;
        public Transform portal;
        public Transform otherPortal;
        public MeshRenderer portalRenderer;

        [Header("Optimization Settings")]
        [Tooltip("Maximum distance from player to portal before the portal camera stops rendering.")]
        public float maxRenderDistance = 60f;

        [Tooltip("Throttles rendering to every 2nd frame when far away (Performant quality).")]
        public bool throttleFarDistance = false;

        [Tooltip("Structural physics layers that block line-of-sight to the portal.")]
        [SerializeField] private LayerMask visibilityOccluders = 1 << 0;

        private Camera portalCam;
        private Camera mainCam;
        private Transform portalSystemRoot;
        private int originalCullingMask;
        private readonly Plane[] frustumPlanes = new Plane[6];
        private readonly RaycastHit[] occlusionHits = new RaycastHit[8];
        private readonly Vector3[] sightlineSamples = new Vector3[10];
        private readonly Vector3[] quadCamCorners = new Vector3[4];
        private readonly Vector3[] clippedCamCorners = new Vector3[5];
        private float lastVisibleTime;
        private double nextOcclusionCheckTime;
        private Vector3 lastOcclusionEyePos;
        private bool cachedPortalUnoccluded;
        private int lastClearSampleIndex;
        private bool customCullingMatrixActive;
        private const float SleepHysteresisTime = 0.35f;
        private const double OcclusionCheckInterval = 0.05;
        private const float OcclusionMoveThresholdSqr = 0.0225f;
        private const float ApertureNdcPadding = 0.06f;
        private const float MinApertureNdcSpan = 0.02f;
        private static readonly List<Terrain> ActiveTerrainsBuffer = new();
        private readonly List<Terrain> suppressedFoliageTerrains = new();

        private void Awake()
        {
            portalCam = GetComponent<Camera>();
            PortalManager manager = GetComponentInParent<PortalManager>();
            portalSystemRoot = manager != null ? manager.transform : transform.root;
            if (portalCam != null)
            {
                portalCam.cameraType = CameraType.Reflection;
                originalCullingMask = portalCam.cullingMask;
                SetCameraRendering(false);
            }
        }

        public void SetQualityConfig(float maxDist, bool throttle)
        {
            maxRenderDistance = maxDist;
            throttleFarDistance = throttle;
        }

        private void OnEnable()
        {
            if (PlayerMovement.Instance != null && PlayerMovement.Instance.playerCamera != null)
            {
                playerCamera = PlayerMovement.Instance.playerCamera.transform;
                mainCam = PlayerMovement.Instance.playerCamera;
            }
            lastVisibleTime = float.NegativeInfinity;
            ResetOcclusionCache();
            ResetCustomCullingMatrix();
            SetCameraRendering(false);
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            RestoreTerrainFoliage();
            ResetCustomCullingMatrix();
            ResetOcclusionCache();
            SetCameraRendering(false);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam != portalCam) return;

            // Legacy non-instanced Terrain grass builds a ~140-220ms per-camera CPU detail
            // cache even for CameraB sitting underground in Lobby (~48m below Field's Terrain).
            // Only suppress foliage for terrains far above this portal camera so the Base-side
            // portal camera (CameraA, positioned in the mission) still renders grass normally.
            RestoreTerrainFoliage();
            ActiveTerrainsBuffer.Clear();
            Terrain.GetActiveTerrains(ActiveTerrainsBuffer);
            float camY = cam.transform.position.y;
            for (int i = 0; i < ActiveTerrainsBuffer.Count; i++)
            {
                Terrain terrain = ActiveTerrainsBuffer[i];
                if (terrain != null && terrain.drawTreesAndFoliage && camY < terrain.transform.position.y - 10f)
                {
                    terrain.drawTreesAndFoliage = false;
                    suppressedFoliageTerrains.Add(terrain);
                }
            }
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam != portalCam) return;
            RestoreTerrainFoliage();
            ResetCustomCullingMatrix();
        }

        private void RestoreTerrainFoliage()
        {
            for (int i = 0; i < suppressedFoliageTerrains.Count; i++)
            {
                Terrain terrain = suppressedFoliageTerrains[i];
                if (terrain != null) terrain.drawTreesAndFoliage = true;
            }
            suppressedFoliageTerrains.Clear();
        }

        private void LateUpdate()
        {
            if (!playerCamera || !mainCam)
            {
                if (PlayerMovement.Instance != null && PlayerMovement.Instance.playerCamera != null)
                {
                    playerCamera = PlayerMovement.Instance.playerCamera.transform;
                    mainCam = PlayerMovement.Instance.playerCamera;
                }
                else
                {
                    SetCameraRendering(false);
                    return;
                }
            }

            if (!portalCam || !portal || !otherPortal)
            {
                SetCameraRendering(false);
                return;
            }

            // Optimization: Only render when visible, facing the player, and within range
            if (!ShouldRender())
            {
                SetCameraRendering(false);
                return;
            }

            // Position and rotation logic (Mirror effect)
            Vector3 localPos = portal.InverseTransformPoint(playerCamera.position);
            Vector3 mirrorPos = new Vector3(-localPos.x, localPos.y, -localPos.z);
            transform.position = otherPortal.TransformPoint(mirrorPos);

            Quaternion relativeRot = Quaternion.Inverse(portal.rotation) * playerCamera.rotation;
            transform.rotation = otherPortal.rotation * Quaternion.Euler(0, 180, 0) * relativeRot;

            // Oblique Clipping Plane to fix clipping through walls/geometry
            UpdateNearClipPlane();
            UpdateApertureCullingMatrix();
            SetCameraRendering(true);
        }

        private bool ShouldRender()
        {
            if (!mainCam || !playerCamera || !portal) return false;
            if (portalRenderer != null &&
                (!portalRenderer.enabled || !portalRenderer.gameObject.activeInHierarchy)) return false;

            // 0. Vertical zone isolation: when the two portal ends sit in separate stacked zones
            // (Lobby base at Y ≈ -48.5 vs additive mission at Y >= 0), never wake the opposite
            // zone's portal camera through the ceiling or floor.
            if (otherPortal != null)
            {
                float verticalSeparation = otherPortal.position.y - portal.position.y;
                if (Mathf.Abs(verticalSeparation) > 20f)
                {
                    float midpointY = (portal.position.y + otherPortal.position.y) * 0.5f;
                    if ((verticalSeparation > 0f && playerCamera.position.y > midpointY) ||
                        (verticalSeparation < 0f && playerCamera.position.y < midpointY))
                    {
                        return false;
                    }
                }
            }

            // 1. Distance culling
            Vector3 toPlayer = playerCamera.position - portal.position;
            float distanceSquared = toPlayer.sqrMagnitude;
            if (maxRenderDistance <= 0f || distanceSquared > maxRenderDistance * maxRenderDistance)
            {
                return false;
            }

            // 2. Facing culling: portal visual front faces -Z, so root forward (+Z) points into portal
            float dot = Vector3.Dot(portal.forward, toPlayer);
            // If dot > 0.3f, player is behind the portal and cannot see the front face
            if (dot > 0.3f && distanceSquared > 2.25f)
            {
                return false;
            }

            // 3. Frustum visibility check with hysteresis buffer
            bool inFrustum = true;
            if (portalRenderer != null)
            {
                GeometryUtility.CalculateFrustumPlanes(mainCam, frustumPlanes);
                inFrustum = GeometryUtility.TestPlanesAABB(frustumPlanes, portalRenderer.bounds);
            }

            if (inFrustum)
            {
                // 4. Wall occlusion check: skip rendering completely when structural geometry
                // blocks all sightlines to the portal opening and render plane.
                if (!IsPortalUnoccluded(playerCamera.position, distanceSquared))
                {
                    return false;
                }

                lastVisibleTime = Time.time;

                // 5. Far distance frame throttling (Performant mode)
                if (throttleFarDistance && distanceSquared > 64f)
                {
                    if ((Time.frameCount % 2) != 0)
                    {
                        return false;
                    }
                }
                return true;
            }

            // Keep alive for a brief hysteresis period so rotating camera doesn't flap on/off,
            // unless structural walls now occlude the portal.
            return (Time.time - lastVisibleTime) < SleepHysteresisTime &&
                   IsPortalUnoccluded(playerCamera.position, distanceSquared);
        }

        private void ResetOcclusionCache()
        {
            nextOcclusionCheckTime = 0.0;
            lastOcclusionEyePos = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            cachedPortalUnoccluded = false;
            lastClearSampleIndex = 0;
        }

        private void ResetCustomCullingMatrix()
        {
            if (!customCullingMatrixActive) return;
            if (portalCam != null) portalCam.ResetCullingMatrix();
            customCullingMatrixActive = false;
        }

        private bool IsPortalUnoccluded(Vector3 eye, float distanceSquared)
        {
            if (visibilityOccluders.value == 0 || distanceSquared <= 4f) return true;

            double now = Time.unscaledTimeAsDouble;
            if (now < nextOcclusionCheckTime &&
                (eye - lastOcclusionEyePos).sqrMagnitude <= OcclusionMoveThresholdSqr)
            {
                return cachedPortalUnoccluded;
            }

            nextOcclusionCheckTime = now + OcclusionCheckInterval;
            lastOcclusionEyePos = eye;

            int sampleCount = BuildSightlineSamples();
            if (sampleCount == 0)
            {
                cachedPortalUnoccluded = true;
                return true;
            }

            int startIdx = Mathf.Clamp(lastClearSampleIndex, 0, sampleCount - 1);
            if (HasPortalSightline(eye, sightlineSamples[startIdx]))
            {
                cachedPortalUnoccluded = true;
                return true;
            }

            for (int i = 0; i < sampleCount; i++)
            {
                if (i == startIdx) continue;
                if (HasPortalSightline(eye, sightlineSamples[i]))
                {
                    lastClearSampleIndex = i;
                    cachedPortalUnoccluded = true;
                    return true;
                }
            }

            cachedPortalUnoccluded = false;
            return false;
        }

        private int BuildSightlineSamples()
        {
            int count = 0;
            if (portal != null)
            {
                // Sample the front opening of the portal archway so recessed render planes remain
                // visible at oblique angles without getting clipped by the doorway jambs.
                Vector3 mouthCenter = portal.position - portal.forward * 0.35f;
                Vector3 right = portal.right;
                Vector3 up = portal.up;
                sightlineSamples[count++] = mouthCenter;
                sightlineSamples[count++] = mouthCenter + right * 1.05f;
                sightlineSamples[count++] = mouthCenter - right * 1.05f;
                sightlineSamples[count++] = mouthCenter + up * 0.95f;
                sightlineSamples[count++] = mouthCenter - up * 1.05f;
            }

            if (portalRenderer != null)
            {
                Transform rt = portalRenderer.transform;
                Bounds lb = portalRenderer.localBounds;
                Vector3 c = lb.center;
                Vector3 e = lb.extents * 0.8f;
                sightlineSamples[count++] = rt.TransformPoint(c);
                sightlineSamples[count++] = rt.TransformPoint(c + new Vector3(-e.x, -e.y, -e.z));
                sightlineSamples[count++] = rt.TransformPoint(c + new Vector3( e.x, -e.y, -e.z));
                sightlineSamples[count++] = rt.TransformPoint(c + new Vector3(-e.x,  e.y,  e.z));
                sightlineSamples[count++] = rt.TransformPoint(c + new Vector3( e.x,  e.y,  e.z));
            }

            return count;
        }

        private bool HasPortalSightline(Vector3 eye, Vector3 target)
        {
            Vector3 delta = target - eye;
            float distance = delta.magnitude;
            if (distance <= 0.05f) return true;

            int hitCount = Physics.RaycastNonAlloc(
                eye,
                delta / distance,
                occlusionHits,
                distance,
                visibilityOccluders,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = occlusionHits[i].collider;
                if (col == null) continue;
                Transform hitTransform = col.transform;
                if (portalSystemRoot != null && hitTransform.IsChildOf(portalSystemRoot)) continue;
                if (portal != null && hitTransform.IsChildOf(portal)) continue;
                return false;
            }

            return true;
        }

        private void UpdateApertureCullingMatrix()
        {
            ResetCustomCullingMatrix();
            if (portalRenderer == null || portalCam == null || mainCam == null) return;

            Bounds lb = portalRenderer.localBounds;
            Transform rt = portalRenderer.transform;
            Matrix4x4 mainWorldToCam = mainCam.worldToCameraMatrix;
            Matrix4x4 mainProj = mainCam.projectionMatrix;
            float minDepth = Mathf.Max(mainCam.nearClipPlane + 0.02f, 0.05f);

            float minX = 1f, maxX = -1f, minY = 1f, maxY = -1f;

            if (lb.extents.y < 0.01f)
            {
                Vector3 c = lb.center;
                Vector3 e = lb.extents;
                quadCamCorners[0] = mainWorldToCam.MultiplyPoint3x4(rt.TransformPoint(new Vector3(c.x - e.x, c.y, c.z - e.z)));
                quadCamCorners[1] = mainWorldToCam.MultiplyPoint3x4(rt.TransformPoint(new Vector3(c.x + e.x, c.y, c.z - e.z)));
                quadCamCorners[2] = mainWorldToCam.MultiplyPoint3x4(rt.TransformPoint(new Vector3(c.x + e.x, c.y, c.z + e.z)));
                quadCamCorners[3] = mainWorldToCam.MultiplyPoint3x4(rt.TransformPoint(new Vector3(c.x - e.x, c.y, c.z + e.z)));

                int clippedCount = 0;
                Vector3 prev = quadCamCorners[3];
                bool prevInside = prev.z <= -minDepth;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 curr = quadCamCorners[i];
                    bool currInside = curr.z <= -minDepth;
                    if (prevInside != currInside)
                    {
                        float t = (-minDepth - prev.z) / (curr.z - prev.z);
                        clippedCamCorners[clippedCount++] = Vector3.LerpUnclamped(prev, curr, t);
                    }
                    if (currInside)
                    {
                        clippedCamCorners[clippedCount++] = curr;
                    }
                    prev = curr;
                    prevInside = currInside;
                }

                if (clippedCount == 0) return;

                for (int i = 0; i < clippedCount; i++)
                {
                    Vector3 v = clippedCamCorners[i];
                    Vector4 clip = mainProj * new Vector4(v.x, v.y, v.z, 1f);
                    if (clip.w <= 0.0001f) continue;
                    float invW = 1f / clip.w;
                    float nx = clip.x * invW;
                    float ny = clip.y * invW;
                    if (nx < minX) minX = nx;
                    if (nx > maxX) maxX = nx;
                    if (ny < minY) minY = ny;
                    if (ny > maxY) maxY = ny;
                }
            }
            else
            {
                for (int ix = -1; ix <= 1; ix += 2)
                for (int iy = -1; iy <= 1; iy += 2)
                for (int iz = -1; iz <= 1; iz += 2)
                {
                    Vector3 localCorner = lb.center + Vector3.Scale(lb.extents, new Vector3(ix, iy, iz));
                    Vector3 camCorner = mainWorldToCam.MultiplyPoint3x4(rt.TransformPoint(localCorner));
                    if (-camCorner.z < minDepth) return;

                    Vector4 clip = mainProj * new Vector4(camCorner.x, camCorner.y, camCorner.z, 1f);
                    float invW = 1f / clip.w;
                    float nx = clip.x * invW;
                    float ny = clip.y * invW;
                    if (nx < minX) minX = nx;
                    if (nx > maxX) maxX = nx;
                    if (ny < minY) minY = ny;
                    if (ny > maxY) maxY = ny;
                }
            }

            if (minX > maxX || minY > maxY) return;

            minX = Mathf.Clamp(minX - ApertureNdcPadding, -1f, 1f);
            maxX = Mathf.Clamp(maxX + ApertureNdcPadding, -1f, 1f);
            minY = Mathf.Clamp(minY - ApertureNdcPadding, -1f, 1f);
            maxY = Mathf.Clamp(maxY + ApertureNdcPadding, -1f, 1f);

            if (maxX - minX < MinApertureNdcSpan)
            {
                if (minX <= -1f + MinApertureNdcSpan) { minX = -1f; maxX = -1f + MinApertureNdcSpan; }
                else { maxX = 1f; minX = 1f - MinApertureNdcSpan; }
            }
            if (maxY - minY < MinApertureNdcSpan)
            {
                if (minY <= -1f + MinApertureNdcSpan) { minY = -1f; maxY = -1f + MinApertureNdcSpan; }
                else { maxY = 1f; minY = 1f - MinApertureNdcSpan; }
            }

            if (minX <= -0.99f && maxX >= 0.99f && minY <= -0.99f && maxY >= 0.99f) return;

            // Narrow only the horizontal/vertical culling planes (rows 0 and 1) to the on-screen
            // portal aperture while preserving the oblique near plane (row 2) and perspective W (row 3).
            Matrix4x4 cullingMatrix = portalCam.projectionMatrix * portalCam.worldToCameraMatrix;
            Vector4 row3 = cullingMatrix.GetRow(3);
            float centerX = 0.5f * (minX + maxX);
            float halfSpanX = 0.5f * (maxX - minX);
            float centerY = 0.5f * (minY + maxY);
            float halfSpanY = 0.5f * (maxY - minY);

            cullingMatrix.SetRow(0, (cullingMatrix.GetRow(0) - centerX * row3) / halfSpanX);
            cullingMatrix.SetRow(1, (cullingMatrix.GetRow(1) - centerY * row3) / halfSpanY);
            portalCam.cullingMatrix = cullingMatrix;
            customCullingMatrixActive = true;
        }

        private void SetCameraRendering(bool render)
        {
            if (portalCam == null) return;
            if (!render) ResetCustomCullingMatrix();
            if (portalCam.enabled == render) return;

            // Skip the entire URP camera and keep its last image on throttled frames.
            if (render) portalCam.cullingMask = originalCullingMask;
            portalCam.enabled = render;
        }

        private void UpdateNearClipPlane()
        {
            // Match the viewer camera's FOV, aspect and near plane while preserving this portal
            // camera's own farClipPlane (so clamping mainCam's far plane in Base does not clip
            // the mission view rendered into the Base portal).
            portalCam.projectionMatrix = Matrix4x4.Perspective(
                mainCam.fieldOfView,
                mainCam.aspect,
                mainCam.nearClipPlane,
                portalCam.farClipPlane);

            Vector3 normal = otherPortal.forward;
            float dot = Vector3.Dot(normal, transform.position - otherPortal.position);
            
            // Stability check: If the camera is extremely close to the portal surface,
            // applying an oblique matrix can cause the projection to become degenerate.
            if (Mathf.Abs(dot) < 0.1f) return;

            if (dot > 0) normal = -normal;

            Vector3 camSpacePos = portalCam.worldToCameraMatrix.MultiplyPoint(otherPortal.position);
            Vector3 camSpaceNormal = portalCam.worldToCameraMatrix.MultiplyVector(normal).normalized;
            float camSpaceDist = -Vector3.Dot(camSpacePos, camSpaceNormal);
            
            Vector4 clipPlaneCameraSpace = new Vector4(camSpaceNormal.x, camSpaceNormal.y, camSpaceNormal.z, camSpaceDist);
            portalCam.projectionMatrix = portalCam.CalculateObliqueMatrix(clipPlaneCameraSpace);
        }
    }
}
