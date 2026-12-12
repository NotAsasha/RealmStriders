using System.Collections.Generic;
using UnityEngine;

namespace Player
{
    /// <summary>
    /// Manages world-space visual representations for status effects (Water, Freeze, Weak)
    /// and active-phase capture feedback on entities:
    /// - Capture effect: renders a glowing hexagonal containment energy shader directly over the
    ///   monster's animated MeshRenderers and SkinnedMeshRenderers ONLY while actively tethered,
    ///   fading out smoothly the moment capture stops.
    /// - Weak destabilization (zero UI, preserves Scanner's exclusive danger-star role): renders
    ///   organic glowing fracture cracks directly on the monster's animated model, progressive
    ///   horizontal phase-desync glitches across 1 / 2 / 3+ stacks, rising spectral anomaly vapor
    ///   and fracture flecks, plus flickering/narrowing cracks when weakness is about to expire.
    /// - Freeze: cold blue-white jagged surface lightning arcs + flickering point light.
    /// - Water: glossy wet surface sheen, falling droplets, and wet foot ripples.
    /// </summary>
    [DisallowMultipleComponent]
    public class EntityStatusVisuals : MonoBehaviour
    {
        private const string DefaultResourcePath = "Effects/EntityStatusVFX";
        private const string FallbackResourcePath = "EntityStatusVFX";
        private const string CaptureOverlayShaderResource = "EntityCaptureOverlay";
        private const string BeamShaderResource = "BeamEffect";
        private const string ParticleShaderResource = "CaptureParticles";

        private const int ElectricArcCount = 3;
        private const int ElectricArcSegments = 9;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int MainColorId = Shader.PropertyToID("_MainColor");
        private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        private static readonly int ElectricModeId = Shader.PropertyToID("_ElectricMode");
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int ScrollSpeedId = Shader.PropertyToID("_ScrollSpeed");
        private static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
        private static readonly int CoreWidthId = Shader.PropertyToID("_CoreWidth");
        private static readonly int PulseIntensityId = Shader.PropertyToID("_PulseIntensity");
        private static readonly int StabilityId = Shader.PropertyToID("_Stability");
        private static readonly int SurgeFlashId = Shader.PropertyToID("_SurgeFlash");
        private static readonly int StruggleFlashId = Shader.PropertyToID("_StruggleFlash");

        // EntityCaptureOverlay shader property IDs (shared by active capture shield & weak destabilization).
        private static readonly int WarmColorId = Shader.PropertyToID("_WarmColor");
        private static readonly int ReadyColorId = Shader.PropertyToID("_ReadyColor");
        private static readonly int CaptureProgressId = Shader.PropertyToID("_CaptureProgress");
        private static readonly int ActiveWeightId = Shader.PropertyToID("_ActiveWeight");
        private static readonly int BoundsMinYId = Shader.PropertyToID("_BoundsMinY");
        private static readonly int BoundsMaxYId = Shader.PropertyToID("_BoundsMaxY");
        private static readonly int WeakColorId = Shader.PropertyToID("_WeakColor");
        private static readonly int WeakCoreColorId = Shader.PropertyToID("_WeakCoreColor");
        private static readonly int WeakWeightId = Shader.PropertyToID("_WeakWeight");
        private static readonly int WeakLevelId = Shader.PropertyToID("_WeakLevel");
        private static readonly int WeakExpiringId = Shader.PropertyToID("_WeakExpiring");
        private static readonly int WeakHitFlashId = Shader.PropertyToID("_WeakHitFlash");
        private static readonly int CrackScaleId = Shader.PropertyToID("_CrackScale");
        private static readonly int EntityInvPoseId = Shader.PropertyToID("_EntityInvPose");

        private static Mesh sharedQuadMesh;

        [Header("Particle Systems (Optional Direct Assignment)")]
        [SerializeField] private ParticleSystem waterParticles;
        [SerializeField] private ParticleSystem freezeParticles;
        [SerializeField] private ParticleSystem weakParticles;

        [Header("Shared Prefab Fallback")]
        [SerializeField] private GameObject vfxPrefab;
        [SerializeField] private bool autoInstantiatePrefab = false;

        [Header("Attachment & Placement")]
        [SerializeField] private Transform attachPoint;

        [Header("Weakness Settings")]
        [SerializeField, Min(1f)] private float weakEmissionPerStack = 10f;

        [Header("Freeze Material Tint (Optional)")]
        [SerializeField] private bool applyFreezeTint = false;
        [SerializeField] private Color freezeColor = new(0.4f, 0.75f, 1f, 1f);

        private bool isInitialized;
        private bool isDead;
        private bool isWaterActive;
        private bool isFreezeActive;
        private int currentWeakStacks;
        private int totalDangerStars = 1;
        private int effectiveDangerStars = 1;
        private float captureProgress;
        private bool isTethered;
        private float activeCaptureWeight;
        private float activeWeakWeight;
        private float smoothedWeakLevel;
        private bool weaknessExpiringSoon;
        private float weakHitFlash;
        private float surgeFlash;
        private float struggleFlash;

        private Vector3 localCenterOffset = Vector3.up;
        private float localBottomOffsetY;
        private float localTopOffsetY = 2.0f;
        private float visualRadius = 0.85f;
        private float visualHeight = 1.6f;
        private GameObject spawnedVfxInstance;
        private Renderer[] entityRenderers;
        private bool[] rendererHasSmoothness;
        private float[] originalSmoothness;
        private MaterialPropertyBlock entityPropertyBlock;

        private Transform proceduralRoot;

        // Diegetic Weak anomaly particles (rising vapor wisps, fracture flecks, body shatter burst).
        private ParticleSystem weakMistParticles;
        private Material weakMistMaterial;
        private ParticleSystem weakShatterParticles;
        private ParticleSystem weakEmberParticles;

        // Direct-on-model Overlay shader clones (active capture hex shield + weak destabilization cracks).
        private Renderer[] captureOverlayClones;
        private Material captureOverlayMaterial;
        private Light captureGlowLight;
        private ParticleSystem captureEnergyParticles;
        private Material energyParticleMaterial;

        // Cold Freeze electric arcs + flickering blue point light.
        private LineRenderer[] electricArcs;
        private Vector3[][] electricArcPoints;
        private Material electricArcMaterial;
        private Light freezeLight;
        private float nextArcRefreshTime;

        // Water drips + foot ripples.
        private ParticleSystem proceduralWaterDrips;
        private ParticleSystem wetFootRipples;
        private Material waterParticleMaterial;
        private Material waterRippleMaterial;

        private Human cachedHuman;
        private bool hasCheckedHuman;

