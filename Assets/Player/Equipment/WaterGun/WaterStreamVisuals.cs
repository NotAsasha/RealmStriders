using UnityEngine;
using UnityEngine.Rendering;

namespace Player.Equipment.WaterGun
{
    /// <summary>
    /// Physical ballistic water-gun squirt presentation:
    /// - Runs at execution order 120 (strictly after PlayerHeadSync at 100) so squirts always
    ///   launch directly from the rendered barrel nozzle.
    /// - Simulates real flying ballistic water nodes with gravity, momentum, and up to 4
    ///   simultaneous independent squirts:
    ///   - Single clicks launch distinct finite flying water squirts that arc and splash on impact.
    ///   - Continuous spraying merges into one dynamic bending hose/Super Soaker stream that whips
    ///     naturally through the air when swinging the gun.
    /// - Zero per-frame GC allocations.
    /// </summary>
    [DefaultExecutionOrder(120)]
    [DisallowMultipleComponent]
    public sealed class WaterStreamVisuals : MonoBehaviour
    {
        private const string StreamShaderResource = "WaterStream";
        private const string StreamShaderFallbackName = "ProjectPortal/Water Stream";
        private const string ParticleShaderResource = "CaptureParticles";
        private const string ParticleShaderFallbackName = "ProjectPortal/Capture Particles";
        private const string DefaultSpriteShaderName = "Sprites/Default";

        private const int MaxActiveSquirts = 4;
        private const int MaxNodesPerSquirt = 40;
        private const float SquirtEmitDuration = 0.145f;
        private const float NodeSpawnInterval = 0.013f;
        private const float WaterGravity = 14.5f;
        private const float WaterDrag = 0.40f;
        private const float LaunchSpeed = 15.5f;
        private const float MaxNodeLifetime = 0.85f;

        private const float StreamNozzleWidth = 0.032f;
        private const float StreamMidWidth = 0.072f;
        private const float StreamHeadWidth = 0.098f;

        private static readonly Color ClearWaterColor = new Color(0.48f, 0.85f, 1.0f, 0.78f);
        private static readonly Color SpecularFoamColor = new Color(0.98f, 0.995f, 1.0f, 0.96f);
        private static readonly Color SplashDropColor = new Color(0.72f, 0.93f, 1.0f, 0.86f);
        private static readonly Color MistTintColor = new Color(0.86f, 0.96f, 1.0f, 0.36f);

        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int FoamColorId = Shader.PropertyToID("_FoamColor");
        private static readonly int ScrollSpeedId = Shader.PropertyToID("_ScrollSpeed");
        private static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");

        private struct WaterNode
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Age;
            public bool Impacted;
        }

        private sealed class SquirtTrack
        {
            public LineRenderer Line;
            public WaterNode[] Nodes;
            public Vector3[] RenderBuffer;
            public int NodeCount;
            public Vector3 AimTarget;
            public bool TargetHitSurface;
            public float EmitRemaining;
            public float SpawnAccumulator;
        }

        private SquirtTrack[] squirts;
        private int activeSquirtIndex = -1;
        private ParticleSystem splashParticles;
        private ParticleSystem mistParticles;

        private Material streamMaterial;
        private Material splashMaterial;
        private Material mistMaterial;

        private Vector3 muzzleLocalOffset = new Vector3(0f, 0.04f, 0.38f);
        private float lastImpactSplashTime;
        private bool isInitialized;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void LateUpdate()
        {
            if (!isInitialized) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 muzzlePos = transform.TransformPoint(muzzleLocalOffset);

            for (int s = 0; s < squirts.Length; s++)
            {
                UpdateSquirtTrack(squirts[s], muzzlePos, dt);
            }
        }

