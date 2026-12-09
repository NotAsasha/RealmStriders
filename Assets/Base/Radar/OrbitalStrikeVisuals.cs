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
        private const string ParticleShaderResource = "CaptureParticles";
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
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("Renderers")]
        [SerializeField] private MeshRenderer beamRenderer;
        [SerializeField] private MeshRenderer shockwaveRenderer;
        [SerializeField] private MeshRenderer craterRenderer;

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
        private Material emberMaterial;
        private ParticleSystem groundImpactBurst;
        private ParticleSystem updraftEmbers;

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
            if (emberMaterial != null) { Destroy(emberMaterial); emberMaterial = null; }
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
            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource)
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

            emberMaterial = new Material(particleShader)
            {
                name = "OrbitalEmberParticleMat",
                hideFlags = HideFlags.DontSave
            };
            emberMaterial.SetColor(BaseColorId, new Color(1.0f, 0.72f, 0.30f, 1f));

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

        private void BuildOrbitalParticleSystems()
        {
            Vector3 groundPos = GetGroundWorldPos();

            // 1. Explosive fiery + ion plasma spark shower on touchdown!
            var burstGo = new GameObject("OrbitalImpactBurst");
            burstGo.transform.SetParent(transform, false);
            burstGo.transform.position = groundPos + Vector3.up * 0.4f;
            groundImpactBurst = burstGo.AddComponent<ParticleSystem>();
            groundImpactBurst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var bMain = groundImpactBurst.main;
            bMain.playOnAwake = false;
            bMain.loop = false;
            bMain.simulationSpace = ParticleSystemSimulationSpace.World;
            bMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.15f);
            bMain.startSpeed = new ParticleSystem.MinMaxCurve(12f, 34f);
            bMain.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.55f);
            bMain.gravityModifier = 1.1f;
            bMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.55f, 0.12f, 1f),
                new Color(0.32f, 0.92f, 1.0f, 1f));
            bMain.maxParticles = 120;
            var bEmit = groundImpactBurst.emission;
            bEmit.rateOverTime = 0f;
            var bShape = groundImpactBurst.shape;
            bShape.shapeType = ParticleSystemShapeType.Hemisphere;
            bShape.radius = 2.6f;
            var bExt = groundImpactBurst.externalForces;
            bExt.enabled = false;
            var bRend = burstGo.GetComponent<ParticleSystemRenderer>();
            bRend.sharedMaterial = emberMaterial;
            bRend.renderMode = ParticleSystemRenderMode.Stretch;
            bRend.lengthScale = 2.4f;
            bRend.velocityScale = 0.06f;
            bRend.shadowCastingMode = ShadowCastingMode.Off;
            bRend.receiveShadows = false;

            // 2. Continuous swirling volcanic/ion updraft embers roaring up out of the blast crater.
            var updraftGo = new GameObject("OrbitalUpdraftEmbers");
            updraftGo.transform.SetParent(transform, false);
            updraftGo.transform.position = groundPos + Vector3.up * 0.3f;
            updraftEmbers = updraftGo.AddComponent<ParticleSystem>();
            updraftEmbers.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var uMain = updraftEmbers.main;
            uMain.playOnAwake = false;
            uMain.loop = true;
            uMain.simulationSpace = ParticleSystemSimulationSpace.World;
            uMain.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.4f);
            uMain.startSpeed = new ParticleSystem.MinMaxCurve(6f, 16f);
            uMain.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.36f);
            uMain.gravityModifier = -0.85f;
            uMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.48f, 0.10f, 0.95f),
                new Color(0.28f, 0.90f, 1.0f, 0.92f));
            uMain.maxParticles = 140;
            var uEmit = updraftEmbers.emission;
            uEmit.rateOverTime = 0f;
            var uShape = updraftEmbers.shape;
            uShape.shapeType = ParticleSystemShapeType.Circle;
            uShape.radius = 5.5f;
            uShape.rotation = new Vector3(-90f, 0f, 0f);
            var uVel = updraftEmbers.velocityOverLifetime;
            uVel.enabled = true;
            uVel.orbitalY = 3.2f;
            uVel.radial = -0.6f;
            var uExt = updraftEmbers.externalForces;
            uExt.enabled = false;
            var uRend = updraftGo.GetComponent<ParticleSystemRenderer>();
            uRend.sharedMaterial = emberMaterial;
            uRend.renderMode = ParticleSystemRenderMode.Stretch;
            uRend.lengthScale = 2.0f;
            uRend.velocityScale = 0.05f;
            uRend.shadowCastingMode = ShadowCastingMode.Off;
            uRend.receiveShadows = false;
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
                    groundImpactBurst.transform.position = groundPos + Vector3.up * 0.4f;
                    groundImpactBurst.Emit(70);
                }
            }

            if (updraftEmbers != null)
            {
                updraftEmbers.transform.position = groundPos + Vector3.up * 0.3f;
                var uEmit = updraftEmbers.emission;
                if (!isCollapsing && slamExtend >= 0.92f)
                {
                    uEmit.rateOverTime = 42f * power;
                    if (!updraftEmbers.isPlaying) updraftEmbers.Play(true);
                }
                else
                {
                    uEmit.rateOverTime = 0f;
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
