using Player.Movement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Base.Radar
{
    /// <summary>
    /// Drives the Radar's orbital beam strike presentation:
    /// - Preserves the authored FieryOrbitalBeam cylinder, MoltenShockwave, MoltenCraterDecal,
    ///   ImpactLight, and distance-attenuated camera shake.
    /// - Layers colossal Ghostbusters-inspired chaotic energy VFX around the pillar:
    ///   sky-to-ground ignition slam, 3 massive spiraling chaotic molten plasma strands,
    ///   4 colossal crackling cyan-white ionization lightning arcs (vertical column + crater ground
    ///   tendrils tying visually into the Beam's Freeze/Weakness effect), 2 wild outer stray whip
    ///   filaments, an explosive ground impact burst, and swirling fiery/cyan updraft embers.
    /// </summary>
    public class OrbitalStrikeVisuals : MonoBehaviour
    {
        private const string BeamShaderResource = "BeamEffect";
        private const string BeamShaderFallbackName = "ProjectPortal/Beam Effect";
        private const string ParticleShaderName = "ProjectPortal/VFX/OrbitalBeamParticles";
        private const string ParticleShaderFallbackName = "ProjectPortal/Capture Particles";
        private const string DefaultSpriteShaderName = "Sprites/Default";

        private const int PlasmaStrandCount = 3;
        private const int PlasmaSegments = 72;
        private const int ColumnArcCount = 2;
        private const int ColumnArcSegments = 32;
        private const int GroundArcCount = 4;
        private const int GroundArcSegments = 14;
        private const int WildStrayCount = 2;
        private const int WildStraySegments = 32;

        private const float ColumnHeightMeters = 135f;
        private const float ArcRejitterInterval = 0.048f;
        private const float WildRefreshInterval = 0.11f;

        private static readonly Color MoltenPlasmaColor = new Color(1.0f, 0.36f, 0.05f, 1f);
        private static readonly Color MoltenCoreColor = new Color(1.0f, 0.94f, 0.72f, 1f);
        private static readonly Color IonLightningColor = new Color(0.26f, 0.86f, 1.0f, 1f);
        private static readonly Color IonCoreColor = new Color(0.92f, 0.99f, 1.0f, 1f);

        private static readonly int StrikeWidthScaleId = Shader.PropertyToID("_StrikeWidthScale");
        private static readonly int ProgressId = Shader.PropertyToID("_Progress");
        private static readonly int CoolDownId = Shader.PropertyToID("_CoolDown");

        private static readonly int MainColorId = Shader.PropertyToID("_MainColor");
        private static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        private static readonly int ScrollSpeedId = Shader.PropertyToID("_ScrollSpeed");
        private static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
        private static readonly int CoreWidthId = Shader.PropertyToID("_CoreWidth");
        private static readonly int PulseIntensityId = Shader.PropertyToID("_PulseIntensity");
        private static readonly int StabilityId = Shader.PropertyToID("_Stability");
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int ElectricModeId = Shader.PropertyToID("_ElectricMode");
        private static readonly int ParticleModeId = Shader.PropertyToID("_ParticleMode");

        [Header("Renderers")]
        [SerializeField] private MeshRenderer beamRenderer;
        [SerializeField] private MeshRenderer shockwaveRenderer;
        [SerializeField] private MeshRenderer craterRenderer;

        [Header("Particle Visuals & Static Collision")]
        [SerializeField] private Material sparkParticleMaterial;
        [SerializeField] private Material emberParticleMaterial;
        [SerializeField] private Material ionGlintParticleMaterial;
        [SerializeField] private Material sparkTrailMaterial;
        [SerializeField] private LayerMask staticWallCollisionLayers = 1;

        [Header("Lighting")]
        [SerializeField] private Light impactLight;
        [SerializeField] private float peakLightIntensity = 24f;
        [SerializeField] private float sustainLightIntensity = 9f;
        [SerializeField] private float lightRange = 35f;

        [Header("Timeline Settings")]
        [SerializeField] private float totalDuration = 7.0f;
        [SerializeField] private float ignitionDuration = 0.35f;
        [SerializeField] private float collapseDuration = 0.65f;
        [SerializeField] private float shockwaveDuration = 0.85f;
        [SerializeField] private float maxShockwaveScale = 26f;

        [Header("Camera Shake")]
        [SerializeField] private float maxShakeDistance = 60f;
        [SerializeField] private float shakeAmplitude = 0.14f;

        private MaterialPropertyBlock beamMpb;
        private MaterialPropertyBlock shockwaveMpb;
        private MaterialPropertyBlock craterMpb;

        private float elapsedTime;
        private bool shockwaveActive = true;
        private bool impactBurstFired;
        private Vector3 initialShockwaveScale;

        // Procedural chaotic orbital strands, ionization lightning, wild whips & updraft particles.
        private LineRenderer[] plasmaStrands;
        private LineRenderer[] columnArcs;
        private LineRenderer[] groundArcs;
        private LineRenderer[] wildStrays;
        private Vector3[][] plasmaPoints;
        private Vector3[][] columnArcPoints;
        private Vector3[][] groundArcPoints;
        private Vector3[][] wildStrayPoints;

        private float[] wildStartFracs;
        private float[] wildEndFracs;
        private float[] wildAngles;
        private float[] wildRadii;

        private Material plasmaMaterial;
        private Material ionArcMaterial;
        private Material wildMaterial;
        private Material runtimeSparkMaterial;
        private Material runtimeEmberMaterial;
        private Material runtimeIonGlintMaterial;
        private Material runtimeTrailMaterial;
        private ParticleSystem groundImpactBurst;
        private ParticleSystem updraftEmbers;
        private ParticleSystem ionCracklingSparks;

        private float spiralPhase;
        private float nextArcRefreshTime;
        private float nextWildRefreshTime;

        // Camera shake state
        private Transform targetCameraTransform;
        private Vector3 appliedShakeOffset;
        private float shakeRemainingDuration;
        private float currentShakeStrength;

        private void Awake()
        {
            beamMpb = new MaterialPropertyBlock();
            shockwaveMpb = new MaterialPropertyBlock();
            craterMpb = new MaterialPropertyBlock();

            if (shockwaveRenderer != null)
            {
                initialShockwaveScale = shockwaveRenderer.transform.localScale;
            }

            if (impactLight != null)
            {
                impactLight.range = lightRange;
                impactLight.intensity = 0f;
            }

            SetBeamWidth(0f);
            SetShockwaveProgress(0f);
            SetCraterCooldown(0f);

            BuildOrbitalChaosRig();
        }

        private void Start()
        {
            TriggerCameraShake();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            elapsedTime += dt;
            float t = elapsedTime;

            // 1. Shockwave expansion
            if (shockwaveActive && shockwaveRenderer != null)
            {
                if (t <= shockwaveDuration)
                {
                    float p = Mathf.Clamp01(t / shockwaveDuration);
                    float easeOutP = 1f - (1f - p) * (1f - p);
                    SetShockwaveProgress(easeOutP);

                    float currentScale = Mathf.Lerp(initialShockwaveScale.x, maxShockwaveScale, easeOutP);
                    shockwaveRenderer.transform.localScale = new Vector3(currentScale, initialShockwaveScale.y, currentScale);
                }
                else
                {
                    shockwaveActive = false;
                    shockwaveRenderer.gameObject.SetActive(false);
                }
            }

            // 2. Beam width ignition -> sustain -> collapse
            float width = 0f;
            float slamExtend = 1f;
            bool isCollapsing = false;
            if (t < ignitionDuration)
            {
                float p = Mathf.Clamp01(t / Mathf.Max(0.01f, ignitionDuration));
                width = Mathf.SmoothStep(0f, 1f, p);
                // Rapid sky-to-ground slam finishes in the first ~65% of ignitionDuration!
                float slamP = Mathf.Clamp01(p / 0.65f);
                slamExtend = 1f - (1f - slamP) * (1f - slamP);
            }
            else if (t < totalDuration - collapseDuration)
            {
                float pulse = Mathf.Sin(t * 14f) * 0.045f + Mathf.Cos(t * 23f) * 0.02f;
                width = 1.0f + pulse;
            }
            else
            {
                isCollapsing = true;
                float collapseElapsed = t - (totalDuration - collapseDuration);
                float p = Mathf.Clamp01(collapseElapsed / Mathf.Max(0.01f, collapseDuration));
                width = Mathf.Lerp(1.0f, 0f, p * p);
            }
            SetBeamWidth(width);

            // 3. Crater cooling down over lifetime
            if (craterRenderer != null)
            {
                float coolDown = Mathf.Clamp01(t / totalDuration);
                SetCraterCooldown(coolDown);
            }

            // 4. Dynamic Lighting
            if (impactLight != null)
            {
                if (t < 0.22f)
                {
                    impactLight.intensity = Mathf.Lerp(0f, peakLightIntensity, t / 0.22f);
                }
                else if (t < 0.6f)
                {
                    float p = (t - 0.22f) / 0.38f;
                    impactLight.intensity = Mathf.Lerp(peakLightIntensity, sustainLightIntensity, p);
                }
                else if (t < totalDuration - collapseDuration)
                {
                    float flicker = Mathf.Sin(t * 18f) * 1.6f + Mathf.Cos(t * 29f) * 0.9f;
                    impactLight.intensity = sustainLightIntensity + flicker;
                }
                else
                {
                    float collapseElapsed = t - (totalDuration - collapseDuration);
                    float p = Mathf.Clamp01(collapseElapsed / Mathf.Max(0.01f, collapseDuration));
                    impactLight.intensity = Mathf.Lerp(sustainLightIntensity, 0f, p);
                }
            }

            // 5. Chaotic orbital plasma strands, ionization lightning, ground tendrils & ember updraft
            UpdateOrbitalChaosVisuals(dt, width, slamExtend, isCollapsing);
        }

        private void LateUpdate()
        {
            if (targetCameraTransform != null)
            {
                if (appliedShakeOffset != Vector3.zero)
                {
                    targetCameraTransform.localPosition -= appliedShakeOffset;
                    appliedShakeOffset = Vector3.zero;
                }

                if (shakeRemainingDuration > 0f)
                {
                    shakeRemainingDuration -= Time.deltaTime;
                    float damp = Mathf.Clamp01(shakeRemainingDuration / 0.7f);
                    float x = (Mathf.PerlinNoise(Time.time * 28f, 0f) * 2f - 1f) * currentShakeStrength * damp;
                    float y = (Mathf.PerlinNoise(0f, Time.time * 28f) * 2f - 1f) * currentShakeStrength * damp;

                    appliedShakeOffset = new Vector3(x, y, 0f);
                    targetCameraTransform.localPosition += appliedShakeOffset;
                }
            }
        }

        private void OnDisable()
        {
            if (targetCameraTransform != null && appliedShakeOffset != Vector3.zero)
            {
                targetCameraTransform.localPosition -= appliedShakeOffset;
                appliedShakeOffset = Vector3.zero;
            }
            SetAllProceduralLinesEnabled(false);
        }

        private void OnDestroy()
        {
            if (plasmaMaterial != null) { Destroy(plasmaMaterial); plasmaMaterial = null; }
            if (ionArcMaterial != null) { Destroy(ionArcMaterial); ionArcMaterial = null; }
            if (wildMaterial != null) { Destroy(wildMaterial); wildMaterial = null; }
            if (runtimeSparkMaterial != null) { Destroy(runtimeSparkMaterial); runtimeSparkMaterial = null; }
            if (runtimeEmberMaterial != null) { Destroy(runtimeEmberMaterial); runtimeEmberMaterial = null; }
            if (runtimeIonGlintMaterial != null) { Destroy(runtimeIonGlintMaterial); runtimeIonGlintMaterial = null; }
            if (runtimeTrailMaterial != null) { Destroy(runtimeTrailMaterial); runtimeTrailMaterial = null; }
        }

        private Vector3 GetGroundWorldPos()
        {
            if (craterRenderer != null) return craterRenderer.transform.position;
            if (shockwaveRenderer != null) return shockwaveRenderer.transform.position;
            if (impactLight != null) return impactLight.transform.position;
            return transform.position + Vector3.down * 100f;
        }

        private void BuildOrbitalChaosRig()
        {
            Shader beamShader = Resources.Load<Shader>(BeamShaderResource)
                ?? Shader.Find(BeamShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);
            Shader particleShader = Shader.Find(ParticleShaderName)
                ?? Shader.Find(ParticleShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);

            plasmaMaterial = new Material(beamShader)
            {
                name = "OrbitalPlasmaStrandMat",
                hideFlags = HideFlags.DontSave
            };
            plasmaMaterial.SetColor(MainColorId, MoltenPlasmaColor * 2.2f);
            plasmaMaterial.SetColor(CoreColorId, MoltenCoreColor * 2.1f);
            plasmaMaterial.SetFloat(CoreWidthId, 0.28f);
            plasmaMaterial.SetFloat(ScrollSpeedId, 16f);
            plasmaMaterial.SetFloat(NoiseScaleId, 8f);
            plasmaMaterial.SetFloat(ElectricModeId, 0.22f);
            plasmaMaterial.SetFloat(PulseIntensityId, 1.25f);
            plasmaMaterial.SetFloat(StabilityId, 0.65f);
            plasmaMaterial.SetFloat(AlphaId, 0.92f);

            ionArcMaterial = new Material(beamShader)
            {
                name = "OrbitalIonLightningMat",
                hideFlags = HideFlags.DontSave
            };
            ionArcMaterial.SetColor(MainColorId, IonLightningColor * 2.1f);
            ionArcMaterial.SetColor(CoreColorId, IonCoreColor * 2.2f);
            ionArcMaterial.SetFloat(CoreWidthId, 0.16f);
            ionArcMaterial.SetFloat(ScrollSpeedId, 18f);
            ionArcMaterial.SetFloat(NoiseScaleId, 16f);
            ionArcMaterial.SetFloat(ElectricModeId, 1.0f);
            ionArcMaterial.SetFloat(PulseIntensityId, 1.3f);
            ionArcMaterial.SetFloat(StabilityId, 1.0f);
            ionArcMaterial.SetFloat(AlphaId, 0.96f);

            wildMaterial = new Material(beamShader)
            {
                name = "OrbitalWildWhipMat",
                hideFlags = HideFlags.DontSave
            };
            wildMaterial.SetColor(MainColorId, new Color(1.0f, 0.56f, 0.14f, 1f) * 1.9f);
            wildMaterial.SetColor(CoreColorId, MoltenCoreColor * 1.8f);
            wildMaterial.SetFloat(CoreWidthId, 0.20f);
            wildMaterial.SetFloat(ScrollSpeedId, 14f);
            wildMaterial.SetFloat(NoiseScaleId, 12f);
            wildMaterial.SetFloat(ElectricModeId, 0.72f);
            wildMaterial.SetFloat(PulseIntensityId, 1.15f);
            wildMaterial.SetFloat(StabilityId, 0.45f);
            wildMaterial.SetFloat(AlphaId, 0.85f);

            if (sparkParticleMaterial == null)
            {
                runtimeSparkMaterial = CreateRuntimeParticleMaterial(particleShader, "OrbitalSparkMat", 0f);
            }
            if (emberParticleMaterial == null)
            {
                runtimeEmberMaterial = CreateRuntimeParticleMaterial(particleShader, "OrbitalEmberMat", 1f);
            }
            if (ionGlintParticleMaterial == null)
            {
                runtimeIonGlintMaterial = CreateRuntimeParticleMaterial(particleShader, "OrbitalIonGlintMat", 2f);
            }
            if (sparkTrailMaterial == null)
            {
                runtimeTrailMaterial = CreateRuntimeParticleMaterial(particleShader, "OrbitalSparkTrailMat", 3f);
            }

            plasmaStrands = new LineRenderer[PlasmaStrandCount];
            plasmaPoints = new Vector3[PlasmaStrandCount][];
            for (int i = 0; i < PlasmaStrandCount; i++)
            {
                plasmaStrands[i] = CreateWorldLine($"OrbitalPlasmaStrand_{i}", plasmaMaterial, PlasmaSegments, 1.05f, 2.0f);
                plasmaPoints[i] = new Vector3[PlasmaSegments];
            }

            columnArcs = new LineRenderer[ColumnArcCount];
            columnArcPoints = new Vector3[ColumnArcCount][];
            for (int i = 0; i < ColumnArcCount; i++)
            {
                columnArcs[i] = CreateWorldLine($"OrbitalColumnArc_{i}", ionArcMaterial, ColumnArcSegments, 0.40f, 0.72f);
                columnArcPoints[i] = new Vector3[ColumnArcSegments];
            }

            groundArcs = new LineRenderer[GroundArcCount];
            groundArcPoints = new Vector3[GroundArcCount][];
            for (int i = 0; i < GroundArcCount; i++)
            {
                groundArcs[i] = CreateWorldLine($"OrbitalGroundArc_{i}", ionArcMaterial, GroundArcSegments, 0.45f, 0.08f);
                groundArcPoints[i] = new Vector3[GroundArcSegments];
            }

            wildStrays = new LineRenderer[WildStrayCount];
            wildStrayPoints = new Vector3[WildStrayCount][];
            wildStartFracs = new float[WildStrayCount];
            wildEndFracs = new float[WildStrayCount];
            wildAngles = new float[WildStrayCount];
            wildRadii = new float[WildStrayCount];
            for (int i = 0; i < WildStrayCount; i++)
            {
                wildStrays[i] = CreateWorldLine($"OrbitalWildWhip_{i}", i == 0 ? wildMaterial : ionArcMaterial, WildStraySegments, 0.48f, 0.22f);
                wildStrayPoints[i] = new Vector3[WildStraySegments];
            }
            RefreshWildStrayParams();

            BuildOrbitalParticleSystems();
        }

        private LineRenderer CreateWorldLine(string name, Material mat, int points, float startWidth, float endWidth)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.sharedMaterial = mat;
            lr.positionCount = points;
            lr.startWidth = startWidth;
            lr.endWidth = endWidth;
            lr.startColor = Color.white;
            lr.endColor = Color.white;
            lr.numCapVertices = 3;
            lr.numCornerVertices = 4;
            lr.textureMode = LineTextureMode.Stretch;
            lr.alignment = LineAlignment.View;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            return lr;
        }

        private Material CreateRuntimeParticleMaterial(Shader shader, string matName, float mode)
        {
            var mat = new Material(shader)
            {
                name = matName,
                hideFlags = HideFlags.DontSave
            };
            if (mat.HasProperty(ParticleModeId))
            {
                mat.SetFloat(ParticleModeId, mode);
            }
            return mat;
        }

        private void ConfigureStaticWallCollision(
            ParticleSystem ps,
            float bounce,
            float dampen,
            float lifetimeLoss,
            float radiusScale)
        {
            var col = ps.collision;
            col.enabled = true;
            col.type = ParticleSystemCollisionType.World;
            col.mode = ParticleSystemCollisionMode.Collision3D;
            col.quality = ParticleSystemCollisionQuality.High;
            // Static colliders only (walls, floors, ceilings, terrain) — never deflect off players/enemies.
            col.enableDynamicColliders = false;
            col.collidesWith = staticWallCollisionLayers;
            col.bounce = bounce;
            col.dampen = dampen;
            col.lifetimeLoss = lifetimeLoss;
            col.radiusScale = radiusScale;
            col.colliderForce = 0f;
            col.maxCollisionShapes = 256;
        }

        private void BuildOrbitalParticleSystems()
        {
            Vector3 groundPos = GetGroundWorldPos();
            Material sparkMat = sparkParticleMaterial != null ? sparkParticleMaterial : runtimeSparkMaterial;
            Material emberMat = emberParticleMaterial != null ? emberParticleMaterial : runtimeEmberMaterial;
            Material ionMat = ionGlintParticleMaterial != null ? ionGlintParticleMaterial : runtimeIonGlintMaterial;
            Material trailMat = sparkTrailMaterial != null ? sparkTrailMaterial : runtimeTrailMaterial;

            // 1. Explosive fiery plasma spark shower on touchdown with glowing ribbon trails & wall ricochet.
            var burstGo = new GameObject("OrbitalImpactBurst");
            burstGo.transform.SetParent(transform, false);
            burstGo.transform.position = groundPos + Vector3.up * 0.45f;
            groundImpactBurst = burstGo.AddComponent<ParticleSystem>();
            groundImpactBurst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var bMain = groundImpactBurst.main;
            bMain.playOnAwake = false;
            bMain.loop = false;
            bMain.simulationSpace = ParticleSystemSimulationSpace.World;
            bMain.scalingMode = ParticleSystemScalingMode.Local;
            bMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            bMain.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.55f);
            bMain.startSpeed = new ParticleSystem.MinMaxCurve(11f, 27f);
            bMain.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.48f);
            bMain.gravityModifier = 1.65f;
            bMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.90f, 0.58f, 1f),
                new Color(1.0f, 0.42f, 0.08f, 1f));
            bMain.maxParticles = 200;

            var bEmit = groundImpactBurst.emission;
            bEmit.rateOverTime = 0f;

            // Tight spawn radius inside the impact core so outward sparks collide with nearby walls rather than spawning behind them.
            var bShape = groundImpactBurst.shape;
            bShape.shapeType = ParticleSystemShapeType.Hemisphere;
            bShape.radius = 0.45f;
            bShape.radiusThickness = 1f;

            var bColOverLife = groundImpactBurst.colorOverLifetime;
            bColOverLife.enabled = true;
            var burstGrad = new Gradient();
            burstGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.96f, 0.82f), 0.0f),
                    new GradientColorKey(new Color(1.0f, 0.55f, 0.14f), 0.35f),
                    new GradientColorKey(new Color(0.85f, 0.16f, 0.03f), 0.80f),
                    new GradientColorKey(new Color(0.45f, 0.05f, 0.01f), 1.0f)
                },
                new[]
                {
                    new GradientAlphaKey(1.0f, 0.0f),
                    new GradientAlphaKey(0.95f, 0.55f),
                    new GradientAlphaKey(0.0f, 1.0f)
                });
            bColOverLife.color = new ParticleSystem.MinMaxGradient(burstGrad);

            var bSizeOverLife = groundImpactBurst.sizeOverLifetime;
            bSizeOverLife.enabled = true;
            bSizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.1f, 1.0f),
                new Keyframe(0.7f, 0.65f),
                new Keyframe(1f, 0.08f)));

            var bLimit = groundImpactBurst.limitVelocityOverLifetime;
            bLimit.enabled = true;
            bLimit.limit = 6.5f;
            bLimit.dampen = 0.06f;

            var bNoise = groundImpactBurst.noise;
            bNoise.enabled = true;
            bNoise.strength = 1.15f;
            bNoise.frequency = 0.95f;
            bNoise.scrollSpeed = 1.2f;
            bNoise.quality = ParticleSystemNoiseQuality.Medium;

            var bTrails = groundImpactBurst.trails;
            bTrails.enabled = true;
            bTrails.ratio = 0.80f;
            bTrails.lifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.22f);
            bTrails.minVertexDistance = 0.14f;
            bTrails.worldSpace = true;
            bTrails.dieWithParticles = true;
            bTrails.inheritParticleColor = true;
            bTrails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.62f),
                new Keyframe(1f, 0.0f)));
            var trailFade = new Gradient();
            trailFade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.35f, 0.06f), 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) });
            bTrails.colorOverTrail = new ParticleSystem.MinMaxGradient(trailFade);

            ConfigureStaticWallCollision(groundImpactBurst, bounce: 0.52f, dampen: 0.22f, lifetimeLoss: 0.16f, radiusScale: 0.7f);

            var bExt = groundImpactBurst.externalForces;
            bExt.enabled = false;
            var bRend = burstGo.GetComponent<ParticleSystemRenderer>();
            bRend.sharedMaterial = sparkMat;
            bRend.trailMaterial = trailMat;
            bRend.renderMode = ParticleSystemRenderMode.Stretch;
            bRend.lengthScale = 2.6f;
            bRend.velocityScale = 0.045f;
            bRend.shadowCastingMode = ShadowCastingMode.Off;
            bRend.receiveShadows = false;

            // 2. Continuous swirling incandescent cinders & updraft embers curling up out of the crater.
            var updraftGo = new GameObject("OrbitalUpdraftEmbers");
            updraftGo.transform.SetParent(transform, false);
            updraftGo.transform.position = groundPos + Vector3.up * 0.35f;
            updraftEmbers = updraftGo.AddComponent<ParticleSystem>();
            updraftEmbers.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var uMain = updraftEmbers.main;
            uMain.playOnAwake = false;
            uMain.loop = true;
            uMain.simulationSpace = ParticleSystemSimulationSpace.World;
            uMain.scalingMode = ParticleSystemScalingMode.Local;
            uMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            uMain.startLifetime = new ParticleSystem.MinMaxCurve(2.0f, 3.8f);
            uMain.startSpeed = new ParticleSystem.MinMaxCurve(3.8f, 8.2f);
            uMain.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.56f);
            uMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            uMain.gravityModifier = -0.18f;
            uMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.86f, 0.44f, 1f),
                new Color(1.0f, 0.34f, 0.06f, 1f));
            uMain.maxParticles = 340;

            var uEmit = updraftEmbers.emission;
            uEmit.rateOverTime = 0f;

            // Emit from a compact core cone and push radially outward past the 3m beam cylinder so static wall collision catches every wall along the path.
            var uShape = updraftEmbers.shape;
            uShape.shapeType = ParticleSystemShapeType.Cone;
            uShape.radius = 0.85f;
            uShape.angle = 62f;
            uShape.rotation = new Vector3(-90f, 0f, 0f);

            var uVel = updraftEmbers.velocityOverLifetime;
            uVel.enabled = true;
            uVel.orbitalY = 2.4f;
            uVel.radial = 2.6f;

            var uLimit = updraftEmbers.limitVelocityOverLifetime;
            uLimit.enabled = true;
            uLimit.limit = 5.2f;
            uLimit.dampen = 0.06f;

            var uColOverLife = updraftEmbers.colorOverLifetime;
            uColOverLife.enabled = true;
            var emberGrad = new Gradient();
            emberGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.0f, 0.92f, 0.65f), 0.0f),
                    new GradientColorKey(new Color(1.0f, 0.50f, 0.10f), 0.32f),
                    new GradientColorKey(new Color(0.85f, 0.14f, 0.02f), 0.75f),
                    new GradientColorKey(new Color(0.40f, 0.04f, 0.01f), 1.0f)
                },
                new[]
                {
                    new GradientAlphaKey(0.0f, 0.0f),
                    new GradientAlphaKey(1.0f, 0.12f),
                    new GradientAlphaKey(0.85f, 0.68f),
                    new GradientAlphaKey(0.0f, 1.0f)
                });
            uColOverLife.color = new ParticleSystem.MinMaxGradient(emberGrad);

            var uSizeOverLife = updraftEmbers.sizeOverLifetime;
            uSizeOverLife.enabled = true;
            uSizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.25f),
                new Keyframe(0.14f, 1.0f),
                new Keyframe(0.72f, 0.75f),
                new Keyframe(1f, 0.0f)));

            var uRot = updraftEmbers.rotationOverLifetime;
            uRot.enabled = true;
            uRot.z = new ParticleSystem.MinMaxCurve(-3.5f, 3.5f);

            var uNoise = updraftEmbers.noise;
            uNoise.enabled = true;
            uNoise.strength = 2.4f;
            uNoise.frequency = 0.55f;
            uNoise.scrollSpeed = 0.85f;
            uNoise.quality = ParticleSystemNoiseQuality.Medium;

            ConfigureStaticWallCollision(updraftEmbers, bounce: 0.22f, dampen: 0.35f, lifetimeLoss: 0.10f, radiusScale: 0.65f);

            var uExt = updraftEmbers.externalForces;
            uExt.enabled = false;
            var uRend = updraftGo.GetComponent<ParticleSystemRenderer>();
            uRend.sharedMaterial = emberMat;
            uRend.renderMode = ParticleSystemRenderMode.Billboard;
            uRend.shadowCastingMode = ShadowCastingMode.Off;
            uRend.receiveShadows = false;

            // 3. Crackling cyan-white ionization starburst glints tying visually into the beam's lightning & freeze effect.
            var ionGo = new GameObject("OrbitalIonSparks");
            ionGo.transform.SetParent(transform, false);
            ionGo.transform.position = groundPos + Vector3.up * 0.6f;
            ionCracklingSparks = ionGo.AddComponent<ParticleSystem>();
            ionCracklingSparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var iMain = ionCracklingSparks.main;
            iMain.playOnAwake = false;
            iMain.loop = true;
            iMain.simulationSpace = ParticleSystemSimulationSpace.World;
            iMain.scalingMode = ParticleSystemScalingMode.Local;
            iMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            iMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
            iMain.startSpeed = new ParticleSystem.MinMaxCurve(8.5f, 18.5f);
            iMain.startSize = new ParticleSystem.MinMaxCurve(0.42f, 0.96f);
            iMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            iMain.gravityModifier = 0.12f;
            iMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.90f, 0.99f, 1.0f, 1f),
                new Color(0.24f, 0.86f, 1.0f, 1f));
            iMain.maxParticles = 200;

            var iEmit = ionCracklingSparks.emission;
            iEmit.rateOverTime = 0f;

            var iShape = ionCracklingSparks.shape;
            iShape.shapeType = ParticleSystemShapeType.Cone;
            iShape.radius = 0.65f;
            iShape.angle = 78f;
            iShape.rotation = new Vector3(-90f, 0f, 0f);

            var iLimit = ionCracklingSparks.limitVelocityOverLifetime;
            iLimit.enabled = true;
            iLimit.limit = 3.5f;
            iLimit.dampen = 0.10f;

            var iColOverLife = ionCracklingSparks.colorOverLifetime;
            iColOverLife.enabled = true;
            var ionGrad = new Gradient();
            ionGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.95f, 1.0f, 1.0f), 0.0f),
                    new GradientColorKey(new Color(0.28f, 0.90f, 1.0f), 0.45f),
                    new GradientColorKey(new Color(0.10f, 0.45f, 0.95f), 1.0f)
                },
                new[]
                {
                    new GradientAlphaKey(1.0f, 0.0f),
                    new GradientAlphaKey(0.9f, 0.40f),
                    new GradientAlphaKey(0.0f, 1.0f)
                });
            iColOverLife.color = new ParticleSystem.MinMaxGradient(ionGrad);

            var iSizeOverLife = ionCracklingSparks.sizeOverLifetime;
            iSizeOverLife.enabled = true;
            iSizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.65f),
                new Keyframe(0.12f, 1.15f),
                new Keyframe(1f, 0.0f)));

            var iRot = ionCracklingSparks.rotationOverLifetime;
            iRot.enabled = true;
            iRot.z = new ParticleSystem.MinMaxCurve(-5f, 5f);

            var iNoise = ionCracklingSparks.noise;
            iNoise.enabled = true;
            iNoise.strength = 2.6f;
            iNoise.frequency = 2.1f;
            iNoise.scrollSpeed = 3.2f;
            iNoise.quality = ParticleSystemNoiseQuality.Medium;

            var iTrails = ionCracklingSparks.trails;
            iTrails.enabled = true;
            iTrails.ratio = 0.35f;
            iTrails.lifetime = 0.09f;
            iTrails.minVertexDistance = 0.14f;
            iTrails.worldSpace = true;
            iTrails.dieWithParticles = true;
            iTrails.inheritParticleColor = true;
            iTrails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.22f),
                new Keyframe(1f, 0.0f)));
            var ionTrailFade = new Gradient();
            ionTrailFade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.2f, 0.85f, 1f), 1f) },
                new[] { new GradientAlphaKey(0.75f, 0f), new GradientAlphaKey(0f, 1f) });
            iTrails.colorOverTrail = new ParticleSystem.MinMaxGradient(ionTrailFade);

            ConfigureStaticWallCollision(ionCracklingSparks, bounce: 0.65f, dampen: 0.15f, lifetimeLoss: 0.25f, radiusScale: 0.6f);

            var iExt = ionCracklingSparks.externalForces;
            iExt.enabled = false;
            var iRend = ionGo.GetComponent<ParticleSystemRenderer>();
            iRend.sharedMaterial = ionMat;
            iRend.trailMaterial = trailMat;
            iRend.renderMode = ParticleSystemRenderMode.Billboard;
            iRend.shadowCastingMode = ShadowCastingMode.Off;
            iRend.receiveShadows = false;
        }

        private void UpdateOrbitalChaosVisuals(float dt, float widthScale, float slamExtend, bool isCollapsing)
        {
            float power = Mathf.Clamp01(widthScale);
            if (power <= 0.01f)
            {
                SetAllProceduralLinesEnabled(false);
                if (updraftEmbers != null && updraftEmbers.isPlaying)
                {
                    updraftEmbers.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
                if (ionCracklingSparks != null && ionCracklingSparks.isPlaying)
                {
                    ionCracklingSparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
                return;
            }

            Vector3 groundPos = GetGroundWorldPos();
            Vector3 skyTopPos = groundPos + Vector3.up * ColumnHeightMeters;
            Vector3 activeBottomPos = Vector3.Lerp(skyTopPos, groundPos, slamExtend);

            if (!impactBurstFired && slamExtend >= 0.96f)
            {
                impactBurstFired = true;
                if (groundImpactBurst != null)
                {
                    groundImpactBurst.transform.position = groundPos + Vector3.up * 0.45f;
                    groundImpactBurst.Emit(115);
                }
                if (ionCracklingSparks != null)
                {
                    ionCracklingSparks.transform.position = groundPos + Vector3.up * 0.6f;
                    ionCracklingSparks.Emit(42);
                }
            }

            if (updraftEmbers != null)
            {
                updraftEmbers.transform.position = groundPos + Vector3.up * 0.35f;
                var uEmit = updraftEmbers.emission;
                if (!isCollapsing && slamExtend >= 0.92f)
                {
                    uEmit.rateOverTime = 85f * power;
                    if (!updraftEmbers.isPlaying) updraftEmbers.Play(true);
                }
                else
                {
                    uEmit.rateOverTime = 0f;
                }
            }

            if (ionCracklingSparks != null)
            {
                ionCracklingSparks.transform.position = groundPos + Vector3.up * 0.6f;
                var iEmit = ionCracklingSparks.emission;
                if (!isCollapsing && slamExtend >= 0.92f)
                {
                    iEmit.rateOverTime = 42f * power;
                    if (!ionCracklingSparks.isPlaying) ionCracklingSparks.Play(true);
                }
                else
                {
                    iEmit.rateOverTime = 0f;
                }
            }

            float sputter = isCollapsing ? (0.68f + 0.32f * Mathf.Sin(Time.time * 42f)) : 1f;
            float effectiveAlpha = power * sputter;
            if (plasmaMaterial != null) plasmaMaterial.SetFloat(AlphaId, 0.92f * effectiveAlpha);
            if (ionArcMaterial != null) ionArcMaterial.SetFloat(AlphaId, 0.96f * effectiveAlpha);
            if (wildMaterial != null) wildMaterial.SetFloat(AlphaId, 0.85f * effectiveAlpha);

            spiralPhase += 6.2f * dt;
            float time = Time.time;

            // 1. 3 Massive Helical Chaotic Molten Plasma Strands wrapping and whipping down the column!
            for (int s = 0; s < PlasmaStrandCount; s++)
            {
                LineRenderer lr = plasmaStrands[s];
                Vector3[] pts = plasmaPoints[s];
                float baseAngle = spiralPhase + s * (Mathf.PI * 2f / PlasmaStrandCount);

                lr.startWidth = 1.05f * power;
                lr.endWidth = 2.05f * power;

                for (int i = 0; i < PlasmaSegments; i++)
                {
                    float frac = (float)i / (PlasmaSegments - 1); // 0 = sky, 1 = ground
                    Vector3 center = Vector3.Lerp(skyTopPos, activeBottomPos, frac);

                    // Flare wider right at ground impact, narrow near sky; add chaotic Ghostbusters whip!
                    float groundFlare = Mathf.Pow(frac, 4.5f) * 3.4f;
                    float baseRadius = (2.1f + groundFlare + Mathf.Sin(frac * 12f - spiralPhase * 1.4f + s) * 0.85f) * power;
                    float angle = baseAngle - frac * (Mathf.PI * 7.0f) + Mathf.Sin(frac * 16f - time * 9f + s * 2.1f) * 0.45f;

                    float whipX = Mathf.Sin(frac * 18f - time * 15f + s * 1.7f) * 0.75f * power;
                    float whipZ = Mathf.Cos(frac * 15f - time * 13f + s * 2.9f) * 0.75f * power;

                    pts[i] = center + new Vector3(Mathf.Cos(angle) * baseRadius + whipX, 0f, Mathf.Sin(angle) * baseRadius + whipZ);
                }

                lr.SetPositions(pts);
                lr.enabled = true;
            }

            // 2. Jagged Ionization Lightning Bolts (column + crater ground discharge tendrils) re-jittered rapidly.
            if (Time.time >= nextArcRefreshTime)
            {
                nextArcRefreshTime = Time.time + ArcRejitterInterval;

                for (int a = 0; a < ColumnArcCount; a++)
                {
                    LineRenderer lr = columnArcs[a];
                    Vector3[] pts = columnArcPoints[a];
                    float startAngle = Random.Range(0f, Mathf.PI * 2f);
                    lr.startWidth = 0.42f * power;
                    lr.endWidth = 0.75f * power;

                    for (int i = 0; i < ColumnArcSegments; i++)
                    {
                        float frac = (float)i / (ColumnArcSegments - 1);
                        Vector3 center = Vector3.Lerp(skyTopPos, activeBottomPos, frac);
                        float angle = startAngle - frac * 9.5f + Random.Range(-0.45f, 0.45f);
                        float rad = Random.Range(2.4f, 5.4f) * power + Mathf.Pow(frac, 4f) * 2.5f;
                        pts[i] = center + new Vector3(Mathf.Cos(angle) * rad, 0f, Mathf.Sin(angle) * rad);
                    }
                    lr.SetPositions(pts);
                    lr.enabled = true;
                }

                bool showGroundArcs = slamExtend >= 0.94f;
                for (int g = 0; g < GroundArcCount; g++)
                {
                    LineRenderer lr = groundArcs[g];
                    if (!showGroundArcs)
                    {
                        lr.enabled = false;
                        continue;
                    }

                    Vector3[] pts = groundArcPoints[g];
                    float dirAngle = (g * (Mathf.PI * 2f / GroundArcCount)) + Random.Range(-0.55f, 0.55f);
                    Vector3 dir = new Vector3(Mathf.Cos(dirAngle), 0f, Mathf.Sin(dirAngle));
                    Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
                    float reach = Random.Range(7.5f, 15.5f) * power;
                    float startY = Random.Range(1.2f, 4.5f);

                    lr.startWidth = 0.65f * power;
                    lr.endWidth = 0.14f * power;

                    for (int i = 0; i < GroundArcSegments; i++)
                    {
                        float frac = (float)i / (GroundArcSegments - 1);
                        float y = Mathf.Lerp(startY, 0.18f, Mathf.Pow(frac, 0.7f)) + Mathf.Sin(frac * Mathf.PI) * Random.Range(0.2f, 1.4f);
                        float side = Mathf.Sin(frac * Mathf.PI) * Random.Range(-1.8f, 1.8f);
                        pts[i] = groundPos + dir * (frac * reach) + perp * side + Vector3.up * y;
                    }
                    lr.SetPositions(pts);
                    lr.enabled = true;
                }
            }

            // 3. 2 Colossal Wild Outer Stray Whip Filaments peeling far outside the orbital column.
            if (Time.time >= nextWildRefreshTime)
            {
                nextWildRefreshTime = Time.time + WildRefreshInterval;
                RefreshWildStrayParams();
            }

            for (int w = 0; w < WildStrayCount; w++)
            {
                LineRenderer lr = wildStrays[w];
                Vector3[] pts = wildStrayPoints[w];
                float ang = wildAngles[w] + time * (w == 0 ? 1.8f : -2.2f);
                Vector3 bowDir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 perp = new Vector3(-bowDir.z, 0f, bowDir.x);
                float maxBow = wildRadii[w] * power;

                lr.startWidth = 0.50f * power;
                lr.endWidth = 0.22f * power;

                for (int i = 0; i < WildStraySegments; i++)
                {
                    float localT = (float)i / (WildStraySegments - 1);
                    float colFrac = Mathf.Lerp(wildStartFracs[w], wildEndFracs[w], localT);
                    Vector3 center = Vector3.Lerp(skyTopPos, activeBottomPos, colFrac);

                    float env = Mathf.Sin(localT * Mathf.PI);
                    float chaos = Mathf.Sin(localT * 14f - time * 18f + w * 2.3f) * 1.45f;
                    pts[i] = center + bowDir * (2.2f * power + maxBow * env) + perp * (chaos * env);
                }

                lr.SetPositions(pts);
                lr.enabled = true;
            }
        }

        private void RefreshWildStrayParams()
        {
            for (int i = 0; i < WildStrayCount; i++)
            {
                wildStartFracs[i] = Random.Range(0.18f, 0.52f);
                wildEndFracs[i] = Random.Range(0.76f, 0.99f);
                wildAngles[i] = Random.Range(0f, Mathf.PI * 2f);
                wildRadii[i] = Random.Range(4.5f, 9.5f);
            }
        }

        private void SetAllProceduralLinesEnabled(bool enabled)
        {
            if (plasmaStrands != null)
                for (int i = 0; i < plasmaStrands.Length; i++) if (plasmaStrands[i] != null) plasmaStrands[i].enabled = enabled;
            if (columnArcs != null)
                for (int i = 0; i < columnArcs.Length; i++) if (columnArcs[i] != null) columnArcs[i].enabled = enabled;
            if (groundArcs != null)
                for (int i = 0; i < groundArcs.Length; i++) if (groundArcs[i] != null) groundArcs[i].enabled = enabled;
            if (wildStrays != null)
                for (int i = 0; i < wildStrays.Length; i++) if (wildStrays[i] != null) wildStrays[i].enabled = enabled;
        }

        private void SetBeamWidth(float width)
        {
            if (beamRenderer == null) return;
            beamRenderer.GetPropertyBlock(beamMpb);
            beamMpb.SetFloat(StrikeWidthScaleId, width);
            beamRenderer.SetPropertyBlock(beamMpb);
        }

        private void SetShockwaveProgress(float progress)
        {
            if (shockwaveRenderer == null) return;
            shockwaveRenderer.GetPropertyBlock(shockwaveMpb);
            shockwaveMpb.SetFloat(ProgressId, progress);
            shockwaveRenderer.SetPropertyBlock(shockwaveMpb);
        }

        private void SetCraterCooldown(float coolDown)
        {
            if (craterRenderer == null) return;
            craterRenderer.GetPropertyBlock(craterMpb);
            craterMpb.SetFloat(CoolDownId, coolDown);
            craterRenderer.SetPropertyBlock(craterMpb);
        }

        private void TriggerCameraShake()
        {
            Camera cam = CameraMovement.Instance != null ? CameraMovement.Instance.GetComponent<Camera>() : Camera.main;
            if (cam == null) return;

            targetCameraTransform = cam.transform;
            Vector3 playerPos = targetCameraTransform.position;
            Vector3 impactPos = GetGroundWorldPos();
            float dist = Vector3.Distance(playerPos, impactPos);

            if (dist < maxShakeDistance)
            {
                float falloff = 1f - (dist / maxShakeDistance);
                currentShakeStrength = shakeAmplitude * falloff;
                shakeRemainingDuration = 0.7f;
            }
        }
    }
}