        public bool IsDead => isDead;
        public ParticleSystem WaterParticles => waterParticles;
        public ParticleSystem FreezeParticles => freezeParticles;
        public ParticleSystem WeakParticles => weakParticles;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void Start()
        {
            UpdateWaterVisuals();
            UpdateFreezeVisuals();
            UpdateWeakVisuals();
            UpdateCaptureAndWeakVisuals(0f);
        }

        private void Update()
        {
            if (!isInitialized) return;

            float dt = Time.deltaTime;
            if (surgeFlash > 0f) surgeFlash = Mathf.Max(0f, surgeFlash - dt * 2.4f);
            if (struggleFlash > 0f) struggleFlash = Mathf.Max(0f, struggleFlash - dt * 2.1f);
            if (weakHitFlash > 0f) weakHitFlash = Mathf.Max(0f, weakHitFlash - dt * 2.6f);

            UpdateCaptureAndWeakVisuals(dt);
            UpdateElectricFreezeVisuals();
        }

        private void OnDestroy()
        {
            if (captureOverlayMaterial != null) Destroy(captureOverlayMaterial);
            if (weakMistMaterial != null) Destroy(weakMistMaterial);
            if (electricArcMaterial != null) Destroy(electricArcMaterial);
            if (energyParticleMaterial != null) Destroy(energyParticleMaterial);
            if (waterParticleMaterial != null) Destroy(waterParticleMaterial);
            if (waterRippleMaterial != null) Destroy(waterRippleMaterial);
        }

        public void EnsureInitialized()
        {
            if (isInitialized) return;
            isInitialized = true;

            ComputeVisualBounds();
            CacheEntityRenderers();

            FindParticlesInChildren();
            if ((waterParticles == null || freezeParticles == null || weakParticles == null) && autoInstantiatePrefab)
            {
                TryInstantiateSharedPrefab();
            }

            DisableLegacyStatusForceFields();
            BuildProceduralRig();
        }

        public Vector3 GetVisualCenterWorld()
        {
            EnsureInitialized();
            if (attachPoint != null) return attachPoint.position;
            return transform.TransformPoint(localCenterOffset);
        }

        public float GetVisualRadius()
        {
            EnsureInitialized();
            return visualRadius;
        }

        private bool ShouldSuppressFirstPersonOverlay()
        {
            if (!hasCheckedHuman)
            {
                hasCheckedHuman = true;
                cachedHuman = GetComponent<Human>();
            }
            return cachedHuman != null && cachedHuman.IsOwner;
        }

        private void ComputeVisualBounds()
        {
            int radarLayer = LayerMask.NameToLayer("RadarOnly");
            Bounds worldBounds = default;
            bool hasBounds = false;

            var renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (!IsValidSurfaceRenderer(r, radarLayer)) continue;

                if (!hasBounds)
                {
                    worldBounds = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    worldBounds.Encapsulate(r.bounds);
                }
            }

            if (!hasBounds && TryGetComponent<Collider>(out var col))
            {
                worldBounds = col.bounds;
                hasBounds = true;
            }

            if (hasBounds && worldBounds.size.sqrMagnitude > 0.001f)
            {
                localCenterOffset = transform.InverseTransformPoint(worldBounds.center);
                Vector3 localMin = transform.InverseTransformPoint(worldBounds.min);
                Vector3 localMax = transform.InverseTransformPoint(worldBounds.max);
                localBottomOffsetY = localMin.y;
                localTopOffsetY = Mathf.Max(localCenterOffset.y + 0.55f, localMax.y);
                float horizExtent = Mathf.Max(worldBounds.extents.x, worldBounds.extents.z);
                visualRadius = Mathf.Clamp(horizExtent * 1.0f, 0.55f, 2.0f);
                visualHeight = Mathf.Clamp(worldBounds.size.y, 0.9f, 3.6f);
            }
            else
            {
                localCenterOffset = Vector3.up * 1.0f;
                localBottomOffsetY = 0f;
                localTopOffsetY = 2.0f;
                visualRadius = 0.85f;
                visualHeight = 1.6f;
            }
        }

        private void CacheEntityRenderers()
        {
            int radarLayer = LayerMask.NameToLayer("RadarOnly");
            var all = GetComponentsInChildren<Renderer>(true);
            int count = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (IsValidSurfaceRenderer(all[i], radarLayer)) count++;
            }

