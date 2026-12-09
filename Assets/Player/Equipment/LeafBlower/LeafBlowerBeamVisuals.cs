using Player;
using Player.Movement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Player.Equipment.LeafBlower
{
    /// <summary>
    /// Chaotic, volumetric Ghostbusters-style Proton Stream presentation for the LeafBlower:
    /// - Runs at execution order 120 (strictly after PlayerHeadSync at 100) so the stream
    ///   originates pixel-accurately from the rendered barrel nozzle on every frame.
    /// - Smooth ignition launch animation on turn-on (stream extends rapidly out of the barrel
    ///   with a bright nozzle flash and spark pop) and smooth power-down sputter/fade on turn-off.
    /// - Coaxial volumetric plasma stream + two electric wrap arcs + two wild outer stray filaments.
    /// </summary>
    [DefaultExecutionOrder(120)]
    [DisallowMultipleComponent]
    public sealed class LeafBlowerBeamVisuals : MonoBehaviour
    {
        private const string BeamShaderResource = "BeamEffect";
        private const string BeamShaderFallbackName = "ProjectPortal/Beam Effect";
        private const string ParticleShaderResource = "CaptureParticles";
        private const string ParticleShaderFallbackName = "ProjectPortal/Capture Particles";
        private const string DefaultSpriteShaderName = "Sprites/Default";

        private const int PointCount = 28;
        private const int StrayPointCount = 18;
        private const int SuccessBurstSparkCount = 28;
        private const int IgnitionSparkCount = 10;

        // Exact front barrel mouth matching Spot Light on LeafBlower.prefab.
        private static readonly Vector3 NozzleLocalOffset = new Vector3(0f, -0.03f, 0.37f);

        private const float InnerCoreStartWidth = 0.064f;
        private const float InnerCoreEndWidth = 0.12f;
        private const float OuterJacketStartWidth = 0.175f;
        private const float OuterJacketEndWidth = 0.36f;
        private const float ArcStartWidth = 0.036f;
        private const float ArcEndWidth = 0.066f;
        private const float WildStrayStartWidth = 0.024f;
        private const float WildStrayEndWidth = 0.012f;

        // Smooth turn-on / turn-off timing.
        private const float TurnOnExtendDuration = 0.20f;
        private const float TurnOnPowerDuration = 0.24f;
        private const float TurnOffFadeDuration = 0.30f;

        private const float ContactLightRange = 6.0f;
        private const float MidpointDampSpeed = 12f;
        private const float EndpointDampSpeed = 24f;
        private const float ElectricRejitterInterval = 0.038f;
        private const float WildStrayRefreshInterval = 0.075f;
        private const float ImpactSparkInterval = 0.045f;

        private static readonly Color FreeFirePlasmaColor = new Color(1.0f, 0.44f, 0.08f, 1f);
        private static readonly Color FreeFireJacketColor = new Color(1.0f, 0.30f, 0.04f, 1f);
        private static readonly Color FreeFireCoreColor = new Color(1.0f, 0.95f, 0.78f, 1f);
        private static readonly Color ElectricWrapColor = new Color(0.24f, 0.80f, 1.0f, 1f);
        private static readonly Color ElectricWrapCoreColor = new Color(0.90f, 0.99f, 1.0f, 1f);

        private static readonly Color CyanReadyColor = new Color(0.14f, 0.94f, 1f, 1f);
        private static readonly Color YellowMediumColor = new Color(1f, 0.78f, 0.20f, 1f);
        private static readonly Color OrangeHardColor = new Color(1f, 0.42f, 0.10f, 1f);
        private static readonly Color CrimsonHeavyColor = new Color(1f, 0.18f, 0.10f, 1f);
        private static readonly Color SuccessSparkColor = new Color(0.28f, 0.95f, 1f, 1f);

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

        [Header("Beam Hum Audio")]
        [SerializeField] private AudioSource beamAudioSource;
        [SerializeField] private AudioClip beamHumClip;
        [SerializeField, Range(0f, 1f)] private float beamHumVolume = 0.14f;
        [SerializeField, Range(0f, 1f)] private float holderBeamHumMultiplier = 0.55f;
        [SerializeField] private float beamHumBasePitch = 0.95f;
        [SerializeField] private float beamHumMaxPitchBoost = 0.28f;

        private LineRenderer innerCoreBeam;
        private LineRenderer outerPlasmaJacket;
        private LineRenderer arcStrandA;
        private LineRenderer arcStrandB;
        private LineRenderer wildStrayA;
        private LineRenderer wildStrayB;
        private Light contactLight;
        private Light nozzleLight;
        private ParticleSystem contactSparks;
        private ParticleSystem successFlashParticles;

        private Material coreMaterial;
        private Material jacketMaterial;
        private Material arcMaterial;
        private Material wildStrayMaterial;
        private Material sparkMaterial;
        private Material contactSparkMaterial;

        private Vector3[] corePositions;
        private Vector3[] arcAPositions;
        private Vector3[] arcBPositions;
        private Vector3[] wildAPositions;
        private Vector3[] wildBPositions;
        private float[] coreJitterX;
        private float[] coreJitterY;
        private float[] arcAJitterX;
        private float[] arcAJitterY;
        private float[] arcBJitterX;
        private float[] arcBJitterY;
        private float[] wildAJitterX;
        private float[] wildAJitterY;
        private float[] wildBJitterX;
        private float[] wildBJitterY;

        private float wildAStartFrac = 0.12f;
        private float wildAEndFrac = 0.85f;
        private Vector2 wildABowDir = new Vector2(1f, 0.4f);
        private float wildBStartFrac = 0.22f;
        private float wildBEndFrac = 0.92f;
        private Vector2 wildBBowDir = new Vector2(-1f, -0.5f);

        private bool isInitialized;
        private bool stateIsOn;
        private bool wasStateOn;
        private Vector3 stateAimOrigin;
        private Vector3 stateAimForward = Vector3.forward;
        private float stateMaxRange = 10f;
        private LayerMask stateWallLayer = 1;
        private bool stateHasCameraAim;
        private bool stateIsLocallyHeld;
        private Entity stateLockedTarget;
        private float stateCaptureProgress;
        private int stateEffectiveStars;
        private bool stateLostSight;

        // Smooth ignition / shutdown transition state.
        private float beamPower;       // 0..1 overall energy opacity & thickness
        private float beamExtend;      // 0..1 forward launch length out of muzzle
        private float ignitionFlare;   // 1..0 brief bright burst right on activation
        private bool pendingIgnitionSparks;

        private bool hasSmoothedPoints;
        private Vector3 smoothedMidpoint;
        private Vector3 smoothedEndpoint;
        private Entity lastLockedTarget;
        private Color lastPlasmaBase = FreeFirePlasmaColor;
        private Color lastWrapColor = ElectricWrapColor;
        private float lastStability = 0.8f;
        private float wavePhase;
        private float nextElectricJitterTime;
        private float nextWildStrayTime;
        private float nextImpactSparkTime;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void LateUpdate()
        {
            if (!isInitialized) return;

            float dt = Time.deltaTime;
            if (stateIsOn && !wasStateOn)
            {
                // Fresh ignition: launch stream smoothly out of barrel with nozzle flash.
                beamExtend = Mathf.Min(beamExtend, 0.08f);
                ignitionFlare = 1f;
                pendingIgnitionSparks = true;
            }
            wasStateOn = stateIsOn;

            if (ignitionFlare > 0f)
            {
                ignitionFlare = Mathf.Max(0f, ignitionFlare - dt * 4.5f);
            }

            if (stateIsOn)
            {
                beamPower = Mathf.MoveTowards(beamPower, 1f, dt / TurnOnPowerDuration);
                beamExtend = Mathf.MoveTowards(beamExtend, 1f, dt / TurnOnExtendDuration);
            }
            else
            {
                beamPower = Mathf.MoveTowards(beamPower, 0f, dt / TurnOffFadeDuration);
                // Retract slightly during tail end of power-down for a smooth dissipation feel.
                if (beamPower < 0.45f)
                {
                    beamExtend = Mathf.MoveTowards(beamExtend, 0.15f, dt * 2.2f);
                }
            }

            if (beamPower <= 0.004f)
            {
                DisableBeamAndLights();
                StopBeamHumAudio();
                beamPower = 0f;
                beamExtend = 0f;
                hasSmoothedPoints = false;
                lastLockedTarget = null;
                return;
            }

            UpdateProtonStream(dt);
        }

        private void OnDisable()
        {
            DisableBeamAndLights();
            StopBeamHumAudio();
            beamPower = 0f;
            beamExtend = 0f;
            ignitionFlare = 0f;
            wasStateOn = false;
            hasSmoothedPoints = false;
            lastLockedTarget = null;

            if (contactSparks != null)
            {
                contactSparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (successFlashParticles != null)
            {
                successFlashParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void OnDestroy()
        {
            if (coreMaterial != null) { Destroy(coreMaterial); coreMaterial = null; }
            if (jacketMaterial != null) { Destroy(jacketMaterial); jacketMaterial = null; }
            if (arcMaterial != null) { Destroy(arcMaterial); arcMaterial = null; }
            if (wildStrayMaterial != null) { Destroy(wildStrayMaterial); wildStrayMaterial = null; }
            if (sparkMaterial != null) { Destroy(sparkMaterial); sparkMaterial = null; }
            if (contactSparkMaterial != null) { Destroy(contactSparkMaterial); contactSparkMaterial = null; }
        }

        public void SetVisualState(
            bool isOn,
            Vector3 aimOrigin,
            Vector3 aimForward,
            float maxRange,
            LayerMask wallLayer,
            bool hasCameraAim,
            bool isLocallyHeld,
            Entity lockedTarget,
            float captureProgress,
            int effectiveStars,
            bool lostSight)
        {
            EnsureInitialized();

            stateIsOn = isOn;
            stateAimOrigin = aimOrigin;
            stateAimForward = aimForward.sqrMagnitude > 0.0001f ? aimForward.normalized : transform.forward;
            stateMaxRange = Mathf.Max(2f, maxRange);
            stateWallLayer = wallLayer;
            stateHasCameraAim = hasCameraAim;
            stateIsLocallyHeld = isLocallyHeld;
            stateLockedTarget = lockedTarget;
            stateCaptureProgress = Mathf.Clamp01(captureProgress);
            stateEffectiveStars = Mathf.Max(0, effectiveStars);
            stateLostSight = lostSight;
        }

        public void TriggerCaptureSuccessBurst(Vector3 targetWorldPos)
        {
            EnsureInitialized();
            if (successFlashParticles == null) return;

            successFlashParticles.transform.position = targetWorldPos;
            successFlashParticles.Emit(SuccessBurstSparkCount);
        }

        private void EnsureInitialized()
        {
            if (isInitialized) return;
            isInitialized = true;

            corePositions = new Vector3[PointCount];
            arcAPositions = new Vector3[PointCount];
            arcBPositions = new Vector3[PointCount];
            wildAPositions = new Vector3[StrayPointCount];
            wildBPositions = new Vector3[StrayPointCount];

            coreJitterX = new float[PointCount];
            coreJitterY = new float[PointCount];
            arcAJitterX = new float[PointCount];
            arcAJitterY = new float[PointCount];
            arcBJitterX = new float[PointCount];
            arcBJitterY = new float[PointCount];
            wildAJitterX = new float[StrayPointCount];
            wildAJitterY = new float[StrayPointCount];
            wildBJitterX = new float[StrayPointCount];
            wildBJitterY = new float[StrayPointCount];

            RefreshElectricJitterSamples();
            RefreshWildStrayParams();
            CreateMaterials();

            innerCoreBeam = CreateLineRenderer("ProtonInnerCore", coreMaterial, PointCount, InnerCoreStartWidth, InnerCoreEndWidth);
            outerPlasmaJacket = CreateLineRenderer("ProtonOuterPlasmaJacket", jacketMaterial, PointCount, OuterJacketStartWidth, OuterJacketEndWidth);
            arcStrandA = CreateLineRenderer("ProtonElectricArcA", arcMaterial, PointCount, ArcStartWidth, ArcEndWidth);
            arcStrandB = CreateLineRenderer("ProtonElectricArcB", arcMaterial, PointCount, ArcStartWidth * 0.82f, ArcEndWidth * 0.82f);
            wildStrayA = CreateLineRenderer("ProtonWildStrayA", wildStrayMaterial, StrayPointCount, WildStrayStartWidth, WildStrayEndWidth);
            wildStrayB = CreateLineRenderer("ProtonWildStrayB", arcMaterial, StrayPointCount, WildStrayStartWidth * 0.9f, WildStrayEndWidth);

            contactLight = CreatePointLight("ProtonContactLight", ContactLightRange);
            nozzleLight = CreatePointLight("ProtonNozzleLight", 2.8f);

            contactSparks = CreateSparkSystem("ProtonContactSparks", contactSparkMaterial, 0.14f, 0.32f, 2.4f, 6.8f, 0.035f, 0.075f, 72);
            successFlashParticles = CreateSparkSystem("LeafBlowerSuccessSparks", sparkMaterial, 0.22f, 0.42f, 3.0f, 7.5f, 0.045f, 0.105f, 48);
        }

        private void CreateMaterials()
        {
            Shader beamShader = Resources.Load<Shader>(BeamShaderResource)
                ?? Shader.Find(BeamShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);

            coreMaterial = new Material(beamShader)
            {
                name = "ProtonCoreRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            coreMaterial.SetColor(MainColorId, FreeFirePlasmaColor * 1.55f);
            coreMaterial.SetColor(CoreColorId, FreeFireCoreColor * 1.75f);
            coreMaterial.SetFloat(CoreWidthId, 0.34f);
            coreMaterial.SetFloat(ScrollSpeedId, 11.5f);
            coreMaterial.SetFloat(NoiseScaleId, 9.5f);
            coreMaterial.SetFloat(ElectricModeId, 0.18f);
            coreMaterial.SetFloat(PulseIntensityId, 1.05f);
            coreMaterial.SetFloat(StabilityId, 0.85f);
            coreMaterial.SetFloat(AlphaId, 1f);

            jacketMaterial = new Material(beamShader)
            {
                name = "ProtonJacketRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            jacketMaterial.SetColor(MainColorId, FreeFireJacketColor * 1.28f);
            jacketMaterial.SetColor(CoreColorId, FreeFirePlasmaColor * 0.95f);
            jacketMaterial.SetFloat(CoreWidthId, 0.10f);
            jacketMaterial.SetFloat(ScrollSpeedId, 7.8f);
            jacketMaterial.SetFloat(NoiseScaleId, 6.0f);
            jacketMaterial.SetFloat(ElectricModeId, 0.0f);
            jacketMaterial.SetFloat(PulseIntensityId, 0.8f);
            jacketMaterial.SetFloat(StabilityId, 0.82f);
            jacketMaterial.SetFloat(AlphaId, 0.58f);

            arcMaterial = new Material(beamShader)
            {
                name = "ProtonElectricWrapRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            arcMaterial.SetColor(MainColorId, ElectricWrapColor * 1.6f);
            arcMaterial.SetColor(CoreColorId, ElectricWrapCoreColor * 1.65f);
            arcMaterial.SetFloat(CoreWidthId, 0.16f);
            arcMaterial.SetFloat(ScrollSpeedId, 16.0f);
            arcMaterial.SetFloat(NoiseScaleId, 16.0f);
            arcMaterial.SetFloat(ElectricModeId, 1.0f);
            arcMaterial.SetFloat(PulseIntensityId, 1.2f);
            arcMaterial.SetFloat(StabilityId, 1f);
            arcMaterial.SetFloat(AlphaId, 0.95f);

            wildStrayMaterial = new Material(beamShader)
            {
                name = "ProtonWildStrayRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            wildStrayMaterial.SetColor(MainColorId, new Color(1.0f, 0.56f, 0.14f, 1f) * 1.45f);
            wildStrayMaterial.SetColor(CoreColorId, FreeFireCoreColor * 1.45f);
            wildStrayMaterial.SetFloat(CoreWidthId, 0.18f);
            wildStrayMaterial.SetFloat(ScrollSpeedId, 14.0f);
            wildStrayMaterial.SetFloat(NoiseScaleId, 13.0f);
            wildStrayMaterial.SetFloat(ElectricModeId, 0.78f);
            wildStrayMaterial.SetFloat(PulseIntensityId, 1.15f);
            wildStrayMaterial.SetFloat(StabilityId, 0.55f);
            wildStrayMaterial.SetFloat(AlphaId, 0.84f);

            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource)
                ?? Shader.Find(ParticleShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);

            sparkMaterial = new Material(particleShader)
            {
                name = "LeafBlowerSuccessSparkMaterial",
                hideFlags = HideFlags.DontSave
            };
            sparkMaterial.SetColor(BaseColorId, SuccessSparkColor);

            contactSparkMaterial = new Material(particleShader)
            {
                name = "ProtonContactSparkMaterial",
                hideFlags = HideFlags.DontSave
            };
            contactSparkMaterial.SetColor(BaseColorId, new Color(1.0f, 0.68f, 0.26f, 1f));
        }

        private LineRenderer CreateLineRenderer(string childName, Material sharedMaterial, int points, float startWidth, float endWidth)
        {
            GameObject child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            LineRenderer line = child.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = sharedMaterial;
            line.positionCount = points;
            line.startWidth = startWidth;
            line.endWidth = endWidth;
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
            GameObject child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            Light pointLight = child.AddComponent<Light>();
            pointLight.type = LightType.Point;
            pointLight.shadows = LightShadows.None;
            pointLight.color = FreeFirePlasmaColor;
            pointLight.range = range;
            pointLight.intensity = 0f;
            pointLight.enabled = false;
            return pointLight;
        }

        private ParticleSystem CreateSparkSystem(string childName, Material mat, float minLife, float maxLife,
            float minSpeed, float maxSpeed, float minSize, float maxSize, int maxParticles)
        {
            GameObject child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            ParticleSystem ps = child.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
            main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.startColor = Color.white;
            main.gravityModifier = 0.65f;
            main.maxParticles = maxParticles;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.1f;

            var ext = ps.externalForces;
            ext.enabled = false;

            var colorOverLife = ps.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.65f, 0.25f), 0.5f), new GradientColorKey(new Color(0.3f, 0.85f, 1f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.45f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = mat;
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.04f;
                renderer.lengthScale = 1.8f;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            return ps;
        }

        private void UpdateProtonStream(float deltaTime)
        {
            Vector3 muzzle = transform.TransformPoint(NozzleLocalOffset);
            Vector3 barrelForward = transform.forward;

            if (pendingIgnitionSparks)
            {
                pendingIgnitionSparks = false;
                if (contactSparks != null)
                {
                    contactSparks.transform.position = muzzle;
                    contactSparks.Emit(IgnitionSparkCount);
                }
            }

            bool isLocked = stateIsOn && stateLockedTarget != null && !stateLostSight;
            Vector3 desiredTarget;
            bool hitContactSurface;

            if (stateIsOn)
            {
                if (isLocked)
                {
                    desiredTarget = stateLockedTarget.GetVisualCenterWorld();
                    hitContactSurface = true;
                }
                else
                {
                    Vector3 rayOrigin;
                    Vector3 rayDir;
                    if (stateIsLocallyHeld && CameraMovement.Instance != null)
                    {
                        rayOrigin = CameraMovement.Instance.transform.position;
                        rayDir = CameraMovement.Instance.transform.forward;
                    }
                    else if (stateHasCameraAim)
                    {
                        rayOrigin = stateAimOrigin;
                        rayDir = stateAimForward;
                    }
                    else
                    {
                        rayOrigin = muzzle;
                        rayDir = barrelForward;
                    }

                    if (Physics.Raycast(rayOrigin, rayDir, out RaycastHit envHit, stateMaxRange, stateWallLayer, QueryTriggerInteraction.Ignore))
                    {
                        desiredTarget = envHit.point;
                        hitContactSurface = true;
                    }
                    else
                    {
                        desiredTarget = rayOrigin + rayDir * stateMaxRange;
                        hitContactSurface = false;
                    }
                }
            }
            else
            {
                // During smooth power-down, gently drift the last endpoint forward along the barrel.
                desiredTarget = hasSmoothedPoints ? smoothedEndpoint : (muzzle + barrelForward * 5f);
                hitContactSurface = false;
            }

            if (!hasSmoothedPoints || (isLocked && lastLockedTarget != stateLockedTarget))
            {
                smoothedEndpoint = desiredTarget;
                float initDist = Vector3.Distance(muzzle, desiredTarget);
                smoothedMidpoint = muzzle + barrelForward * Mathf.Min(initDist * 0.45f, 2.2f);
                hasSmoothedPoints = true;
                lastLockedTarget = isLocked ? stateLockedTarget : null;
            }
            else if (stateIsOn)
            {
                float endDamp = 1f - Mathf.Exp(-EndpointDampSpeed * deltaTime);
                smoothedEndpoint = Vector3.Lerp(smoothedEndpoint, desiredTarget, endDamp);
            }

            // Smooth ease-out extension out of barrel on ignition (0 -> 1).
            float easedExtend = 1f - Mathf.Pow(1f - Mathf.Clamp01(beamExtend), 3f);
            float easedPower = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(beamPower));
            // Subtle sputter flicker during power-down.
            float shutdownSputter = stateIsOn
                ? 1f
                : (0.72f + 0.28f * Mathf.Sin(Time.time * 48f));
            float effectivePower = easedPower * shutdownSputter;

            Vector3 fullTargetPos = smoothedEndpoint;
            Vector3 fullIdealMid = Vector3.Lerp(
                muzzle + barrelForward * Mathf.Min(Vector3.Distance(muzzle, fullTargetPos) * 0.48f, 3.0f),
                Vector3.Lerp(muzzle, fullTargetPos, 0.5f),
                0.35f);
            float midDamp = 1f - Mathf.Exp(-MidpointDampSpeed * deltaTime);
            smoothedMidpoint = Vector3.Lerp(smoothedMidpoint, fullIdealMid, midDamp);

            // Evaluate beam tip along the Bezier curve based on easedExtend so it physically shoots out!
            Vector3 targetPos = EvaluateQuadraticBezier(muzzle, smoothedMidpoint, fullTargetPos, easedExtend);
            Vector3 activeMidpoint = Vector3.Lerp(muzzle, smoothedMidpoint, easedExtend);

            Vector3 span = targetPos - muzzle;
            float dist = span.magnitude;
            Vector3 beamForward = dist > 0.001f ? span / dist : barrelForward;

            Color plasmaBase;
            Color wrapColor;
            float stability;
            float chaosScale;

            if (stateIsOn)
            {
                if (isLocked)
                {
                    GetLockedDifficultyStyle(stateEffectiveStars, out plasmaBase, out wrapColor, out stability);
                    chaosScale = Mathf.Lerp(1.15f, 1.55f, stateCaptureProgress) * Mathf.Lerp(1.35f, 0.95f, stability);
                }
                else
                {
                    plasmaBase = FreeFirePlasmaColor;
                    wrapColor = ElectricWrapColor;
                    stability = 0.78f;
                    chaosScale = 1.15f;
                }
                lastPlasmaBase = plasmaBase;
                lastWrapColor = wrapColor;
                lastStability = stability;
            }
            else
            {
                plasmaBase = lastPlasmaBase;
                wrapColor = lastWrapColor;
                stability = lastStability * 0.65f;
                chaosScale = 0.85f + (1f - easedPower) * 0.55f;
            }

            // Smooth width ramp on turn-on and thinning on turn-off!
            float powerWidthScale = Mathf.Lerp(0.18f, 1.0f, easedPower) * (1f + ignitionFlare * 0.28f);
            float volumeScale = (isLocked ? Mathf.Lerp(1.05f, 1.35f, stateCaptureProgress) : 1.0f) * powerWidthScale;
            innerCoreBeam.startWidth = InnerCoreStartWidth * volumeScale;
            innerCoreBeam.endWidth = InnerCoreEndWidth * volumeScale;
            outerPlasmaJacket.startWidth = OuterJacketStartWidth * volumeScale;
            outerPlasmaJacket.endWidth = OuterJacketEndWidth * volumeScale;
            arcStrandA.startWidth = ArcStartWidth * powerWidthScale;
            arcStrandA.endWidth = ArcEndWidth * powerWidthScale;
            arcStrandB.startWidth = ArcStartWidth * 0.82f * powerWidthScale;
            arcStrandB.endWidth = ArcEndWidth * 0.82f * powerWidthScale;
            wildStrayA.startWidth = WildStrayStartWidth * powerWidthScale;
            wildStrayA.endWidth = WildStrayEndWidth * powerWidthScale;
            wildStrayB.startWidth = WildStrayStartWidth * 0.9f * powerWidthScale;
            wildStrayB.endWidth = WildStrayEndWidth * powerWidthScale;

            float hdrBoost = 1f + ignitionFlare * 0.55f;
            Color plasmaHdr = plasmaBase * (isLocked ? 1.65f : 1.48f) * hdrBoost;
            Color jacketHdr = Color.Lerp(plasmaBase, FreeFireJacketColor, 0.35f) * (isLocked ? 1.38f : 1.18f) * hdrBoost;
            Color wrapHdr = wrapColor * (isLocked ? 1.68f : 1.42f);

            float secondaryPower = Mathf.Clamp01((easedExtend - 0.25f) / 0.75f) * effectivePower;
            UpdateBeamMaterial(coreMaterial, plasmaHdr, FreeFireCoreColor * (1.75f * hdrBoost), stability, (isLocked ? 1f : 0.96f) * effectivePower);
            UpdateBeamMaterial(jacketMaterial, jacketHdr, plasmaBase * 1.1f, stability, (isLocked ? 0.62f : 0.56f) * effectivePower);
            UpdateBeamMaterial(arcMaterial, wrapHdr, ElectricWrapCoreColor * 1.65f, 1f, (isLocked ? 0.96f : 0.88f) * secondaryPower);
            UpdateBeamMaterial(wildStrayMaterial, plasmaHdr * 0.92f, FreeFireCoreColor * 1.5f, 0.45f, (isLocked ? 0.88f : 0.76f) * secondaryPower);

            if (Time.time >= nextElectricJitterTime)
            {
                nextElectricJitterTime = Time.time + ElectricRejitterInterval;
                RefreshElectricJitterSamples();
            }

            if (Time.time >= nextWildStrayTime)
            {
                nextWildStrayTime = Time.time + WildStrayRefreshInterval;
                RefreshWildStrayParams();
            }

            BuildOrthogonalBasis(beamForward, out Vector3 right, out Vector3 up);

            float waveSpeed = isLocked ? Mathf.Lerp(13f, 23f, stateCaptureProgress) : 13.5f;
            wavePhase += waveSpeed * deltaTime;
            float time = Time.time;

            float lateralWhipAmp = Mathf.Clamp(dist * 0.16f, 0.22f, 0.95f) * chaosScale * easedExtend;
            float verticalWhipAmp = lateralWhipAmp * 0.58f;
            float electricWrapAmp = Mathf.Clamp(dist * 0.075f, 0.14f, 0.46f) * (isLocked ? Mathf.Lerp(1.15f, 0.82f, stateCaptureProgress) : 1.0f);
            float coreChaosJitter = Mathf.Clamp(dist * 0.032f, 0.03f, 0.16f) * chaosScale;
            bool reachedContact = hitContactSurface && easedExtend > 0.92f;

            for (int i = 0; i < PointCount; i++)
            {
                float t = (float)i / (PointCount - 1);
                Vector3 spine = EvaluateQuadraticBezier(muzzle, activeMidpoint, targetPos, t);

                float startRamp = Mathf.SmoothStep(0f, 0.18f, t);
                float endClamp = reachedContact ? Mathf.SmoothStep(1f, 0.82f, t) : Mathf.Lerp(1f, 0.86f, t);
                float whipEnvelope = startRamp * endClamp;

                float swayX = Mathf.Sin(t * 9.2f - wavePhase) * 0.52f
                            + Mathf.Sin(t * 17.5f - wavePhase * 1.63f + 1.3f) * 0.28f
                            + Mathf.Cos(t * 25.0f + time * 19.5f) * 0.20f;
                float swayY = Mathf.Cos(t * 7.4f - wavePhase * 0.97f + 0.7f) * 0.48f
                            + Mathf.Sin(t * 15.8f - wavePhase * 1.44f) * 0.30f
                            + Mathf.Sin(t * 22.0f - time * 17.0f) * 0.22f;

                Vector3 corePt = spine
                    + right * ((swayX * lateralWhipAmp + coreJitterX[i] * coreChaosJitter) * whipEnvelope)
                    + up * ((swayY * verticalWhipAmp + coreJitterY[i] * coreChaosJitter) * whipEnvelope);
                corePositions[i] = corePt;

                float arcEnv = Mathf.Sin(t * Mathf.PI) * startRamp;
                float spiralAngleA = time * 15f + t * 16f;
                float spiralAngleB = -time * 13f + t * 13f + Mathf.PI;

                Vector3 offsetA = (right * (Mathf.Cos(spiralAngleA) * 0.62f + arcAJitterX[i])
                                 + up * (Mathf.Sin(spiralAngleA) * 0.62f + arcAJitterY[i])) * (electricWrapAmp * arcEnv);
                Vector3 offsetB = (right * (Mathf.Cos(spiralAngleB) * 0.54f + arcBJitterX[i])
                                 + up * (Mathf.Sin(spiralAngleB) * 0.54f + arcBJitterY[i])) * (electricWrapAmp * 0.92f * arcEnv);

                arcAPositions[i] = corePt + offsetA;
                arcBPositions[i] = corePt + offsetB;
            }

            BuildWildStrayPositions(wildAPositions, wildAStartFrac, wildAEndFrac, wildABowDir, wildAJitterX, wildAJitterY, right, up, dist, chaosScale, true);
            BuildWildStrayPositions(wildBPositions, wildBStartFrac, wildBEndFrac, wildBBowDir, wildBJitterX, wildBJitterY, right, up, dist, chaosScale, false);

            ApplyLinePositions(innerCoreBeam, corePositions);
            ApplyLinePositions(outerPlasmaJacket, corePositions);

            bool showSecondary = secondaryPower > 0.02f;
            if (showSecondary)
            {
                ApplyLinePositions(arcStrandA, arcAPositions);
                ApplyLinePositions(arcStrandB, arcBPositions);
                ApplyLinePositions(wildStrayA, wildAPositions);
                ApplyLinePositions(wildStrayB, wildBPositions);
            }
            else
            {
                if (arcStrandA != null) arcStrandA.enabled = false;
                if (arcStrandB != null) arcStrandB.enabled = false;
                if (wildStrayA != null) wildStrayA.enabled = false;
                if (wildStrayB != null) wildStrayB.enabled = false;
            }

            float lightFlicker = 0.80f + 0.20f * Mathf.Sin(time * 52f);
            if (nozzleLight != null)
            {
                nozzleLight.transform.position = muzzle;
                nozzleLight.color = plasmaBase;
                nozzleLight.intensity = (2.2f * effectivePower + ignitionFlare * 3.4f) * lightFlicker;
                nozzleLight.enabled = nozzleLight.intensity > 0.05f;
            }

            if (contactLight != null)
            {
                contactLight.enabled = reachedContact && effectivePower > 0.05f;
                if (contactLight.enabled)
                {
                    contactLight.transform.position = targetPos;
                    contactLight.color = isLocked ? Color.Lerp(plasmaBase, wrapColor, 0.35f) : plasmaBase;
                    contactLight.intensity = (isLocked ? Mathf.Lerp(2.8f, 5.6f, stateCaptureProgress) : 2.8f) * effectivePower * lightFlicker;
                }
            }

            if (reachedContact && stateIsOn && contactSparks != null && Time.time >= nextImpactSparkTime)
            {
                nextImpactSparkTime = Time.time + ImpactSparkInterval;
                contactSparks.transform.position = targetPos;
                contactSparks.Emit(isLocked ? 6 : 4);
            }

            UpdateBeamHumAudio(effectivePower, isLocked);
        }

        private void UpdateBeamHumAudio(float effectivePower, bool isLocked)
        {
            if (beamAudioSource == null) return;

            AudioClip clip = beamHumClip != null ? beamHumClip : beamAudioSource.clip;
            if (clip == null) return;

            Transform listener = CameraMovement.Instance != null
                ? CameraMovement.Instance.AudioListenerTransform
                : null;
            if (listener == null && Camera.main != null)
            {
                listener = Camera.main.transform;
            }

            // Slide the spatial audio emitter to the closest point along the live beam curve to the listener's ears
            // so anyone approaching the beam (or being caught by it) hears the localized hum right beside them.
            if (listener != null)
            {
                beamAudioSource.transform.position = FindClosestPointOnCoreStream(listener.position);
            }
            else
            {
                beamAudioSource.transform.position = corePositions[PointCount / 2];
            }

            if (beamAudioSource.clip != clip)
            {
                beamAudioSource.clip = clip;
            }
            beamAudioSource.loop = true;

            float holderScale = stateIsLocallyHeld ? holderBeamHumMultiplier : 1f;
            float lockBoost = isLocked ? 1.15f : 1f;
            beamAudioSource.volume = beamHumVolume * holderScale * lockBoost * Mathf.Clamp01(effectivePower);
            beamAudioSource.pitch = beamHumBasePitch + (isLocked ? beamHumMaxPitchBoost * stateCaptureProgress : 0f);

            if (!beamAudioSource.isPlaying && beamAudioSource.volume > 0.001f)
            {
                beamAudioSource.Play();
            }
        }

        private void StopBeamHumAudio()
        {
            if (beamAudioSource == null) return;

            if (beamAudioSource.isPlaying)
            {
                beamAudioSource.Stop();
            }
            beamAudioSource.volume = 0f;
            beamAudioSource.transform.localPosition = NozzleLocalOffset;
        }

        private Vector3 FindClosestPointOnCoreStream(Vector3 point)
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

        private void BuildWildStrayPositions(
            Vector3[] dst,
            float startFrac,
            float endFrac,
            Vector2 bowDir,
            float[] jitterX,
            float[] jitterY,
            Vector3 right,
            Vector3 up,
            float dist,
            float chaosScale,
            bool reconnectAtEnd)
        {
            float bowAmp = Mathf.Clamp(dist * 0.14f, 0.26f, 0.85f) * chaosScale;
            float jitterAmp = bowAmp * 0.38f;

            for (int i = 0; i < StrayPointCount; i++)
            {
                float localT = (float)i / (StrayPointCount - 1);
                float mainT = Mathf.Lerp(startFrac, endFrac, localT);
                Vector3 anchor = SampleCorePosition(mainT);

                float bowProfile = reconnectAtEnd
                    ? Mathf.Sin(localT * Mathf.PI)
                    : Mathf.SmoothStep(0f, 0.45f, localT) * (1f - localT * 0.22f);

                float xOff = bowDir.x * bowAmp * bowProfile + jitterX[i] * jitterAmp * bowProfile;
                float yOff = bowDir.y * bowAmp * bowProfile + jitterY[i] * jitterAmp * bowProfile;
                dst[i] = anchor + right * xOff + up * yOff;
            }
        }

        private Vector3 SampleCorePosition(float t)
        {
            float f = Mathf.Clamp01(t) * (PointCount - 1);
            int idx = Mathf.FloorToInt(f);
            int next = Mathf.Min(idx + 1, PointCount - 1);
            return Vector3.Lerp(corePositions[idx], corePositions[next], f - idx);
        }

        private void RefreshElectricJitterSamples()
        {
            for (int i = 0; i < PointCount; i++)
            {
                coreJitterX[i] = Random.Range(-0.85f, 0.85f);
                coreJitterY[i] = Random.Range(-0.85f, 0.85f);
                arcAJitterX[i] = Random.Range(-0.95f, 0.95f);
                arcAJitterY[i] = Random.Range(-0.95f, 0.95f);
                arcBJitterX[i] = Random.Range(-0.90f, 0.90f);
                arcBJitterY[i] = Random.Range(-0.90f, 0.90f);
            }

            for (int i = 0; i < StrayPointCount; i++)
            {
                wildAJitterX[i] = Random.Range(-1f, 1f);
                wildAJitterY[i] = Random.Range(-1f, 1f);
                wildBJitterX[i] = Random.Range(-1f, 1f);
                wildBJitterY[i] = Random.Range(-1f, 1f);
            }
        }

        private void RefreshWildStrayParams()
        {
            wildAStartFrac = Random.Range(0.08f, 0.28f);
            wildAEndFrac = Random.Range(0.68f, 0.96f);
            float angleA = Random.Range(0f, Mathf.PI * 2f);
            wildABowDir = new Vector2(Mathf.Cos(angleA), Mathf.Sin(angleA));

            wildBStartFrac = Random.Range(0.18f, 0.45f);
            wildBEndFrac = Random.Range(0.72f, 0.98f);
            float angleB = angleA + Random.Range(1.8f, 4.4f);
            wildBBowDir = new Vector2(Mathf.Cos(angleB), Mathf.Sin(angleB));
        }

        private void DisableBeamAndLights()
        {
            if (innerCoreBeam != null) innerCoreBeam.enabled = false;
            if (outerPlasmaJacket != null) outerPlasmaJacket.enabled = false;
            if (arcStrandA != null) arcStrandA.enabled = false;
            if (arcStrandB != null) arcStrandB.enabled = false;
            if (wildStrayA != null) wildStrayA.enabled = false;
            if (wildStrayB != null) wildStrayB.enabled = false;

            if (contactLight != null) { contactLight.intensity = 0f; contactLight.enabled = false; }
            if (nozzleLight != null) { nozzleLight.intensity = 0f; nozzleLight.enabled = false; }
        }

        private static void UpdateBeamMaterial(Material material, Color mainColor, Color coreColor, float stability, float alpha)
        {
            if (material == null) return;
            material.SetColor(MainColorId, mainColor);
            material.SetColor(CoreColorId, coreColor);
            material.SetFloat(StabilityId, stability);
            material.SetFloat(AlphaId, alpha);
        }

        private static void ApplyLinePositions(LineRenderer line, Vector3[] positions)
        {
            if (line == null) return;
            line.SetPositions(positions);
            line.enabled = true;
        }

        private static Vector3 EvaluateQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float oneMinusT = 1f - t;
            return (oneMinusT * oneMinusT) * p0 + (2f * oneMinusT * t) * p1 + (t * t) * p2;
        }

        private static void BuildOrthogonalBasis(Vector3 forward, out Vector3 right, out Vector3 up)
        {
            Vector3 referenceUp = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
            right = Vector3.Cross(referenceUp, forward).normalized;
            up = Vector3.Cross(forward, right).normalized;
        }

        private static void GetLockedDifficultyStyle(int effectiveStars, out Color plasmaColor, out Color wrapColor, out float stability)
        {
            if (effectiveStars <= 1)
            {
                plasmaColor = CyanReadyColor;
                wrapColor = new Color(1.0f, 0.78f, 0.25f, 1f);
                stability = 1.0f;
            }
            else if (effectiveStars == 2)
            {
                plasmaColor = YellowMediumColor;
                wrapColor = ElectricWrapColor;
                stability = 0.75f;
            }
            else if (effectiveStars == 3)
            {
                plasmaColor = OrangeHardColor;
                wrapColor = ElectricWrapColor;
                stability = 0.50f;
            }
            else
            {
                plasmaColor = CrimsonHeavyColor;
                wrapColor = new Color(0.55f, 0.78f, 1.0f, 1f);
                stability = 0.28f;
            }
        }
    }
}
