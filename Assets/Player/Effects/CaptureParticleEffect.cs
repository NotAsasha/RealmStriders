using UnityEngine;

namespace Player
{
    public enum CaptureParticleEffectKind
    {
        Vortex,
        Flash
    }

    /// <summary>
    /// Restrained industrial-CRT particle effects for capture sequences:
    /// - Vortex: fine static sparks pulled inward as the monster flattens into the CRT line.
    /// - Flash: crisp anamorphic horizontal cathode glint, tiny drifting electrical embers,
    ///   and a subtle puff of cold dark containment vapor around the spawned EnemyCage.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CaptureParticleEffect : MonoBehaviour
    {
        private const string ParticleShaderResource = "CaptureParticles";
        private const string ParticleMaterialResource = "CaptureEffects/CaptureParticleMaterial";

        private static Material runtimeParticleMaterial;
        private static readonly int CaptureRingId = Shader.PropertyToID("_CaptureRing");

        [SerializeField] private CaptureParticleEffectKind kind;
        [SerializeField] private ParticleSystem effectParticles;
        [SerializeField, Min(0.01f)] private float radius = 1.3f;
        [SerializeField, Min(1)] private int maxParticles = 48;
        [SerializeField, Min(0f)] private float emissionRate = 55f;
        [SerializeField, Min(0.01f)] private float lifetime = 0.50f;
        [SerializeField, Min(0.01f)] private float startSize = 0.045f;
        [SerializeField] private float inwardSpeed = 3.2f;
        [SerializeField] private float velocityStretch = 0.32f;

        private ParticleSystem cathodeGlint;
        private ParticleSystem containmentVapor;

        public void SetKind(CaptureParticleEffectKind value)
        {
            kind = value;
        }

        public ParticleSystem Play(Color color, float overrideRadius = -1f)
        {
            if (overrideRadius > 0.1f)
                radius = overrideRadius;

            EnsureParticleSystem();
            Configure(color);

            if (kind == CaptureParticleEffectKind.Flash)
            {
                ConfigureCathodeGlint(color);
                ConfigureContainmentVapor();
            }

            effectParticles.Play(true);
            return effectParticles;
        }

        private void Awake()
        {
            EnsureParticleSystem();
        }

        private void OnValidate()
        {
            if (effectParticles != null) Configure(Color.white);
        }

        private void EnsureParticleSystem()
        {
            if (effectParticles == null)
            {
                effectParticles = GetComponent<ParticleSystem>();
                if (effectParticles == null) effectParticles = gameObject.AddComponent<ParticleSystem>();
            }

            ParticleSystemRenderer renderer = effectParticles.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
                renderer.sharedMaterial = GetParticleMaterial();
        }

        private void Configure(Color accentColor)
        {
            Color phosphorAccent = Color.Lerp(new Color(1.0f, 0.58f, 0.18f, 1f), accentColor, 0.50f);
            Color phosphorHot = new(1.0f, 0.95f, 0.85f, 1f);
            Color emberDim = new(0.32f, 0.12f, 0.06f, 0.9f);

            ParticleSystem.MainModule main = effectParticles.main;
            bool isVortex = kind == CaptureParticleEffectKind.Vortex;
            main.loop = isVortex;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = isVortex
                ? new ParticleSystem.MinMaxCurve(lifetime * 0.55f, lifetime * 0.95f)
                : new ParticleSystem.MinMaxCurve(0.35f, 0.78f);
            main.startSpeed = isVortex
                ? new ParticleSystem.MinMaxCurve(0f)
                : new ParticleSystem.MinMaxCurve(0.45f, 1.55f);
            main.startSize = isVortex
                ? new ParticleSystem.MinMaxCurve(0.022f, 0.048f)
                : new ParticleSystem.MinMaxCurve(0.018f, 0.044f);
            main.gravityModifier = isVortex ? 0f : 0.65f;
            main.startColor = isVortex
                ? new ParticleSystem.MinMaxGradient(phosphorAccent, phosphorHot)
                : new ParticleSystem.MinMaxGradient(phosphorHot, phosphorAccent);
            main.maxParticles = maxParticles;

            ParticleSystem.EmissionModule emission = effectParticles.emission;
            if (isVortex)
            {
                emission.rateOverTime = emissionRate;
            }
            else
            {
                // Handful of fine electrical embers gently drifting down after the vacuum snap.
                emission.rateOverTime = 0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
            }

            ParticleSystem.ShapeModule shape = effectParticles.shape;
            if (isVortex)
            {
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = radius * 0.85f;
                shape.radiusThickness = 0.45f;
            }
            else
            {
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.18f;
                shape.radiusThickness = 1f;
            }

            ParticleSystem.VelocityOverLifetimeModule velocity = effectParticles.velocityOverLifetime;
            velocity.enabled = isVortex;
            if (velocity.enabled)
            {
                velocity.radial = new ParticleSystem.MinMaxCurve(-inwardSpeed);
                velocity.orbitalY = new ParticleSystem.MinMaxCurve(0.4f);
            }

            ParticleSystem.LimitVelocityOverLifetimeModule drag = effectParticles.limitVelocityOverLifetime;
            drag.enabled = !isVortex;
            if (drag.enabled)
            {
                drag.dampen = 0.25f;
                drag.limit = 0.9f;
            }

            ParticleSystem.ColorOverLifetimeModule colorOverLifetime = effectParticles.colorOverLifetime;
            colorOverLifetime.enabled = true;
            Gradient gradient = new();
            if (isVortex)
            {
                gradient.SetKeys(
                    new[] { new GradientColorKey(phosphorAccent, 0f), new GradientColorKey(phosphorHot, 0.78f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.18f), new GradientAlphaKey(0f, 1f) });
            }
            else
            {
                gradient.SetKeys(
                    new[] { new GradientColorKey(phosphorHot, 0f), new GradientColorKey(phosphorAccent, 0.35f), new GradientColorKey(emberDim, 1f) },
                    new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.75f, 0.45f), new GradientAlphaKey(0f, 1f) });
            }
            colorOverLifetime.color = gradient;

