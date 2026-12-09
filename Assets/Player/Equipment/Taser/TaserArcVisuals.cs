using UnityEngine;
using UnityEngine.Rendering;

namespace Player.Equipment.Taser
{
    /// <summary>
    /// Procedural multi-branch electric lightning bolt and impact spark presentation
    /// for Taser shots. Lazily builds its child renderers, light, and particle burst
    /// so it remains self-contained with zero per-frame GC allocations.
    /// </summary>
    // PlayerHeadSync finishes positioning held items in LateUpdate at execution order 100.
    [DefaultExecutionOrder(120)]
    [DisallowMultipleComponent]
    public sealed class TaserArcVisuals : MonoBehaviour
    {
        private const string BeamShaderResource = "BeamEffect";
        private const string BeamShaderFallbackName = "ProjectPortal/Beam Effect";
        private const string ParticleShaderResource = "CaptureParticles";
        private const string ParticleShaderFallbackName = "ProjectPortal/Capture Particles";
        private const string DefaultSpriteShaderName = "Sprites/Default";

        private const int MainSegmentCount = 14;
        private const int MainPointCount = MainSegmentCount + 1;
        private const int BranchCount = 3;
        private const int BranchSegmentCount = 7;
        private const int BranchPointCount = BranchSegmentCount + 1;

        private const float NormalDuration = 0.26f;
        private const float WetComboDuration = 0.36f;
        private const float RejitterInterval = 0.045f;

        private const float NormalMainWidth = 0.065f;
        private const float WetComboMainWidth = 0.105f;
        private const float NormalBranchWidth = 0.03f;
        private const float WetComboBranchWidth = 0.048f;

        private const float NormalLightIntensity = 3.2f;
        private const float WetComboLightIntensity = 6.5f;
        private const float MissLightMultiplier = 0.45f;

        private const int NormalImpactSparkCount = 16;
        private const int WetComboImpactSparkCount = 24;

        private static readonly Color NormalArcColor = new Color(0.28f, 0.78f, 1f, 1f);
        private static readonly Color WetComboArcColor = new Color(0.45f, 1f, 1f, 1f);
        private static readonly Color CoreArcColor = new Color(0.95f, 0.99f, 1f, 1f);
        private static readonly Color SparkTintColor = new Color(0.55f, 0.92f, 1f, 1f);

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

        private LineRenderer mainBolt;
        private LineRenderer[] branchBolts;
        private Light impactLight;
        private ParticleSystem sparkBurst;

        private Material arcMaterial;
        private Material sparkMaterial;

        private Vector3[] mainPositions;
        private Vector3[][] branchPositions;

        private bool isInitialized;
        private bool isPlaying;
        private bool activeWetCombo;
        private int activeBranchCount;
        private static readonly Vector3 NozzleLocalOffset = new Vector3(0f, 0.02f, 0.31f);
        private float elapsedTime;
        private float activeDuration;
        private float nextJitterTime;
        private float peakLightIntensity;
        private Vector3 activeMuzzlePos;
        private Vector3 activeTargetPos;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void LateUpdate()
        {
            if (!isPlaying) return;

            // Track live post-IK prong tip so the arc stays glued to the weapon while moving/turning.
            activeMuzzlePos = transform.TransformPoint(NozzleLocalOffset);

            elapsedTime += Time.deltaTime;
            if (elapsedTime >= activeDuration)
            {
                StopVisuals();
                return;
            }

            if (elapsedTime >= nextJitterTime)
            {
                nextJitterTime += RejitterInterval;
                RegenerateBoltGeometry();
            }
            else if (mainBolt != null && mainBolt.enabled)
            {
                mainPositions[0] = activeMuzzlePos;
                mainBolt.SetPositions(mainPositions);
            }

            float normalizedTime = Mathf.Clamp01(elapsedTime / activeDuration);
            float alpha = 1f - normalizedTime * normalizedTime;

            if (arcMaterial != null)
            {
                arcMaterial.SetFloat(AlphaId, alpha);
            }

            if (impactLight != null && impactLight.enabled)
            {
                float flicker = 0.78f + 0.22f * Mathf.Sin(elapsedTime * 75f);
                impactLight.intensity = peakLightIntensity * alpha * flicker;
            }
        }

