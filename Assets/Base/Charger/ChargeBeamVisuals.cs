using Player.Movement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Base.Charger
{
    /// <summary>
    /// High-voltage energy transfer beam presentation shared by the base Charger and PortableCharger:
    /// - Runs at execution order 120 (strictly after PlayerHeadSync at 100 and PortableCharger at 110)
    ///   so beams connect pixel-accurately between live emitter orbs and held or dropped items.
    /// - Smooth ignition launch & power-down fade, coaxial volumetric mint-cyan plasma conduit,
    ///   crackling electric wrap arcs, occasional wild discharge filament, contact lights/sparks,
    ///   smoothly faded device loop audio, lock-on connect cue, and closest-point spatial beam hum.
    /// </summary>
    [DefaultExecutionOrder(120)]
    [DisallowMultipleComponent]
    public sealed class ChargeBeamVisuals : MonoBehaviour
    {
        private const string BeamShaderResource = "BeamEffect";
        private const string BeamShaderFallbackName = "ProjectPortal/Beam Effect";
        private const string ParticleShaderResource = "CaptureParticles";
        private const string ParticleShaderFallbackName = "ProjectPortal/Capture Particles";
        private const string DefaultSpriteShaderName = "Sprites/Default";

        private const int PointCount = 22;
        private const int StrayPointCount = 14;

        private const float BaseInnerStartWidth = 0.038f;
        private const float BaseInnerEndWidth = 0.056f;
        private const float BaseJacketStartWidth = 0.115f;
        private const float BaseJacketEndWidth = 0.195f;
        private const float BaseArcStartWidth = 0.024f;
        private const float BaseArcEndWidth = 0.036f;
        private const float BaseStrayStartWidth = 0.018f;
        private const float BaseStrayEndWidth = 0.010f;

        private const float TurnOnExtendDuration = 0.16f;
        private const float TurnOnPowerDuration = 0.20f;
        private const float TurnOffFadeDuration = 0.24f;
        private const float ElectricRejitterInterval = 0.042f;
        private const float WildStrayRefreshInterval = 0.095f;
        private const float ChargeSparkInterval = 0.065f;

        private static readonly Color MintCoreColor = new Color(0.18f, 0.96f, 0.84f, 1f);
        private static readonly Color CyanJacketColor = new Color(0.06f, 0.72f, 0.96f, 1f);
        private static readonly Color HotCenterColor = new Color(0.90f, 1.0f, 0.98f, 1f);
        private static readonly Color ElectricWrapColor = new Color(0.24f, 0.82f, 1.0f, 1f);
        private static readonly Color SparkMintColor = new Color(0.32f, 1.0f, 0.90f, 1f);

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

        [Header("Beam Scale")]
        [SerializeField, Min(0.1f)] private float beamScale = 1f;

        [Header("Audio")]
        [SerializeField] private AudioSource deviceLoopSource;
        [SerializeField] private AudioSource beamAudioSource;
        [SerializeField] private AudioClip beamHumClip;
        [SerializeField, Range(0f, 1f)] private float beamHumVolume = 0.11f;
        [SerializeField] private float beamHumPitch = 1.16f;
        [SerializeField] private AudioClip connectSound;
        [SerializeField, Range(0f, 1f)] private float connectSoundVolume = 0.42f;

        private LineRenderer innerCoreBeam;
        private LineRenderer outerPlasmaJacket;
        private LineRenderer arcStrandA;
        private LineRenderer arcStrandB;
        private LineRenderer wildStrayArc;
        private Light originLight;
        private Light targetLight;
        private ParticleSystem chargeSparks;

        private Material coreMaterial;
        private Material jacketMaterial;
        private Material arcMaterial;
        private Material sparkMaterial;

        private Vector3[] corePositions;
        private Vector3[] arcAPositions;
        private Vector3[] arcBPositions;
        private Vector3[] wildPositions;
        private float[] arcAJitterX;
        private float[] arcAJitterY;
        private float[] arcBJitterX;
        private float[] arcBJitterY;
        private float[] wildJitterX;
        private float[] wildJitterY;

        private float wildStartFrac = 0.15f;
        private float wildEndFrac = 0.85f;
        private Vector2 wildBowDir = new Vector2(1f, 0.35f);

        private bool isInitialized;
        private bool stateIsCharging;
        private bool wasCharging;
        private Transform stateOriginTransform;
        private Transform stateTargetTransform;
        private Transform lastConnectedTarget;

        private Vector3 lastOriginPos;
        private Vector3 lastTargetPos;
        private Vector3 smoothedMidpoint;
        private bool hasSmoothedMidpoint;

        private float beamPower;
        private float beamExtend;
        private float ignitionFlare;
        private float wavePhase;
        private float nextJitterTime;
        private float nextWildRefreshTime;
        private float nextSparkTime;
        private float deviceLoopBaseVolume = 1f;
        private bool cachedDeviceVolume;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void LateUpdate()
        {
            if (!isInitialized) return;

            float dt = Time.deltaTime;
            bool hasValidTargets = stateIsCharging && stateTargetTransform != null;

            if (hasValidTargets && (!wasCharging || stateTargetTransform != lastConnectedTarget))
            {
                // Fresh latch onto an item: launch arc smoothly + play subtle connect spark cue.
                if (!wasCharging)
                {
                    beamExtend = Mathf.Min(beamExtend, 0.08f);
                }
                ignitionFlare = 1f;
                lastConnectedTarget = stateTargetTransform;
                PlayConnectAudio();

                if (chargeSparks != null)
                {
                    chargeSparks.transform.position = stateTargetTransform.position;
                    chargeSparks.Emit(12);
                }
            }
            wasCharging = hasValidTargets;
            if (!hasValidTargets) lastConnectedTarget = null;

            if (ignitionFlare > 0f)
            {
                ignitionFlare = Mathf.Max(0f, ignitionFlare - dt * 4.8f);
            }

            if (hasValidTargets)
            {
                beamPower = Mathf.MoveTowards(beamPower, 1f, dt / TurnOnPowerDuration);
                beamExtend = Mathf.MoveTowards(beamExtend, 1f, dt / TurnOnExtendDuration);
            }
            else
            {
                beamPower = Mathf.MoveTowards(beamPower, 0f, dt / TurnOffFadeDuration);
                if (beamPower < 0.45f)
                {
                    beamExtend = Mathf.MoveTowards(beamExtend, 0.12f, dt * 2.5f);
                }
            }

            if (beamPower <= 0.004f)
            {
                DisableAllVisuals();
                StopAudio();
                beamPower = 0f;
                beamExtend = 0f;
                hasSmoothedMidpoint = false;
                return;
            }

            UpdateChargingBeam(dt, hasValidTargets);
        }

        private void OnDisable()
        {
            ForceStopImmediate();
        }

        private void OnDestroy()
        {
            if (coreMaterial != null) { Destroy(coreMaterial); coreMaterial = null; }
            if (jacketMaterial != null) { Destroy(jacketMaterial); jacketMaterial = null; }
            if (arcMaterial != null) { Destroy(arcMaterial); arcMaterial = null; }
            if (sparkMaterial != null) { Destroy(sparkMaterial); sparkMaterial = null; }
        }

        public void SetDeviceLoopSource(AudioSource source)
        {
            if (source == null) return;
            deviceLoopSource = source;
            if (!cachedDeviceVolume)
            {
                deviceLoopBaseVolume = source.volume > 0.01f ? source.volume : 1f;
                cachedDeviceVolume = true;
            }
        }

        public void SetBeamScale(float scale)
        {
            beamScale = Mathf.Max(0.1f, scale);
        }

        public void SetChargingState(bool isCharging, Transform originTransform, Transform targetTransform)
        {
            EnsureInitialized();
            stateIsCharging = isCharging;
            stateOriginTransform = originTransform != null ? originTransform : transform;
            stateTargetTransform = isCharging ? targetTransform : null;
        }

        public void ForceStopImmediate()
        {
            stateIsCharging = false;
            wasCharging = false;
            stateTargetTransform = null;
            lastConnectedTarget = null;
            beamPower = 0f;
            beamExtend = 0f;
            ignitionFlare = 0f;
            hasSmoothedMidpoint = false;

            DisableAllVisuals();
            StopAudio();

            if (chargeSparks != null)
            {
                chargeSparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void EnsureInitialized()
        {
            if (isInitialized) return;
            isInitialized = true;

            if (deviceLoopSource != null && !cachedDeviceVolume)
            {
                deviceLoopBaseVolume = deviceLoopSource.volume > 0.01f ? deviceLoopSource.volume : 1f;
                cachedDeviceVolume = true;
            }

            corePositions = new Vector3[PointCount];
            arcAPositions = new Vector3[PointCount];
            arcBPositions = new Vector3[PointCount];
            wildPositions = new Vector3[StrayPointCount];

            arcAJitterX = new float[PointCount];
            arcAJitterY = new float[PointCount];
            arcBJitterX = new float[PointCount];
            arcBJitterY = new float[PointCount];
            wildJitterX = new float[StrayPointCount];
            wildJitterY = new float[StrayPointCount];

            RefreshJitterSamples();
            RefreshWildStrayParams();
            CreateMaterials();

            innerCoreBeam = CreateLineRenderer("ChargeCoreBeam", coreMaterial, PointCount, BaseInnerStartWidth, BaseInnerEndWidth);
            outerPlasmaJacket = CreateLineRenderer("ChargeOuterJacket", jacketMaterial, PointCount, BaseJacketStartWidth, BaseJacketEndWidth);
            arcStrandA = CreateLineRenderer("ChargeElectricArcA", arcMaterial, PointCount, BaseArcStartWidth, BaseArcEndWidth);
            arcStrandB = CreateLineRenderer("ChargeElectricArcB", arcMaterial, PointCount, BaseArcStartWidth * 0.8f, BaseArcEndWidth * 0.8f);
            wildStrayArc = CreateLineRenderer("ChargeWildArc", arcMaterial, StrayPointCount, BaseStrayStartWidth, BaseStrayEndWidth);

            originLight = CreatePointLight("ChargeOriginLight", 2.6f * beamScale);
            targetLight = CreatePointLight("ChargeTargetLight", 3.4f * beamScale);
            chargeSparks = CreateSparkSystem();
        }

        private void CreateMaterials()
        {
            Shader beamShader = Resources.Load<Shader>(BeamShaderResource)
                ?? Shader.Find(BeamShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);

            coreMaterial = new Material(beamShader)
            {
                name = "ChargeBeamCoreMat",
                hideFlags = HideFlags.DontSave
            };
            coreMaterial.SetColor(MainColorId, MintCoreColor * 1.55f);
            coreMaterial.SetColor(CoreColorId, HotCenterColor * 1.75f);
            coreMaterial.SetFloat(CoreWidthId, 0.30f);
            coreMaterial.SetFloat(ScrollSpeedId, 10.5f);
            coreMaterial.SetFloat(NoiseScaleId, 9.0f);
            coreMaterial.SetFloat(ElectricModeId, 0.25f);
            coreMaterial.SetFloat(PulseIntensityId, 1.15f);
            coreMaterial.SetFloat(StabilityId, 0.92f);
            coreMaterial.SetFloat(AlphaId, 1f);

            jacketMaterial = new Material(beamShader)
            {
                name = "ChargeBeamJacketMat",
                hideFlags = HideFlags.DontSave
            };
            jacketMaterial.SetColor(MainColorId, CyanJacketColor * 1.25f);
            jacketMaterial.SetColor(CoreColorId, MintCoreColor * 0.95f);
            jacketMaterial.SetFloat(CoreWidthId, 0.12f);
            jacketMaterial.SetFloat(ScrollSpeedId, 7.0f);
            jacketMaterial.SetFloat(NoiseScaleId, 6.5f);
            jacketMaterial.SetFloat(ElectricModeId, 0.0f);
            jacketMaterial.SetFloat(PulseIntensityId, 0.85f);
            jacketMaterial.SetFloat(StabilityId, 0.9f);
            jacketMaterial.SetFloat(AlphaId, 0.55f);

            arcMaterial = new Material(beamShader)
            {
                name = "ChargeBeamElectricArcMat",
                hideFlags = HideFlags.DontSave
            };
            arcMaterial.SetColor(MainColorId, ElectricWrapColor * 1.6f);
            arcMaterial.SetColor(CoreColorId, HotCenterColor * 1.65f);
            arcMaterial.SetFloat(CoreWidthId, 0.15f);
            arcMaterial.SetFloat(ScrollSpeedId, 15.0f);
            arcMaterial.SetFloat(NoiseScaleId, 15.0f);
            arcMaterial.SetFloat(ElectricModeId, 1.0f);
            arcMaterial.SetFloat(PulseIntensityId, 1.1f);
            arcMaterial.SetFloat(StabilityId, 1f);
            arcMaterial.SetFloat(AlphaId, 0.92f);

            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource)
                ?? Shader.Find(ParticleShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);

            sparkMaterial = new Material(particleShader)
            {
                name = "ChargeBeamSparkMat",
                hideFlags = HideFlags.DontSave
            };
            sparkMaterial.SetColor(BaseColorId, SparkMintColor);
        }

        private LineRenderer CreateLineRenderer(string childName, Material mat, int points, float startWidth, float endWidth)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            var line = child.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = mat;
            line.positionCount = points;
            line.startWidth = startWidth * beamScale;
            line.endWidth = endWidth * beamScale;
            line.startColor = Color.white;
            line.endColor = Color.white;
            line.numCapVertices = 3;
            line.numCornerVertices = 4;
            line.textureMode = LineTextureMode.Stretch;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            return line;
        }

        private Light CreatePointLight(string childName, float range)
        {
            var child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            var light = child.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.color = MintCoreColor;
            light.range = Mathf.Max(1.6f, range);
            light.intensity = 0f;
            light.enabled = false;
            return light;
        }

        private ParticleSystem CreateSparkSystem()
        {
            var child = new GameObject("ChargeContactSparks");
            child.transform.SetParent(transform, false);

            var ps = child.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.30f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 4.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.022f * beamScale, 0.055f * beamScale);
            main.startColor = Color.white;
            main.gravityModifier = 0.45f;
            main.maxParticles = 48;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f * beamScale;

            var ext = ps.externalForces;
            ext.enabled = false;

            var colorOverLife = ps.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(SparkMintColor, 0.45f), new GradientColorKey(ElectricWrapColor, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.45f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = sparkMaterial;
                rend.renderMode = ParticleSystemRenderMode.Stretch;
                rend.velocityScale = 0.035f;
                rend.lengthScale = 1.6f;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            return ps;
        }

        private void UpdateChargingBeam(float dt, bool hasValidTargets)
        {
            if (stateOriginTransform != null)
            {
                lastOriginPos = stateOriginTransform.position;
            }
            if (hasValidTargets && stateTargetTransform != null)
            {
                lastTargetPos = stateTargetTransform.position;
            }

            Vector3 origin = lastOriginPos;
            Vector3 fullTarget = lastTargetPos;
            float fullDist = Vector3.Distance(origin, fullTarget);

            // Gentle arched electric-conduit Bezier curve (lifts slightly upward or outward from the emitter).
            Vector3 upBow = Vector3.up * Mathf.Clamp(fullDist * 0.14f, 0.08f, 0.55f);
            Vector3 idealMid = Vector3.Lerp(origin, fullTarget, 0.46f) + upBow;

            if (!hasSmoothedMidpoint)
            {
                smoothedMidpoint = idealMid;
                hasSmoothedMidpoint = true;
            }
            else
            {
                float damp = 1f - Mathf.Exp(-14f * dt);
                smoothedMidpoint = Vector3.Lerp(smoothedMidpoint, idealMid, damp);
            }

            float easedExtend = 1f - Mathf.Pow(1f - Mathf.Clamp01(beamExtend), 3f);
            float easedPower = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(beamPower));
            float sputter = hasValidTargets ? 1f : (0.72f + 0.28f * Mathf.Sin(Time.time * 46f));
            float effectivePower = easedPower * sputter;

            Vector3 tipPos = EvaluateQuadraticBezier(origin, smoothedMidpoint, fullTarget, easedExtend);
            Vector3 activeMid = Vector3.Lerp(origin, smoothedMidpoint, easedExtend);

            Vector3 span = tipPos - origin;
            float dist = span.magnitude;
            Vector3 forward = dist > 0.001f ? span / dist : Vector3.forward;
            BuildOrthogonalBasis(forward, out Vector3 right, out Vector3 up);

            if (Time.time >= nextJitterTime)
            {
                nextJitterTime = Time.time + ElectricRejitterInterval;
                RefreshJitterSamples();
            }
            if (Time.time >= nextWildRefreshTime)
            {
                nextWildRefreshTime = Time.time + WildStrayRefreshInterval;
                RefreshWildStrayParams();
            }

            wavePhase += 14.5f * dt;
            float time = Time.time;

            float widthFactor = beamScale * Mathf.Lerp(0.20f, 1.0f, easedPower) * (1f + ignitionFlare * 0.28f);
            innerCoreBeam.startWidth = BaseInnerStartWidth * widthFactor;
            innerCoreBeam.endWidth = BaseInnerEndWidth * widthFactor;
            outerPlasmaJacket.startWidth = BaseJacketStartWidth * widthFactor;
            outerPlasmaJacket.endWidth = BaseJacketEndWidth * widthFactor;
            arcStrandA.startWidth = BaseArcStartWidth * widthFactor;
            arcStrandA.endWidth = BaseArcEndWidth * widthFactor;
            arcStrandB.startWidth = BaseArcStartWidth * 0.8f * widthFactor;
            arcStrandB.endWidth = BaseArcEndWidth * 0.8f * widthFactor;
            wildStrayArc.startWidth = BaseStrayStartWidth * widthFactor;
            wildStrayArc.endWidth = BaseStrayEndWidth * widthFactor;

            float hdrBoost = 1f + ignitionFlare * 0.5f;
            float secondaryPower = Mathf.Clamp01((easedExtend - 0.22f) / 0.78f) * effectivePower;
            UpdateMaterial(coreMaterial, MintCoreColor * (1.55f * hdrBoost), HotCenterColor * (1.75f * hdrBoost), effectivePower);
            UpdateMaterial(jacketMaterial, CyanJacketColor * (1.25f * hdrBoost), MintCoreColor * 0.95f, 0.56f * effectivePower);
            UpdateMaterial(arcMaterial, ElectricWrapColor * (1.6f * hdrBoost), HotCenterColor * 1.65f, 0.92f * secondaryPower);

            float lateralWaveAmp = Mathf.Clamp(dist * 0.085f, 0.05f, 0.34f) * beamScale * easedExtend;
            float arcWrapAmp = Mathf.Clamp(dist * 0.055f, 0.05f, 0.24f) * beamScale;

            for (int i = 0; i < PointCount; i++)
            {
                float t = (float)i / (PointCount - 1);
                Vector3 spine = EvaluateQuadraticBezier(origin, activeMid, tipPos, t);

                float env = Mathf.Sin(t * Mathf.PI);
                float swayX = Mathf.Sin(t * 8.5f - wavePhase) * 0.62f + Mathf.Cos(t * 16f - wavePhase * 1.5f) * 0.38f;
                float swayY = Mathf.Cos(t * 7.2f - wavePhase * 0.9f) * 0.60f + Mathf.Sin(t * 14f + time * 12f) * 0.40f;

                Vector3 corePt = spine + right * (swayX * lateralWaveAmp * env) + up * (swayY * lateralWaveAmp * 0.65f * env);
                corePositions[i] = corePt;

                float angleA = time * 14f + t * 15f;
                float angleB = -time * 12f + t * 12f + Mathf.PI;
                arcAPositions[i] = corePt + (right * (Mathf.Cos(angleA) * 0.6f + arcAJitterX[i]) + up * (Mathf.Sin(angleA) * 0.6f + arcAJitterY[i])) * (arcWrapAmp * env);
                arcBPositions[i] = corePt + (right * (Mathf.Cos(angleB) * 0.52f + arcBJitterX[i]) + up * (Mathf.Sin(angleB) * 0.52f + arcBJitterY[i])) * (arcWrapAmp * 0.9f * env);
            }

            BuildWildStrayPositions(dist, right, up);

            innerCoreBeam.SetPositions(corePositions);
            innerCoreBeam.enabled = true;
            outerPlasmaJacket.SetPositions(corePositions);
            outerPlasmaJacket.enabled = true;

            bool showSecondary = secondaryPower > 0.02f;
            if (showSecondary)
            {
                arcStrandA.SetPositions(arcAPositions);
                arcStrandA.enabled = true;
                arcStrandB.SetPositions(arcBPositions);
                arcStrandB.enabled = true;
                wildStrayArc.SetPositions(wildPositions);
                wildStrayArc.enabled = true;
            }
            else
            {
                arcStrandA.enabled = false;
                arcStrandB.enabled = false;
                wildStrayArc.enabled = false;
            }

            float flicker = 0.84f + 0.16f * Mathf.Sin(time * 48f);
            if (originLight != null)
            {
                originLight.transform.position = origin;
                originLight.intensity = (1.4f * effectivePower + ignitionFlare * 2.2f) * beamScale * flicker;
                originLight.enabled = originLight.intensity > 0.04f;
            }

            bool reachedTarget = hasValidTargets && easedExtend > 0.9f;
            if (targetLight != null)
            {
                targetLight.enabled = reachedTarget && effectivePower > 0.04f;
                if (targetLight.enabled)
                {
                    targetLight.transform.position = tipPos;
                    targetLight.intensity = 2.1f * beamScale * effectivePower * flicker;
                }
            }

            if (reachedTarget && chargeSparks != null && Time.time >= nextSparkTime)
            {
                nextSparkTime = Time.time + ChargeSparkInterval;
                chargeSparks.transform.position = tipPos;
                chargeSparks.Emit(3);
            }

            UpdateAudio(effectivePower);
        }

        private void BuildWildStrayPositions(float dist, Vector3 right, Vector3 up)
        {
            float bowAmp = Mathf.Clamp(dist * 0.12f, 0.10f, 0.44f) * beamScale;
            float jitterAmp = bowAmp * 0.36f;

            for (int i = 0; i < StrayPointCount; i++)
            {
                float localT = (float)i / (StrayPointCount - 1);
                float mainT = Mathf.Lerp(wildStartFrac, wildEndFrac, localT);
                Vector3 anchor = SampleCorePosition(mainT);
                float profile = Mathf.Sin(localT * Mathf.PI);
                wildPositions[i] = anchor
                    + right * ((wildBowDir.x * bowAmp + wildJitterX[i] * jitterAmp) * profile)
                    + up * ((wildBowDir.y * bowAmp + wildJitterY[i] * jitterAmp) * profile);
            }
        }

        private Vector3 SampleCorePosition(float t)
        {
            float f = Mathf.Clamp01(t) * (PointCount - 1);
            int idx = Mathf.FloorToInt(f);
            int next = Mathf.Min(idx + 1, PointCount - 1);
            return Vector3.Lerp(corePositions[idx], corePositions[next], f - idx);
        }

        private void UpdateAudio(float effectivePower)
        {
            float power = Mathf.Clamp01(effectivePower);

            // Smoothly fade the device's primary ChargerLoop sound.
            if (deviceLoopSource != null)
            {
                deviceLoopSource.volume = deviceLoopBaseVolume * power;
                if (!deviceLoopSource.isPlaying && power > 0.01f && deviceLoopSource.clip != null)
                {
                    deviceLoopSource.Play();
                }
                else if (deviceLoopSource.isPlaying && power <= 0.005f)
                {
                    deviceLoopSource.Stop();
                }
            }

            // Spatialized localized plasma hum gliding to the closest point along the charging beam.
            if (beamAudioSource == null) return;
            AudioClip clip = beamHumClip != null ? beamHumClip : beamAudioSource.clip;
            if (clip == null) return;

            Transform listener = CameraMovement.Instance != null
                ? CameraMovement.Instance.AudioListenerTransform
                : null;
            if (listener == null && Camera.main != null) listener = Camera.main.transform;

            beamAudioSource.transform.position = listener != null
                ? FindClosestPointOnBeam(listener.position)
                : corePositions[PointCount / 2];

            if (beamAudioSource.clip != clip) beamAudioSource.clip = clip;
            beamAudioSource.loop = true;
            beamAudioSource.volume = beamHumVolume * power;
            beamAudioSource.pitch = beamHumPitch;

            if (!beamAudioSource.isPlaying && beamAudioSource.volume > 0.001f)
            {
                beamAudioSource.Play();
            }
        }

        private void PlayConnectAudio()
        {
            if (connectSound == null) return;
            AudioSource target = deviceLoopSource != null ? deviceLoopSource : beamAudioSource;
            if (target != null)
            {
                target.PlayOneShot(connectSound, connectSoundVolume);
            }
        }

        private void StopAudio()
        {
            if (deviceLoopSource != null)
            {
                if (deviceLoopSource.isPlaying) deviceLoopSource.Stop();
                deviceLoopSource.volume = deviceLoopBaseVolume;
            }
            if (beamAudioSource != null)
            {
                if (beamAudioSource.isPlaying) beamAudioSource.Stop();
                beamAudioSource.volume = 0f;
                beamAudioSource.transform.localPosition = Vector3.zero;
            }
        }

        private Vector3 FindClosestPointOnBeam(Vector3 point)
        {
            Vector3 bestPoint = corePositions[0];
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < PointCount - 1; i++)
            {
                Vector3 a = corePositions[i];
                Vector3 b = corePositions[i + 1];
                Vector3 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq > 1e-6f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / lenSq) : 0f;
                Vector3 candidate = a + ab * t;
                float dSq = (point - candidate).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestPoint = candidate;
                }
            }
            return bestPoint;
        }

        private void RefreshJitterSamples()
        {
            for (int i = 0; i < PointCount; i++)
            {
                arcAJitterX[i] = Random.Range(-0.9f, 0.9f);
                arcAJitterY[i] = Random.Range(-0.9f, 0.9f);
                arcBJitterX[i] = Random.Range(-0.85f, 0.85f);
                arcBJitterY[i] = Random.Range(-0.85f, 0.85f);
            }
            for (int i = 0; i < StrayPointCount; i++)
            {
                wildJitterX[i] = Random.Range(-1f, 1f);
                wildJitterY[i] = Random.Range(-1f, 1f);
            }
        }

        private void RefreshWildStrayParams()
        {
            wildStartFrac = Random.Range(0.10f, 0.32f);
            wildEndFrac = Random.Range(0.66f, 0.94f);
            float angle = Random.Range(0f, Mathf.PI * 2f);
            wildBowDir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }

        private void DisableAllVisuals()
        {
            if (innerCoreBeam != null) innerCoreBeam.enabled = false;
            if (outerPlasmaJacket != null) outerPlasmaJacket.enabled = false;
            if (arcStrandA != null) arcStrandA.enabled = false;
            if (arcStrandB != null) arcStrandB.enabled = false;
            if (wildStrayArc != null) wildStrayArc.enabled = false;
            if (originLight != null) { originLight.intensity = 0f; originLight.enabled = false; }
            if (targetLight != null) { targetLight.intensity = 0f; targetLight.enabled = false; }
        }

        private static void UpdateMaterial(Material mat, Color mainCol, Color coreCol, float alpha)
        {
            if (mat == null) return;
            mat.SetColor(MainColorId, mainCol);
            mat.SetColor(CoreColorId, coreCol);
            mat.SetFloat(AlphaId, alpha);
        }

        private static Vector3 EvaluateQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float oneMinusT = 1f - t;
            return (oneMinusT * oneMinusT) * p0 + (2f * oneMinusT * t) * p1 + (t * t) * p2;
        }

        private static void BuildOrthogonalBasis(Vector3 forward, out Vector3 right, out Vector3 up)
        {
            Vector3 refUp = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
            right = Vector3.Cross(refUp, forward).normalized;
            up = Vector3.Cross(forward, right).normalized;
        }
    }
}