            ParticleSystem.SizeOverLifetimeModule size = effectParticles.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.1f));

            ParticleSystemRenderer renderer = effectParticles.GetComponent<ParticleSystemRenderer>();
            if (renderer == null) return;

            renderer.sharedMaterial = GetParticleMaterial();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = isVortex ? velocityStretch : 0.16f;
            renderer.lengthScale = isVortex ? 2.2f : 1.5f;
        }

        private void ConfigureCathodeGlint(Color accentColor)
        {
            if (cathodeGlint == null)
            {
                GameObject glintObj = new("Capture Cathode Glint");
                glintObj.transform.SetParent(effectParticles.transform, false);
                cathodeGlint = glintObj.AddComponent<ParticleSystem>();
                var renderer = glintObj.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = GetParticleMaterial();
                MaterialPropertyBlock properties = new();
                properties.SetFloat(CaptureRingId, 1f);
                renderer.SetPropertyBlock(properties);
            }

            cathodeGlint.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = cathodeGlint.main;
            main.loop = false;
            main.useUnscaledTime = true;
            main.startLifetime = 0.22f;
            main.startSpeed = 0f;
            main.startSize = radius * 1.85f;
            main.maxParticles = 1;
            main.startColor = Color.Lerp(new Color(1.0f, 0.86f, 0.64f, 1f), accentColor, 0.35f);

            var shape = cathodeGlint.shape;
            shape.enabled = false;
            var emission = cathodeGlint.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });

            var size = cathodeGlint.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1.0f),
                new Keyframe(0.35f, 0.65f),
                new Keyframe(1f, 0.06f)));

            var col = cathodeGlint.colorOverLifetime;
            col.enabled = true;
            Gradient g = new();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(main.startColor.color, 0.6f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.55f, 0.45f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }

        private void ConfigureContainmentVapor()
        {
            if (containmentVapor == null)
            {
                GameObject vaporObj = new("Capture Containment Vapor");
                vaporObj.transform.SetParent(effectParticles.transform, false);
                containmentVapor = vaporObj.AddComponent<ParticleSystem>();
                var renderer = vaporObj.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = GetParticleMaterial();
                MaterialPropertyBlock properties = new();
                properties.SetFloat(CaptureRingId, 0f);
                renderer.SetPropertyBlock(properties);
            }

            containmentVapor.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = containmentVapor.main;
            main.loop = false;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.56f);
            main.gravityModifier = -0.10f;
            main.maxParticles = 12;
            main.startColor = new Color(0.12f, 0.11f, 0.115f, 0.42f);

            var shape = containmentVapor.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.24f;

            var emission = containmentVapor.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0.01f, 10) });

            var col = containmentVapor.colorOverLifetime;
            col.enabled = true;
            Gradient g = new();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.18f, 0.16f, 0.16f), 0f), new GradientColorKey(new Color(0.05f, 0.05f, 0.055f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.42f, 0.18f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var size = containmentVapor.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 1f, 1.85f));
        }

        public static Material GetParticleMaterial()
        {
            if (runtimeParticleMaterial != null) return runtimeParticleMaterial;

            runtimeParticleMaterial = Resources.Load<Material>(ParticleMaterialResource);
            if (runtimeParticleMaterial != null) return runtimeParticleMaterial;

            Shader shader = Resources.Load<Shader>(ParticleShaderResource);
            if (shader == null)
            {
                Debug.LogError("Capture particle shader is missing from Resources.");
                return null;
            }

            runtimeParticleMaterial = new Material(shader)
            {
                name = "Runtime Capture Particle Material"
            };
            return runtimeParticleMaterial;
        }
    }
}