        private void OnDisable()
        {
            StopVisuals();
            if (sparkBurst != null)
            {
                sparkBurst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void OnDestroy()
        {
            if (arcMaterial != null)
            {
                Destroy(arcMaterial);
                arcMaterial = null;
            }

            if (sparkMaterial != null)
            {
                Destroy(sparkMaterial);
                sparkMaterial = null;
            }
        }

        /// <summary>
        /// Triggers a multi-branch electric arc from <paramref name="muzzleWorldPos"/>
        /// to <paramref name="targetWorldPos"/>, scaling intensity and branch count on wet combos.
        /// </summary>
        public void PlayArc(Vector3 muzzleWorldPos, Vector3 targetWorldPos, bool hitEntity, bool isWetCombo)
        {
            EnsureInitialized();

            activeMuzzlePos = muzzleWorldPos;
            activeTargetPos = targetWorldPos;
            activeWetCombo = isWetCombo;
            activeDuration = isWetCombo ? WetComboDuration : NormalDuration;
            elapsedTime = 0f;
            nextJitterTime = 0f;
            activeBranchCount = isWetCombo ? BranchCount : 1;
            isPlaying = true;

            Color mainColor = isWetCombo ? WetComboArcColor : NormalArcColor;
            if (arcMaterial != null)
            {
                arcMaterial.SetColor(MainColorId, mainColor);
                arcMaterial.SetColor(CoreColorId, CoreArcColor);
                arcMaterial.SetFloat(AlphaId, 1f);
            }

            if (mainBolt != null)
            {
                float mainWidth = isWetCombo ? WetComboMainWidth : NormalMainWidth;
                mainBolt.startWidth = mainWidth;
                mainBolt.endWidth = mainWidth * 0.65f;
                mainBolt.enabled = true;
            }

            float branchWidth = isWetCombo ? WetComboBranchWidth : NormalBranchWidth;
            for (int i = 0; i < branchBolts.Length; i++)
            {
                LineRenderer branch = branchBolts[i];
                if (branch == null) continue;

                bool enableBranch = i < activeBranchCount;
                branch.startWidth = branchWidth;
                branch.endWidth = branchWidth * 0.25f;
                branch.enabled = enableBranch;
            }

            RegenerateBoltGeometry();

            if (impactLight != null)
            {
                float baseIntensity = isWetCombo ? WetComboLightIntensity : NormalLightIntensity;
                peakLightIntensity = hitEntity ? baseIntensity : baseIntensity * MissLightMultiplier;
                impactLight.color = mainColor;
                impactLight.range = isWetCombo ? 7.5f : 5f;
                impactLight.transform.position = targetWorldPos;
                impactLight.intensity = peakLightIntensity;
                impactLight.enabled = true;
            }

            if (sparkBurst != null && (hitEntity || isWetCombo))
            {
                EmitImpactSparks(targetWorldPos, isWetCombo);
            }
        }

        private void EnsureInitialized()
        {
            if (isInitialized) return;
            isInitialized = true;

            mainPositions = new Vector3[MainPointCount];
            branchPositions = new Vector3[BranchCount][];
            for (int i = 0; i < BranchCount; i++)
            {
                branchPositions[i] = new Vector3[BranchPointCount];
            }

            CreateArcMaterial();
            CreateSparkMaterial();

            mainBolt = CreateBoltRenderer("TaserMainBolt", MainPointCount, NormalMainWidth, NormalMainWidth * 0.65f);
            branchBolts = new LineRenderer[BranchCount];
            for (int i = 0; i < BranchCount; i++)
            {
                branchBolts[i] = CreateBoltRenderer($"TaserBranchBolt_{i}", BranchPointCount, NormalBranchWidth, NormalBranchWidth * 0.25f);
            }

            impactLight = CreateImpactLight();
            sparkBurst = CreateSparkBurst();
        }

        private void CreateArcMaterial()
        {
            Shader beamShader = Resources.Load<Shader>(BeamShaderResource);
            if (beamShader == null) beamShader = Shader.Find(BeamShaderFallbackName);
            if (beamShader == null) beamShader = Shader.Find(DefaultSpriteShaderName);

            arcMaterial = new Material(beamShader)
            {
                name = "TaserArcRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };

            arcMaterial.SetColor(MainColorId, NormalArcColor);
            arcMaterial.SetColor(CoreColorId, CoreArcColor);
            arcMaterial.SetFloat(ElectricModeId, 1f);
            arcMaterial.SetFloat(CoreWidthId, 0.16f);
            arcMaterial.SetFloat(ScrollSpeedId, 12f);
            arcMaterial.SetFloat(NoiseScaleId, 14f);
            arcMaterial.SetFloat(PulseIntensityId, 1.1f);
            arcMaterial.SetFloat(StabilityId, 1f);
            arcMaterial.SetFloat(AlphaId, 1f);
        }

        private void CreateSparkMaterial()
        {
            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource);
            if (particleShader == null) particleShader = Shader.Find(ParticleShaderFallbackName);
            if (particleShader == null) particleShader = Shader.Find(DefaultSpriteShaderName);

            sparkMaterial = new Material(particleShader)
            {
                name = "TaserSparkRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };

            sparkMaterial.SetColor(BaseColorId, SparkTintColor);
        }

        private LineRenderer CreateBoltRenderer(string childName, int pointCount, float startWidth, float endWidth)
        {
            GameObject child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            LineRenderer line = child.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.sharedMaterial = arcMaterial;
            line.positionCount = pointCount;
            line.startWidth = startWidth;
            line.endWidth = endWidth;
            line.startColor = Color.white;
            line.endColor = Color.white;
            line.numCapVertices = 2;
            line.numCornerVertices = 2;
            line.textureMode = LineTextureMode.Stretch;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            return line;
        }

        private Light CreateImpactLight()
        {
            GameObject child = new GameObject("TaserImpactLight");
            child.transform.SetParent(transform, false);

            Light pointLight = child.AddComponent<Light>();
            pointLight.type = LightType.Point;
            pointLight.shadows = LightShadows.None;
            pointLight.color = NormalArcColor;
            pointLight.range = 5f;
            pointLight.intensity = 0f;
            pointLight.enabled = false;
            return pointLight;
        }

        private ParticleSystem CreateSparkBurst()
        {
            GameObject child = new GameObject("TaserSparkBurst");
            child.transform.SetParent(transform, false);

            ParticleSystem ps = child.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 8.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
            main.startColor = Color.white;
            main.gravityModifier = 0.45f;
            main.maxParticles = 64;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;

            // Keep external forces disabled so nearby ForceField volumes do not scatter sparks.
            ParticleSystem.ExternalForcesModule externalForces = ps.externalForces;
            externalForces.enabled = false;

            ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            Gradient fadeGradient = new Gradient();
            fadeGradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(NormalArcColor, 0.45f),
                    new GradientColorKey(NormalArcColor, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.85f, 0.35f),
                    new GradientAlphaKey(0f, 1f)
                });
            colorOverLifetime.color = fadeGradient;

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = sparkMaterial;
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.035f;
                renderer.lengthScale = 1.6f;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            return ps;
        }

        private void EmitImpactSparks(Vector3 worldPos, bool isWetCombo)
        {
            sparkBurst.transform.position = worldPos;

            ParticleSystem.MainModule main = sparkBurst.main;
            if (isWetCombo)
            {
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.3f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 11f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.11f);
            }
            else
            {
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 8.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
            }

            int sparkCount = isWetCombo ? WetComboImpactSparkCount : NormalImpactSparkCount;
            sparkBurst.Emit(sparkCount);
        }