            entityRenderers = new Renderer[count];
            rendererHasSmoothness = new bool[count];
            originalSmoothness = new float[count];
            int idx = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (!IsValidSurfaceRenderer(all[i], radarLayer)) continue;
                Renderer rend = all[i];
                entityRenderers[idx] = rend;
                Material mat = rend.sharedMaterial;
                if (mat != null && mat.HasProperty(SmoothnessId))
                {
                    rendererHasSmoothness[idx] = true;
                    originalSmoothness[idx] = mat.GetFloat(SmoothnessId);
                }
                idx++;
            }

            entityPropertyBlock = new MaterialPropertyBlock();
        }

        private static bool IsValidSurfaceRenderer(Renderer r, int radarLayer)
        {
            if (r == null) return false;
            if (r is not MeshRenderer && r is not SkinnedMeshRenderer) return false;
            if (radarLayer >= 0 && r.gameObject.layer == radarLayer) return false;
            string lower = r.gameObject.name.ToLowerInvariant();
            return !lower.Contains("radar")
                && !lower.Contains("effectarea")
                && !lower.Contains("electriceffect")
                && !lower.Contains("captureoverlayclone")
                && !lower.Contains("weakvulnerabilityshards");
        }

        private void DisableLegacyStatusForceFields()
        {
            if (spawnedVfxInstance == null) return;
            var forceFields = spawnedVfxInstance.GetComponentsInChildren<ParticleSystemForceField>(true);
            for (int i = 0; i < forceFields.Length; i++)
            {
                if (forceFields[i] != null) forceFields[i].enabled = false;
            }
        }

        private void BuildProceduralRig()
        {
            Transform parent = attachPoint != null ? attachPoint : transform;
            var rootObj = new GameObject("StatusVisualsRig");
            proceduralRoot = rootObj.transform;
            proceduralRoot.SetParent(parent, false);
            proceduralRoot.localPosition = attachPoint == null ? localCenterOffset : Vector3.zero;
            proceduralRoot.localRotation = Quaternion.identity;

            // 1. Direct-on-model Overlay shader clones (active capture hex shield + weak destabilization cracks).
            BuildCaptureOverlayClones();

            var capLightGo = new GameObject("CaptureGlowLight");
            capLightGo.transform.SetParent(proceduralRoot, false);
            captureGlowLight = capLightGo.AddComponent<Light>();
            captureGlowLight.type = LightType.Point;
            captureGlowLight.color = new Color(1.0f, 0.50f, 0.14f);
            captureGlowLight.range = Mathf.Max(3.5f, visualRadius * 4.0f);
            captureGlowLight.intensity = 0f;
            captureGlowLight.shadows = LightShadows.None;
            captureGlowLight.enabled = false;

            // 3. Cold blue-white electric Freeze arcs + flickering point light.
            Shader beamShader = Resources.Load<Shader>(BeamShaderResource)
                ?? Shader.Find("ProjectPortal/Beam Effect")
                ?? Shader.Find("Sprites/Default");
            if (beamShader != null)
            {
                electricArcMaterial = new Material(beamShader) { hideFlags = HideFlags.DontSave };
                if (electricArcMaterial.HasProperty(MainColorId)) electricArcMaterial.SetColor(MainColorId, new Color(0.28f, 0.86f, 1f, 1f) * 1.45f);
                if (electricArcMaterial.HasProperty(CoreColorId)) electricArcMaterial.SetColor(CoreColorId, new Color(0.92f, 0.99f, 1f, 1f) * 1.6f);
                if (electricArcMaterial.HasProperty(ElectricModeId)) electricArcMaterial.SetFloat(ElectricModeId, 1f);
                if (electricArcMaterial.HasProperty(CoreWidthId)) electricArcMaterial.SetFloat(CoreWidthId, 0.16f);
                if (electricArcMaterial.HasProperty(ScrollSpeedId)) electricArcMaterial.SetFloat(ScrollSpeedId, 14f);
                if (electricArcMaterial.HasProperty(NoiseScaleId)) electricArcMaterial.SetFloat(NoiseScaleId, 16f);
                if (electricArcMaterial.HasProperty(PulseIntensityId)) electricArcMaterial.SetFloat(PulseIntensityId, 0.9f);
                if (electricArcMaterial.HasProperty(StabilityId)) electricArcMaterial.SetFloat(StabilityId, 1f);
                if (electricArcMaterial.HasProperty(AlphaId)) electricArcMaterial.SetFloat(AlphaId, 1f);
            }

            electricArcs = new LineRenderer[ElectricArcCount];
            electricArcPoints = new Vector3[ElectricArcCount][];
            for (int i = 0; i < ElectricArcCount; i++)
            {
                var arcGo = new GameObject($"FreezeArc_{i}");
                arcGo.transform.SetParent(proceduralRoot, false);
                var lr = arcGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = ElectricArcSegments;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.numCapVertices = 2;
                lr.widthCurve = new AnimationCurve(
                    new Keyframe(0f, 0.014f),
                    new Keyframe(0.5f, 0.036f),
                    new Keyframe(1f, 0.014f));
                if (electricArcMaterial != null) lr.sharedMaterial = electricArcMaterial;
                lr.enabled = false;
                electricArcs[i] = lr;
                electricArcPoints[i] = new Vector3[ElectricArcSegments];
            }

            var lightGo = new GameObject("FreezeShockLight");
            lightGo.transform.SetParent(proceduralRoot, false);
            freezeLight = lightGo.AddComponent<Light>();
            freezeLight.type = LightType.Point;
            freezeLight.color = new Color(0.32f, 0.85f, 1f);
            freezeLight.range = Mathf.Max(2.8f, visualRadius * 3.4f);
            freezeLight.intensity = 0f;
            freezeLight.shadows = LightShadows.None;
            freezeLight.enabled = false;

            BuildEnergyParticleSystems();
            BuildProceduralWaterSystems();
        }

        private void BuildCaptureOverlayClones()
        {
            Shader overlayShader = Resources.Load<Shader>(CaptureOverlayShaderResource)
                ?? Shader.Find("ProjectPortal/Entity Capture Overlay");
            if (overlayShader == null || entityRenderers == null || entityRenderers.Length == 0)
            {
                captureOverlayClones = System.Array.Empty<Renderer>();
                return;
            }

            captureOverlayMaterial = new Material(overlayShader)
            {
                name = "EntityCaptureOverlayRuntimeMat",
                hideFlags = HideFlags.DontSave
            };
            captureOverlayMaterial.SetMatrix(EntityInvPoseId, Matrix4x4.identity);
            captureOverlayMaterial.SetFloat(ActiveWeightId, 0f);
            captureOverlayMaterial.SetFloat(WeakWeightId, 0f);

            var clones = new List<Renderer>(entityRenderers.Length);
            for (int i = 0; i < entityRenderers.Length; i++)
            {
                Renderer src = entityRenderers[i];
                if (src == null) continue;

                if (src is SkinnedMeshRenderer srcSmr && srcSmr.sharedMesh != null)
                {
                    var cloneGo = new GameObject("CaptureOverlayClone_SMR");
                    cloneGo.layer = src.gameObject.layer;
                    cloneGo.transform.SetParent(srcSmr.transform.parent, false);
                    cloneGo.transform.localPosition = srcSmr.transform.localPosition;
                    cloneGo.transform.localRotation = srcSmr.transform.localRotation;
                    cloneGo.transform.localScale = srcSmr.transform.localScale;

                    var smr = cloneGo.AddComponent<SkinnedMeshRenderer>();
                    smr.sharedMesh = srcSmr.sharedMesh;
                    smr.bones = srcSmr.bones;
                    smr.rootBone = srcSmr.rootBone;
                    smr.localBounds = srcSmr.localBounds;
                    smr.updateWhenOffscreen = srcSmr.updateWhenOffscreen;
                    smr.sharedMaterials = BuildMaterialArray(srcSmr.sharedMesh.subMeshCount, captureOverlayMaterial);
                    smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    smr.receiveShadows = false;
                    smr.enabled = false;
                    clones.Add(smr);
                }
                else if (src is MeshRenderer srcMr && srcMr.TryGetComponent<MeshFilter>(out var srcMf) && srcMf.sharedMesh != null)
                {
                    var cloneGo = new GameObject("CaptureOverlayClone_MR");
                    cloneGo.layer = src.gameObject.layer;
                    cloneGo.transform.SetParent(srcMr.transform, false);
                    cloneGo.transform.localPosition = Vector3.zero;
                    cloneGo.transform.localRotation = Quaternion.identity;
                    cloneGo.transform.localScale = Vector3.one;

                    var mf = cloneGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = srcMf.sharedMesh;
                    var mr = cloneGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = BuildMaterialArray(srcMf.sharedMesh.subMeshCount, captureOverlayMaterial);
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    clones.Add(mr);
                }
            }

            captureOverlayClones = clones.ToArray();
        }

        private static Material[] BuildMaterialArray(int subMeshCount, Material mat)
        {
            int len = Mathf.Max(1, subMeshCount);
            var arr = new Material[len];
            for (int i = 0; i < len; i++) arr[i] = mat;
            return arr;
        }

        private void BuildEnergyParticleSystems()
        {
            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource)
                ?? Shader.Find("Sprites/Default");
            if (particleShader != null)
            {
                energyParticleMaterial = new Material(particleShader) { hideFlags = HideFlags.DontSave };
                if (energyParticleMaterial.HasProperty(BaseColorId))
                {
                    energyParticleMaterial.SetColor(BaseColorId, new Color(1.0f, 0.88f, 0.72f, 0.95f));
                }
            }

            // 1a. Rising translucent spectral anomaly mist / vapor leaking from weakened body.
            if (particleShader != null)
            {
                weakMistMaterial = new Material(particleShader) { hideFlags = HideFlags.DontSave };
                if (weakMistMaterial.HasProperty(BaseColorId))
                {
                    weakMistMaterial.SetColor(BaseColorId, new Color(0.55f, 0.24f, 0.95f, 0.32f));
                }
            }

            var mistGo = new GameObject("WeakAnomalyMist");
            mistGo.transform.SetParent(proceduralRoot, false);
            weakMistParticles = mistGo.AddComponent<ParticleSystem>();
            weakMistParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var mMain = weakMistParticles.main;
            mMain.playOnAwake = false;
            mMain.loop = true;
            mMain.simulationSpace = ParticleSystemSimulationSpace.World;
            mMain.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.55f);
            mMain.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.48f);
            mMain.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.42f);
            mMain.gravityModifier = -0.18f;
            mMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.42f, 0.16f, 0.85f, 0.42f),
                new Color(0.76f, 0.54f, 1.0f, 0.28f));
            mMain.maxParticles = 36;
            var mEmit = weakMistParticles.emission;
            mEmit.rateOverTime = 0f;
            var mShape = weakMistParticles.shape;
            mShape.shapeType = ParticleSystemShapeType.Sphere;
            mShape.radius = visualRadius * 0.58f;
            var mSizeOverLife = weakMistParticles.sizeOverLifetime;
            mSizeOverLife.enabled = true;
            mSizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.35f, 1.0f),
                new Keyframe(1f, 1.45f)));
            var mColorOverLife = weakMistParticles.colorOverLifetime;
            mColorOverLife.enabled = true;
            var mistGrad = new Gradient();
            mistGrad.SetKeys(
                new[] { new GradientColorKey(new Color(0.58f, 0.28f, 1f), 0f), new GradientColorKey(new Color(0.30f, 0.12f, 0.62f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.22f), new GradientAlphaKey(0f, 1f) });
            mColorOverLife.color = mistGrad;
            var mNoise = weakMistParticles.noise;
            mNoise.enabled = true;
            mNoise.strength = 0.26f;
            mNoise.frequency = 0.85f;
            mNoise.scrollSpeed = 0.45f;
            var mForces = weakMistParticles.externalForces;
            mForces.enabled = false;
            var mRend = mistGo.GetComponent<ParticleSystemRenderer>();
            if (weakMistMaterial != null) mRend.sharedMaterial = weakMistMaterial;

            // 1b. Luminous violet-white reality flecks peeling upward off destabilization cracks.
            var weakGo = new GameObject("WeakFractureSparks");
            weakGo.transform.SetParent(proceduralRoot, false);
            weakEmberParticles = weakGo.AddComponent<ParticleSystem>();
            weakEmberParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var wMain = weakEmberParticles.main;
            wMain.playOnAwake = false;
            wMain.loop = true;
            wMain.simulationSpace = ParticleSystemSimulationSpace.World;
            wMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            wMain.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.95f);
            wMain.startSize = new ParticleSystem.MinMaxCurve(0.028f, 0.065f);
            wMain.gravityModifier = -0.42f;
            wMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.68f, 0.30f, 1.0f, 0.92f),
                new Color(0.95f, 0.88f, 1.0f, 0.95f));
            wMain.maxParticles = 44;
            var wEmit = weakEmberParticles.emission;
            wEmit.rateOverTime = 0f;
            var wShape = weakEmberParticles.shape;
            wShape.shapeType = ParticleSystemShapeType.Sphere;
            wShape.radius = visualRadius * 0.62f;
            var wColorOverLife = weakEmberParticles.colorOverLifetime;
            wColorOverLife.enabled = true;
            var emberGrad = new Gradient();
            emberGrad.SetKeys(
                new[] { new GradientColorKey(new Color(0.96f, 0.90f, 1f), 0f), new GradientColorKey(new Color(0.55f, 0.22f, 1f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.55f), new GradientAlphaKey(0f, 1f) });
            wColorOverLife.color = emberGrad;
            var wNoise = weakEmberParticles.noise;
            wNoise.enabled = true;
            wNoise.strength = 0.35f;
            wNoise.frequency = 1.6f;
            var wForces = weakEmberParticles.externalForces;
            wForces.enabled = false;
            var wRend = weakGo.GetComponent<ParticleSystemRenderer>();
            if (energyParticleMaterial != null) wRend.sharedMaterial = energyParticleMaterial;
            wRend.renderMode = ParticleSystemRenderMode.Stretch;
            wRend.lengthScale = 1.65f;
            wRend.velocityScale = 0.04f;

            // 2. Subtle energy motes peeling off the monster strictly during active capture.
            var capGo = new GameObject("CaptureEnergyMotes");
            capGo.transform.SetParent(proceduralRoot, false);
            captureEnergyParticles = capGo.AddComponent<ParticleSystem>();
            captureEnergyParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var sMain = captureEnergyParticles.main;
            sMain.playOnAwake = false;
            sMain.loop = true;
            sMain.simulationSpace = ParticleSystemSimulationSpace.World;
            sMain.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.55f);
            sMain.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 2.8f);
            sMain.startSize = new ParticleSystem.MinMaxCurve(0.038f, 0.082f);
            sMain.gravityModifier = -0.5f;
            sMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.52f, 0.12f, 0.92f),
                new Color(0.22f, 0.94f, 1.0f, 0.95f));
            sMain.maxParticles = 56;
            var sEmit = captureEnergyParticles.emission;
            sEmit.rateOverTime = 0f;
            var sShape = captureEnergyParticles.shape;
            sShape.shapeType = ParticleSystemShapeType.Sphere;
            sShape.radius = visualRadius * 0.72f;
            var sForces = captureEnergyParticles.externalForces;
            sForces.enabled = false;
            var sRend = capGo.GetComponent<ParticleSystemRenderer>();
            if (energyParticleMaterial != null) sRend.sharedMaterial = energyParticleMaterial;
            sRend.renderMode = ParticleSystemRenderMode.Stretch;
            sRend.lengthScale = 1.8f;
            sRend.velocityScale = 0.045f;

            // 3. One-shot fracture burst erupting directly from the monster's body when Weak stacks apply or Assist Surge triggers.
            var shatterGo = new GameObject("WeakShatterBurst");
            shatterGo.transform.SetParent(proceduralRoot, false);
            shatterGo.transform.localPosition = Vector3.zero;
            weakShatterParticles = shatterGo.AddComponent<ParticleSystem>();
            weakShatterParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var bMain = weakShatterParticles.main;
            bMain.playOnAwake = false;
            bMain.loop = false;
            bMain.simulationSpace = ParticleSystemSimulationSpace.World;
            bMain.startLifetime = new ParticleSystem.MinMaxCurve(0.24f, 0.50f);
            bMain.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 3.8f);
            bMain.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
            bMain.gravityModifier = 0.25f;
            bMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.75f, 0.36f, 1.0f, 1.0f),
                new Color(0.95f, 0.92f, 1.0f, 1.0f));
            bMain.maxParticles = 48;
            var bEmit = weakShatterParticles.emission;
            bEmit.rateOverTime = 0f;
            var bShape = weakShatterParticles.shape;
            bShape.shapeType = ParticleSystemShapeType.Sphere;
            bShape.radius = visualRadius * 0.55f;
            var bForces = weakShatterParticles.externalForces;
            bForces.enabled = false;
            var bRend = shatterGo.GetComponent<ParticleSystemRenderer>();
            if (energyParticleMaterial != null) bRend.sharedMaterial = energyParticleMaterial;
            bRend.renderMode = ParticleSystemRenderMode.Stretch;
            bRend.lengthScale = 2.0f;
            bRend.velocityScale = 0.04f;
        }

        private void BuildProceduralWaterSystems()
        {
            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource)
                ?? Shader.Find("Sprites/Default");
            if (particleShader != null)
            {
                waterParticleMaterial = new Material(particleShader) { hideFlags = HideFlags.DontSave };
                if (waterParticleMaterial.HasProperty(BaseColorId))
                {
                    waterParticleMaterial.SetColor(BaseColorId, new Color(0.45f, 0.84f, 1f, 0.85f));
                }
            }

            var dripGo = new GameObject("WaterDrips");
            dripGo.transform.SetParent(proceduralRoot, false);
            proceduralWaterDrips = dripGo.AddComponent<ParticleSystem>();
            var dripMain = proceduralWaterDrips.main;
            dripMain.playOnAwake = false;
            dripMain.loop = true;
            dripMain.simulationSpace = ParticleSystemSimulationSpace.World;
            dripMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            dripMain.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.25f);
            dripMain.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.095f);
            dripMain.gravityModifier = 1.65f;
            dripMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.42f, 0.82f, 1f, 0.78f),
                new Color(0.85f, 0.97f, 1f, 0.88f));
            dripMain.maxParticles = 48;

            var dripEmission = proceduralWaterDrips.emission;
            dripEmission.rateOverTime = 24f;
            var dripShape = proceduralWaterDrips.shape;
            dripShape.shapeType = ParticleSystemShapeType.Sphere;
            dripShape.radius = visualRadius * 0.68f;
            var dripForces = proceduralWaterDrips.externalForces;
            dripForces.enabled = false;

            var dripRenderer = dripGo.GetComponent<ParticleSystemRenderer>();
            if (waterParticleMaterial != null) dripRenderer.sharedMaterial = waterParticleMaterial;
            dripRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            dripRenderer.lengthScale = 2.4f;
            dripRenderer.velocityScale = 0.06f;

            var rippleGo = new GameObject("WetFootRipples");
            rippleGo.transform.SetParent(transform, false);
            rippleGo.transform.localPosition = new Vector3(0f, 0.06f, 0f);
            rippleGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            wetFootRipples = rippleGo.AddComponent<ParticleSystem>();
            var ripMain = wetFootRipples.main;
            ripMain.playOnAwake = false;
            ripMain.loop = true;
            ripMain.simulationSpace = ParticleSystemSimulationSpace.World;
            ripMain.startLifetime = 0.75f;
            ripMain.startSpeed = 0f;
            ripMain.startSize = visualRadius * 1.45f;
            ripMain.startColor = new Color(0.42f, 0.86f, 1f, 0.45f);
            ripMain.maxParticles = 8;

            var ripEmission = wetFootRipples.emission;
            ripEmission.rateOverTime = 2.6f;
            var ripShape = wetFootRipples.shape;
            ripShape.enabled = false;

            var ripSizeOverLife = wetFootRipples.sizeOverLifetime;
            ripSizeOverLife.enabled = true;
            ripSizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.25f),
                new Keyframe(1f, 1.0f)));

            var ripColorOverLife = wetFootRipples.colorOverLifetime;
            ripColorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.5f, 0.9f, 1f), 0f), new GradientColorKey(new Color(0.35f, 0.75f, 1f), 1f) },
                new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0f, 1f) });
            ripColorOverLife.color = grad;

            var ripForces = wetFootRipples.externalForces;
            ripForces.enabled = false;

            var ripRenderer = rippleGo.GetComponent<ParticleSystemRenderer>();
            ripRenderer.renderMode = ParticleSystemRenderMode.Mesh;
            ripRenderer.alignment = ParticleSystemRenderSpace.Local;
            if (waterParticleMaterial != null)
            {
                waterRippleMaterial = new Material(waterParticleMaterial) { hideFlags = HideFlags.DontSave };
                waterRippleMaterial.SetFloat("_CaptureRing", 1f);
                ripRenderer.sharedMaterial = waterRippleMaterial;
            }
            ripRenderer.mesh = GetOrCreateQuadMesh();
        }

        private static Mesh GetOrCreateQuadMesh()
        {
            if (sharedQuadMesh != null) return sharedQuadMesh;
            var m = new Mesh { name = "StatusBillboardQuad" };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateNormals();
            sharedQuadMesh = m;
            return sharedQuadMesh;
        }

        private void FindParticlesInChildren()
        {
            var childSystems = GetComponentsInChildren<ParticleSystem>(true);
            foreach (var ps in childSystems)
            {
                if (ps == proceduralWaterDrips || ps == wetFootRipples || ps == weakMistParticles ||
                    ps == weakEmberParticles || ps == captureEnergyParticles || ps == weakShatterParticles) continue;

                string lowerName = ps.gameObject.name.ToLowerInvariant();
                if (waterParticles == null && lowerName.Contains("water")) waterParticles = ps;
                else if (freezeParticles == null && (lowerName.Contains("freeze") || lowerName.Contains("ice") || lowerName.Contains("frost"))) freezeParticles = ps;
                else if (weakParticles == null && (lowerName.Contains("weak") || lowerName.Contains("debuff"))) weakParticles = ps;
            }
        }

        private void TryInstantiateSharedPrefab()
        {
            GameObject template = vfxPrefab
                ?? Resources.Load<GameObject>(DefaultResourcePath)
                ?? Resources.Load<GameObject>(FallbackResourcePath);
            if (template == null) return;

            Transform targetParent = attachPoint != null ? attachPoint : transform;
            spawnedVfxInstance = Instantiate(template, targetParent);
            spawnedVfxInstance.name = "StatusVFX_Instance";
            spawnedVfxInstance.transform.localPosition = attachPoint == null ? localCenterOffset : Vector3.zero;
            spawnedVfxInstance.transform.localRotation = Quaternion.identity;

            if (spawnedVfxInstance.TryGetComponent<EntityStatusVisuals>(out var prefabVisuals))
            {
                if (waterParticles == null) waterParticles = prefabVisuals.waterParticles;
                if (freezeParticles == null) freezeParticles = prefabVisuals.freezeParticles;
                if (weakParticles == null) weakParticles = prefabVisuals.weakParticles;
                prefabVisuals.enabled = false;
            }
        }

        #region Public Visual Controls

        public void SetDangerProfile(int totalStars, int effectiveStars)
        {
            EnsureInitialized();
            totalDangerStars = Mathf.Max(1, totalStars);
            effectiveDangerStars = Mathf.Clamp(effectiveStars, 0, totalDangerStars);
        }

        public void SetCaptureState(float progress, bool tethered)
        {
            EnsureInitialized();
            captureProgress = Mathf.Clamp01(progress);
            isTethered = tethered;
        }

        public void SetWeaknessExpiring(bool expiringSoon)
        {
            EnsureInitialized();
            weaknessExpiringSoon = expiringSoon;
        }

        public void TriggerSurgeFlash()
        {
            EnsureInitialized();
            surgeFlash = 1f;
            if (weakShatterParticles != null && !ShouldSuppressFirstPersonOverlay())
            {
                var emitParams = new ParticleSystem.EmitParams
                {
                    startColor = new Color(0.26f, 0.96f, 1.0f, 1.0f)
                };
                weakShatterParticles.Emit(emitParams, 20);
            }
        }

        public void TriggerStruggleFlash()
        {
            EnsureInitialized();
            struggleFlash = 1f;
        }

        public void SetDead(bool dead)
        {
            isDead = dead;
            if (isDead) OnDeath();
            else if (spawnedVfxInstance != null) spawnedVfxInstance.SetActive(true);
        }

        public void SetWater(bool active)
        {
            EnsureInitialized();
            if (isDead && active) return;
            isWaterActive = active;
            UpdateWaterVisuals();
        }

        public void SetFreeze(bool active)
        {
            EnsureInitialized();
            if (isDead && active) return;
            isFreezeActive = active;
            UpdateFreezeVisuals();
        }

        public void SetWeakStacks(int stacks)
        {
            EnsureInitialized();
            if (isDead && stacks > 0) return;

            int previous = currentWeakStacks;
            currentWeakStacks = Mathf.Max(0, stacks);
            if (currentWeakStacks > previous)
            {
                weakHitFlash = 1f;
                if (weakShatterParticles != null && !ShouldSuppressFirstPersonOverlay())
                {
                    weakShatterParticles.Emit(Mathf.Clamp(12 + currentWeakStacks * 4, 14, 26));
                }
            }
            UpdateWeakVisuals();
        }

        public void OnDeath()
        {
            isDead = true;
            EnsureInitialized();
            isWaterActive = false;
            isFreezeActive = false;
            currentWeakStacks = 0;
            captureProgress = 0f;
            isTethered = false;
            activeCaptureWeight = 0f;
            activeWeakWeight = 0f;
            smoothedWeakLevel = 0f;
            weaknessExpiringSoon = false;
            weakHitFlash = 0f;
            surgeFlash = 0f;
            struggleFlash = 0f;

            StopParticleSystem(waterParticles, clear: true);
            StopParticleSystem(freezeParticles, clear: true);
            StopParticleSystem(weakParticles, clear: true);
            StopParticleSystem(proceduralWaterDrips, clear: true);
            StopParticleSystem(wetFootRipples, clear: true);
            StopParticleSystem(weakMistParticles, clear: true);
            StopParticleSystem(weakEmberParticles, clear: true);
            StopParticleSystem(captureEnergyParticles, clear: true);
            StopParticleSystem(weakShatterParticles, clear: true);

            if (spawnedVfxInstance != null)
            {
                var allParticles = spawnedVfxInstance.GetComponentsInChildren<ParticleSystem>(true);
                for (int i = 0; i < allParticles.Length; i++)
                {
                    if (allParticles[i] != null)
                    {
                        allParticles[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        allParticles[i].Clear(true);
                    }
                }
                spawnedVfxInstance.SetActive(false);
            }

            SetCaptureOverlayActive(false);
            SetElectricArcsActive(false);
            ApplySurfaceMaterialState();
        }

        public void OnCapture() => OnDeath();

        public void OnRevive(bool isFrozen, bool isWater, int weakStacks)
        {
            isDead = false;
            if (spawnedVfxInstance != null) spawnedVfxInstance.SetActive(true);
            EnsureInitialized();
            SetFreeze(isFrozen);
            SetWater(isWater);
            SetWeakStacks(weakStacks);
        }

        #endregion

        #region Visual Updaters

        private void UpdateWaterVisuals()
        {
            bool active = isWaterActive && !isDead;
            if (active)
            {
                PlayParticleSystem(proceduralWaterDrips);
                PlayParticleSystem(wetFootRipples);
            }
            else
            {
                StopParticleSystem(proceduralWaterDrips, clear: true);
                StopParticleSystem(wetFootRipples, clear: true);
            }

            StopParticleSystem(waterParticles, clear: true);
            ApplySurfaceMaterialState();
        }

        private void UpdateFreezeVisuals()
        {
            bool active = isFreezeActive && !isDead;
            SetElectricArcsActive(active);
            if (active) nextArcRefreshTime = 0f;

            StopParticleSystem(freezeParticles, clear: true);
            ApplySurfaceMaterialState();
        }

        private void UpdateWeakVisuals()
        {
            bool active = currentWeakStacks > 0 && !isDead && !ShouldSuppressFirstPersonOverlay();
            float stackScale = Mathf.Clamp01(currentWeakStacks / 3f);

            if (weakMistParticles != null)
            {
                var mMain = weakMistParticles.main;
                mMain.startSize = new ParticleSystem.MinMaxCurve(
                    Mathf.Lerp(0.16f, 0.30f, stackScale),
                    Mathf.Lerp(0.30f, 0.56f, stackScale));
                var mEmit = weakMistParticles.emission;
                mEmit.rateOverTime = active ? Mathf.Lerp(4.5f, 19.5f, stackScale) : 0f;
                if (active) PlayParticleSystem(weakMistParticles);
                else StopParticleSystem(weakMistParticles, clear: false);
            }

            if (weakEmberParticles != null)
            {
                var emit = weakEmberParticles.emission;
                float sparkScale = Mathf.Max(0.4f, weakEmissionPerStack / 10f);
                emit.rateOverTime = active ? Mathf.Lerp(3.5f, 21f, stackScale) * sparkScale : 0f;
                if (active) PlayParticleSystem(weakEmberParticles);
                else StopParticleSystem(weakEmberParticles, clear: false);
            }

            StopParticleSystem(weakParticles, clear: true);
        }

        private void UpdateCaptureAndWeakVisuals(float dt)
        {
            bool suppress = isDead || ShouldSuppressFirstPersonOverlay();

            // 1. Direct-On-Model Active Capture Weight (strictly while tethered).
            float targetCaptureWeight = (!suppress && isTethered) ? 1f : 0f;
            float captureFadeRate = targetCaptureWeight > activeCaptureWeight ? 8.0f : 5.5f;
            activeCaptureWeight = dt > 0f
                ? Mathf.MoveTowards(activeCaptureWeight, targetCaptureWeight, captureFadeRate * dt)
                : targetCaptureWeight;

            // 2. Direct-On-Model Weak Destabilization Weight & Level (1 -> 2 -> 3+ stacks, zero UI).
            float targetWeakWeight = (!suppress && currentWeakStacks > 0) ? 1f : 0f;
            float weakFadeRate = targetWeakWeight > activeWeakWeight ? 7.5f : 3.4f;
            activeWeakWeight = dt > 0f
                ? Mathf.MoveTowards(activeWeakWeight, targetWeakWeight, weakFadeRate * dt)
                : targetWeakWeight;

            float targetWeakLevel = currentWeakStacks <= 0
                ? 0f
                : currentWeakStacks == 1 ? 0.33f
                : currentWeakStacks == 2 ? 0.67f
                : 1.0f;
            if (currentWeakStacks > 0)
            {
                smoothedWeakLevel = dt > 0f
                    ? Mathf.MoveTowards(smoothedWeakLevel, targetWeakLevel, 4.5f * dt)
                    : targetWeakLevel;
            }
            else if (activeWeakWeight <= 0.01f)
            {
                smoothedWeakLevel = 0f;
            }

            // Sputter weak particles subtly when weakness is about to expire so the dying-signal reads physically.
            if (!suppress && currentWeakStacks > 0 && weaknessExpiringSoon)
            {
                float sputter = Mathf.Sin(Time.time * 16f) > -0.15f ? 1f : 0.25f;
                float stackScale = Mathf.Clamp01(currentWeakStacks / 3f);
                if (weakMistParticles != null)
                {
                    var mEmit = weakMistParticles.emission;
                    mEmit.rateOverTime = Mathf.Lerp(4.5f, 19.5f, stackScale) * sputter;
                }
                if (weakEmberParticles != null)
                {
                    var wEmit = weakEmberParticles.emission;
                    float sparkScale = Mathf.Max(0.4f, weakEmissionPerStack / 10f);
                    wEmit.rateOverTime = Mathf.Lerp(3.5f, 21f, stackScale) * sparkScale * sputter;
                }
            }

            bool showOverlay = activeCaptureWeight > 0.01f || activeWeakWeight > 0.01f;
            SetCaptureOverlayActive(showOverlay);

            if (captureEnergyParticles != null)
            {
                var emit = captureEnergyParticles.emission;
                if (!suppress && isTethered)
                {
                    emit.rateOverTime = Mathf.Lerp(10f, 38f, captureProgress) + surgeFlash * 24f;
                    PlayParticleSystem(captureEnergyParticles);
                }
                else
                {
                    emit.rateOverTime = 0f;
                    StopParticleSystem(captureEnergyParticles, clear: false);
                }
            }

            if (!showOverlay) return;

            if (captureOverlayMaterial != null)
            {
                Vector3 worldMin = transform.TransformPoint(new Vector3(localCenterOffset.x, localBottomOffsetY, localCenterOffset.z));
                Vector3 worldMax = transform.TransformPoint(new Vector3(localCenterOffset.x, localTopOffsetY, localCenterOffset.z));
                Matrix4x4 entityInvPose = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one).inverse;

                captureOverlayMaterial.SetColor(WarmColorId, new Color(1.0f, 0.44f, 0.08f, 1f));
                captureOverlayMaterial.SetColor(ReadyColorId, new Color(0.14f, 0.95f, 1.0f, 1f));
                captureOverlayMaterial.SetFloat(CaptureProgressId, captureProgress);
                captureOverlayMaterial.SetFloat(ActiveWeightId, activeCaptureWeight);
                captureOverlayMaterial.SetFloat(SurgeFlashId, surgeFlash);
                captureOverlayMaterial.SetFloat(StruggleFlashId, struggleFlash);
                captureOverlayMaterial.SetFloat(BoundsMinYId, worldMin.y);
                captureOverlayMaterial.SetFloat(BoundsMaxYId, worldMax.y);

                captureOverlayMaterial.SetColor(WeakColorId, new Color(0.64f, 0.24f, 1.0f, 1f));
                captureOverlayMaterial.SetColor(WeakCoreColorId, new Color(0.95f, 0.90f, 1.0f, 1f));
                captureOverlayMaterial.SetFloat(WeakWeightId, activeWeakWeight);
                captureOverlayMaterial.SetFloat(WeakLevelId, smoothedWeakLevel);
                captureOverlayMaterial.SetFloat(WeakExpiringId, weaknessExpiringSoon ? 1f : 0f);
                captureOverlayMaterial.SetFloat(WeakHitFlashId, weakHitFlash);
                captureOverlayMaterial.SetFloat(CrackScaleId, Mathf.Clamp(2.85f / Mathf.Max(0.75f, visualRadius), 1.9f, 3.4f));
                captureOverlayMaterial.SetMatrix(EntityInvPoseId, entityInvPose);
            }

            if (captureGlowLight != null)
            {
                if (activeCaptureWeight > 0.01f)
                {
                    captureGlowLight.enabled = true;
                    Color glowCol = Color.Lerp(new Color(1.0f, 0.45f, 0.10f), new Color(0.16f, 0.94f, 1.0f), captureProgress * 0.85f);
                    glowCol = Color.Lerp(glowCol, Color.white, surgeFlash);
                    glowCol = Color.Lerp(glowCol, new Color(1.0f, 0.16f, 0.08f), struggleFlash);
                    captureGlowLight.color = glowCol;
                    float pulse = 0.88f + 0.12f * Mathf.Sin(Time.time * 18f);
                    captureGlowLight.intensity = Mathf.Lerp(1.6f, 4.4f, captureProgress) * activeCaptureWeight * pulse + surgeFlash * 2.6f;
                }
                else
                {
                    // Subtle eerie violet glow on strongly weakened monsters (2-3+ stacks) or briefly when a new stack cracks in.
                    float baseWeakGlow = Mathf.Lerp(0f, 0.95f, Mathf.InverseLerp(0.35f, 1f, smoothedWeakLevel)) * activeWeakWeight;
                    float expireMul = weaknessExpiringSoon ? (0.45f + 0.55f * Mathf.Abs(Mathf.Sin(Time.time * 14f))) : 1f;
                    float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * (5.5f + smoothedWeakLevel * 7f));
                    float weakGlowIntensity = baseWeakGlow * pulse * expireMul + weakHitFlash * 1.45f;
                    bool enableWeakLight = weakGlowIntensity > 0.05f;
                    captureGlowLight.enabled = enableWeakLight;
                    if (enableWeakLight)
                    {
                        captureGlowLight.color = Color.Lerp(new Color(0.62f, 0.24f, 1.0f), new Color(0.95f, 0.90f, 1.0f), weakHitFlash * 0.65f);
                        captureGlowLight.intensity = weakGlowIntensity;
                    }
                    else
                    {
                        captureGlowLight.intensity = 0f;
                    }
                }
            }
        }

        private void UpdateElectricFreezeVisuals()
        {
            if (!isFreezeActive || isDead) return;

            if (freezeLight != null)
            {
                freezeLight.enabled = true;
                freezeLight.intensity = 1.4f + Mathf.PerlinNoise(Time.time * 28f, 0.37f) * 2.0f;
            }

            if (electricArcs == null || Time.time < nextArcRefreshTime) return;
            nextArcRefreshTime = Time.time + 0.065f;

            float rad = visualRadius * 0.78f;
            float halfH = visualHeight * 0.42f;
            for (int a = 0; a < electricArcs.Length; a++)
            {
                LineRenderer lr = electricArcs[a];
                if (lr == null) continue;

                Vector3 start = RandomSurfacePoint(rad, halfH);
                Vector3 end = RandomSurfacePoint(rad, halfH);
                Vector3[] pts = electricArcPoints[a];
                for (int i = 0; i < ElectricArcSegments; i++)
                {
                    float frac = (float)i / (ElectricArcSegments - 1);
                    Vector3 p = Vector3.Lerp(start, end, frac);
                    if (i > 0 && i < ElectricArcSegments - 1)
                    {
                        float jitterAmp = Mathf.Sin(frac * Mathf.PI) * rad * 0.32f;
                        p += Random.insideUnitSphere * jitterAmp;
                    }
                    pts[i] = p;
                }
                lr.SetPositions(pts);
            }
        }

        private static Vector3 RandomSurfacePoint(float radius, float halfHeight)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float y = Random.Range(-halfHeight, halfHeight);
            float r = radius * Random.Range(0.65f, 1.05f);
            return new Vector3(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r);
        }

        private void SetCaptureOverlayActive(bool active)
        {
            if (captureOverlayClones != null)
            {
                for (int i = 0; i < captureOverlayClones.Length; i++)
                {
                    if (captureOverlayClones[i] != null) captureOverlayClones[i].enabled = active;
                }
            }
            if (captureGlowLight != null)
            {
                captureGlowLight.enabled = active;
                if (!active) captureGlowLight.intensity = 0f;
            }
        }

        private void SetElectricArcsActive(bool active)
        {
            if (electricArcs != null)
            {
                for (int i = 0; i < electricArcs.Length; i++)
                {
                    if (electricArcs[i] != null) electricArcs[i].enabled = active;
                }
            }
            if (freezeLight != null)
            {
                freezeLight.enabled = active;
                if (!active) freezeLight.intensity = 0f;
            }
        }

        public static Color GetDifficultyColor(int effectiveStars)
        {
            if (effectiveStars <= 1) return new Color(0.14f, 0.94f, 1.0f, 1.0f);
            if (effectiveStars == 2) return new Color(1.0f, 0.84f, 0.24f, 1.0f);
            if (effectiveStars == 3) return new Color(1.0f, 0.46f, 0.14f, 1.0f);
            return new Color(1.0f, 0.20f, 0.16f, 1.0f);
        }

        private void PlayParticleSystem(ParticleSystem ps)
        {
            if (ps == null || isDead) return;
            if (!ps.isPlaying) ps.Play(true);
        }

        private void StopParticleSystem(ParticleSystem ps, bool clear)
        {
            if (ps == null) return;
            var stopBehavior = clear
                ? ParticleSystemStopBehavior.StopEmittingAndClear
                : ParticleSystemStopBehavior.StopEmitting;
            ps.Stop(true, stopBehavior);
            if (clear) ps.Clear(true);
        }

        private void ApplySurfaceMaterialState()
        {
            if (entityRenderers == null || entityPropertyBlock == null) return;

            bool wet = isWaterActive && !isDead;
            bool freezeTint = applyFreezeTint && isFreezeActive && !isDead;

            for (int i = 0; i < entityRenderers.Length; i++)
            {
                Renderer rend = entityRenderers[i];
                if (rend == null) continue;

                entityPropertyBlock.Clear();
                bool modified = false;

                if (wet && rendererHasSmoothness[i])
                {
                    entityPropertyBlock.SetFloat(SmoothnessId, Mathf.Max(originalSmoothness[i], 0.88f));
                    modified = true;
                }

                if (freezeTint)
                {
                    entityPropertyBlock.SetColor(BaseColorId, freezeColor);
                    entityPropertyBlock.SetColor(ColorId, freezeColor);
                    modified = true;
                }

                rend.SetPropertyBlock(modified ? entityPropertyBlock : null);
            }
        }

        #endregion
    }
}