        private void OnDisable()
        {
            if (squirts != null)
            {
                for (int i = 0; i < squirts.Length; i++)
                {
                    squirts[i].NodeCount = 0;
                    squirts[i].EmitRemaining = 0f;
                    squirts[i].SpawnAccumulator = 0f;
                    if (squirts[i].Line != null) squirts[i].Line.enabled = false;
                }
            }
            activeSquirtIndex = -1;
            if (splashParticles != null) splashParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (mistParticles != null) mistParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void OnDestroy()
        {
            if (streamMaterial != null) { Destroy(streamMaterial); streamMaterial = null; }
            if (splashMaterial != null) { Destroy(splashMaterial); splashMaterial = null; }
            if (mistMaterial != null) { Destroy(mistMaterial); mistMaterial = null; }
        }

        public void SetMuzzleLocalOffset(Vector3 localOffset)
        {
            muzzleLocalOffset = localOffset;
        }

        public void PlayStream(Vector3 muzzleWorldPos, Vector3 targetWorldPos, bool hitSurface)
        {
            EnsureInitialized();

            // If a squirt is currently still emitting at the nozzle (continuous spray), extend it seamlessly;
            // otherwise allocate a fresh squirt track so separate clicks produce distinct flying water pulses!
            SquirtTrack track;
            if (activeSquirtIndex >= 0 && squirts[activeSquirtIndex].EmitRemaining > 0f)
            {
                track = squirts[activeSquirtIndex];
            }
            else
            {
                activeSquirtIndex = (activeSquirtIndex + 1) % MaxActiveSquirts;
                track = squirts[activeSquirtIndex];
                track.NodeCount = 0;
                track.SpawnAccumulator = NodeSpawnInterval;
            }

            track.AimTarget = targetWorldPos;
            track.TargetHitSurface = hitSurface;
            track.EmitRemaining = SquirtEmitDuration;
        }

        private void UpdateSquirtTrack(SquirtTrack track, Vector3 muzzlePos, float dt)
        {
            if (track.EmitRemaining > 0f)
            {
                track.EmitRemaining -= dt;
                track.SpawnAccumulator += dt;

                while (track.SpawnAccumulator >= NodeSpawnInterval)
                {
                    track.SpawnAccumulator -= NodeSpawnInterval;
                    SpawnNode(track, muzzlePos, ComputeBallisticLaunchVelocity(muzzlePos, track.AimTarget));
                }
            }

            if (track.NodeCount == 0)
            {
                if (track.Line != null && track.Line.enabled) track.Line.enabled = false;
                return;
            }

            int writeIdx = 0;
            for (int i = 0; i < track.NodeCount; i++)
            {
                WaterNode n = track.Nodes[i];
                n.Age += dt;
                if (n.Age >= MaxNodeLifetime || n.Impacted) continue;

                Vector3 prevPos = n.Position;
                n.Velocity.y -= WaterGravity * dt;
                n.Velocity *= Mathf.Max(0f, 1f - WaterDrag * dt);
                Vector3 nextPos = prevPos + n.Velocity * dt;

                Vector3 step = nextPos - prevPos;
                float stepDist = step.magnitude;
                bool hit = false;
                Vector3 hitPos = nextPos;

                if (stepDist > 0.001f && Physics.Raycast(prevPos, step / stepDist, out RaycastHit rayHit, stepDist, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!rayHit.transform.IsChildOf(transform) && rayHit.collider.GetComponentInParent<Human>() == null)
                    {
                        hit = true;
                        hitPos = rayHit.point;
                    }
                }
                else if (track.TargetHitSurface && (nextPos - track.AimTarget).sqrMagnitude <= 0.42f * 0.42f)
                {
                    hit = true;
                    hitPos = track.AimTarget;
                }

                if (hit)
                {
                    n.Position = hitPos;
                    n.Impacted = true;
                    TryEmitImpactSplash(hitPos);
                    track.Nodes[writeIdx++] = n;
                    continue;
                }

                n.Position = nextPos;
                track.Nodes[writeIdx++] = n;
            }

            track.NodeCount = writeIdx;

            if (track.NodeCount >= 2 && track.Line != null)
            {
                int renderCount = track.NodeCount;
                for (int i = 0; i < track.NodeCount; i++)
                {
                    track.RenderBuffer[i] = track.Nodes[i].Position;
                }
                if (track.EmitRemaining > 0f && renderCount < MaxNodesPerSquirt)
                {
                    track.RenderBuffer[renderCount++] = muzzlePos;
                }

                // Reverse into tail/nozzle -> flying head order so UV.x = 0 at tail and UV.x = 1 at leading head.
                for (int i = 0; i < renderCount / 2; i++)
                {
                    Vector3 tmp = track.RenderBuffer[i];
                    track.RenderBuffer[i] = track.RenderBuffer[renderCount - 1 - i];
                    track.RenderBuffer[renderCount - 1 - i] = tmp;
                }

                track.Line.positionCount = renderCount;
                track.Line.SetPositions(track.RenderBuffer);
                track.Line.enabled = true;
            }
            else if (track.Line != null)
            {
                track.Line.enabled = false;
            }
        }

        private static void SpawnNode(SquirtTrack track, Vector3 pos, Vector3 vel)
        {
            vel += new Vector3(
                Random.Range(-0.26f, 0.26f),
                Random.Range(-0.20f, 0.20f),
                Random.Range(-0.26f, 0.26f));

            if (track.NodeCount >= MaxNodesPerSquirt)
            {
                for (int i = 1; i < MaxNodesPerSquirt; i++)
                {
                    track.Nodes[i - 1] = track.Nodes[i];
                }
                track.NodeCount = MaxNodesPerSquirt - 1;
            }

            track.Nodes[track.NodeCount++] = new WaterNode
            {
                Position = pos,
                Velocity = vel,
                Age = 0f,
                Impacted = false
            };
        }

        private Vector3 ComputeBallisticLaunchVelocity(Vector3 muzzlePos, Vector3 targetPos)
        {
            Vector3 toTarget = targetPos - muzzlePos;
            float dist = toTarget.magnitude;
            if (dist <= 0.1f) return transform.forward * LaunchSpeed;

            float flightTime = Mathf.Clamp(dist / LaunchSpeed, 0.06f, 0.65f);
            Vector3 vel = toTarget / flightTime;
            vel.y += 0.5f * WaterGravity * flightTime;
            return vel;
        }

        private void TryEmitImpactSplash(Vector3 impactPos)
        {
            if (Time.time - lastImpactSplashTime < 0.04f) return;
            lastImpactSplashTime = Time.time;

            if (splashParticles != null)
            {
                splashParticles.transform.position = impactPos;
                splashParticles.Emit(Random.Range(10, 16));
            }
            if (mistParticles != null)
            {
                mistParticles.transform.position = impactPos;
                mistParticles.Emit(Random.Range(3, 6));
            }
        }

        private void EnsureInitialized()
        {
            if (isInitialized) return;
            isInitialized = true;

            Shader waterShader = Resources.Load<Shader>(StreamShaderResource)
                ?? Shader.Find(StreamShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);
            Shader particleShader = Resources.Load<Shader>(ParticleShaderResource)
                ?? Shader.Find(ParticleShaderFallbackName)
                ?? Shader.Find(DefaultSpriteShaderName);

            streamMaterial = new Material(waterShader)
            {
                name = "WaterSquirtRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            if (streamMaterial.HasProperty(BaseColorId)) streamMaterial.SetColor(BaseColorId, ClearWaterColor);
            if (streamMaterial.HasProperty(FoamColorId)) streamMaterial.SetColor(FoamColorId, SpecularFoamColor);
            if (streamMaterial.HasProperty(ScrollSpeedId)) streamMaterial.SetFloat(ScrollSpeedId, 13f);
            if (streamMaterial.HasProperty(NoiseScaleId)) streamMaterial.SetFloat(NoiseScaleId, 15f);
            if (streamMaterial.HasProperty(AlphaId)) streamMaterial.SetFloat(AlphaId, 1f);

            splashMaterial = new Material(particleShader)
            {
                name = "WaterSplashRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            if (splashMaterial.HasProperty(BaseColorId)) splashMaterial.SetColor(BaseColorId, SplashDropColor);

            mistMaterial = new Material(particleShader)
            {
                name = "WaterMistRuntimeMaterial",
                hideFlags = HideFlags.DontSave
            };
            if (mistMaterial.HasProperty(BaseColorId)) mistMaterial.SetColor(BaseColorId, MistTintColor);

            squirts = new SquirtTrack[MaxActiveSquirts];
            for (int i = 0; i < MaxActiveSquirts; i++)
            {
                var lineGo = new GameObject($"WaterSquirtTrack_{i}");
                lineGo.transform.SetParent(transform, false);
                var lr = lineGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.sharedMaterial = streamMaterial;
                lr.positionCount = 0;
                lr.widthMultiplier = 1f;
                lr.widthCurve = new AnimationCurve(
                    new Keyframe(0f, StreamNozzleWidth),
                    new Keyframe(0.55f, StreamMidWidth),
                    new Keyframe(0.90f, StreamHeadWidth),
                    new Keyframe(1f, StreamNozzleWidth * 0.65f));
                lr.startColor = Color.white;
                lr.endColor = Color.white;
                lr.numCapVertices = 4;
                lr.numCornerVertices = 4;
                lr.textureMode = LineTextureMode.Stretch;
                lr.alignment = LineAlignment.View;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.enabled = false;

                squirts[i] = new SquirtTrack
                {
                    Line = lr,
                    Nodes = new WaterNode[MaxNodesPerSquirt],
                    RenderBuffer = new Vector3[MaxNodesPerSquirt + 1]
                };
            }

            splashParticles = CreateSplashParticles();
            mistParticles = CreateMistParticles();
        }

        private ParticleSystem CreateSplashParticles()
        {
            var child = new GameObject("WaterSplashParticles");
            child.transform.SetParent(transform, false);

            var ps = child.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.20f, 0.42f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.032f, 0.075f);
            main.startColor = Color.white;
            main.gravityModifier = 1.45f;
            main.maxParticles = 96;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.05f;

            var ext = ps.externalForces;
            ext.enabled = false;

            var colorOverLife = ps.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(SpecularFoamColor, 0f), new GradientColorKey(SplashDropColor, 0.45f), new GradientColorKey(SplashDropColor, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.65f, 0.45f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = splashMaterial;
                rend.renderMode = ParticleSystemRenderMode.Stretch;
                rend.lengthScale = 1.5f;
                rend.velocityScale = 0.04f;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            return ps;
        }

        private ParticleSystem CreateMistParticles()
        {
            var child = new GameObject("WaterImpactMist");
            child.transform.SetParent(transform, false);

            var ps = child.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.36f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.15f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            main.startColor = Color.white;
            main.gravityModifier = 0.2f;
            main.maxParticles = 32;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;

            var ext = ps.externalForces;
            ext.enabled = false;

            var colorOverLife = ps.colorOverLifetime;
            colorOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(SpecularFoamColor, 0f), new GradientColorKey(MistTintColor, 1f) },
                new[] { new GradientAlphaKey(0.45f, 0f), new GradientAlphaKey(0f, 1f) });
            colorOverLife.color = grad;

            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                rend.sharedMaterial = mistMaterial;
                rend.renderMode = ParticleSystemRenderMode.Billboard;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            return ps;
        }
    }
}