        private void RegenerateBoltGeometry()
        {
            Vector3 span = activeTargetPos - activeMuzzlePos;
            float distance = span.magnitude;
            if (distance <= 0.0001f) return;

            Vector3 forward = span / distance;
            BuildOrthogonalBasis(forward, out Vector3 right, out Vector3 up);

            float mainAmplitude = Mathf.Clamp(distance * 0.06f, 0.05f, 0.32f) * (activeWetCombo ? 1.35f : 1f);

            mainPositions[0] = activeMuzzlePos;
            mainPositions[MainPointCount - 1] = activeTargetPos;

            for (int i = 1; i < MainPointCount - 1; i++)
            {
                float t = (float)i / (MainPointCount - 1);
                float envelope = Mathf.Sin(t * Mathf.PI);
                Vector3 basePos = Vector3.Lerp(activeMuzzlePos, activeTargetPos, t);

                float offsetX = Random.Range(-1f, 1f) * mainAmplitude * envelope;
                float offsetY = Random.Range(-1f, 1f) * mainAmplitude * envelope;
                mainPositions[i] = basePos + right * offsetX + up * offsetY;
            }

            if (mainBolt != null)
            {
                mainBolt.SetPositions(mainPositions);
            }

            float branchAmplitude = mainAmplitude * 0.8f;
            for (int b = 0; b < activeBranchCount; b++)
            {
                LineRenderer branch = branchBolts[b];
                if (branch == null) continue;

                int rootIndex = Random.Range(2, MainPointCount - 4);
                Vector3 branchStart = mainPositions[rootIndex];
                float rootT = (float)rootIndex / (MainPointCount - 1);

                float remainingFraction = Mathf.Clamp(1f - rootT, 0.2f, 0.65f);
                float branchLength = distance * Random.Range(0.22f, remainingFraction);
                Vector3 radialOut = (right * Random.Range(-1f, 1f) + up * Random.Range(-1f, 1f)).normalized;
                Vector3 branchDir = (forward * Random.Range(0.55f, 0.95f) + radialOut * Random.Range(0.35f, 0.85f)).normalized;
                Vector3 branchEnd = branchStart + branchDir * branchLength;

                Vector3[] points = branchPositions[b];
                points[0] = branchStart;
                points[BranchPointCount - 1] = branchEnd;

                for (int j = 1; j < BranchPointCount - 1; j++)
                {
                    float t = (float)j / (BranchPointCount - 1);
                    float envelope = Mathf.Sin(t * Mathf.PI);
                    Vector3 basePos = Vector3.Lerp(branchStart, branchEnd, t);

                    float offsetX = Random.Range(-1f, 1f) * branchAmplitude * envelope;
                    float offsetY = Random.Range(-1f, 1f) * branchAmplitude * envelope;
                    points[j] = basePos + right * offsetX + up * offsetY;
                }

                branch.SetPositions(points);
            }
        }

        private static void BuildOrthogonalBasis(Vector3 forward, out Vector3 right, out Vector3 up)
        {
            Vector3 referenceUp = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
            right = Vector3.Cross(referenceUp, forward).normalized;
            up = Vector3.Cross(forward, right).normalized;
        }

        private void StopVisuals()
        {
            isPlaying = false;

            if (mainBolt != null) mainBolt.enabled = false;
            if (branchBolts != null)
            {
                for (int i = 0; i < branchBolts.Length; i++)
                {
                    if (branchBolts[i] != null) branchBolts[i].enabled = false;
                }
            }

            if (impactLight != null)
            {
                impactLight.intensity = 0f;
                impactLight.enabled = false;
            }
        }
    }
}
