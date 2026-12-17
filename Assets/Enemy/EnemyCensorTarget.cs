using System;
using System.Collections.Generic;
using Player;
using UnityEngine;

namespace Enemy
{
    /// <summary>
    /// Marks either an entire enemy or specific body parts (zones) for retro censorship mosaic
    /// via <see cref="GrungeHorrorCameraFeature"/>.
    /// Automatically suppresses itself while an enemy is asleep (e.g. disguised mimics) and skips
    /// redundant <see cref="MaterialPropertyBlock"/> uploads when values have not changed.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class EnemyCensorTarget : MonoBehaviour
    {
        [Serializable]
        public sealed class CensorZone
        {
            [Tooltip("Optional label for readability in the Inspector (e.g. Body Grunge, Stalking Eye).")]
            public string zoneName = "Zone";

            [Tooltip("Renderers belonging to this zone. Leave empty only if Auto Include All Renderers is enabled.")]
            public Renderer[] renderers = Array.Empty<Renderer>();

            [Tooltip("Overall censorship blend strength (0 = off, 1 = full retro mosaic override).")]
            [Range(0f, 1f)] public float censorStrength = 0.8f;

            [Tooltip("0 = light retro pixelation; 1 = coarse censorship mosaic with sparse redacted blocks.")]
            [Range(0f, 1f)] public float heavyRedact = 0.25f;

            [Tooltip("Optional mask silhouette expansion in meters (keep 0 for tight distance-accurate censoring).")]
            [Range(0f, 0.25f)] public float expandMeters = 0f;

            [Tooltip("Baseline instability/heat added to this zone even while idle.")]
            [Range(0f, 1f)] public float baseHeat = 0.12f;

            [Tooltip("How strongly chase, struggle bursts, and capture tension escalate this zone.")]
            [Range(0f, 2f)] public float reactivityMultiplier = 1f;
        }

        private static readonly int CensorParamsId = Shader.PropertyToID("_CensorParams");
        private static readonly int CensorSeedId = Shader.PropertyToID("_CensorSeed");

        [Header("Zones")]
        [Tooltip("When enabled and no zones are assigned, automatically applies a single default zone to all non-radar Mesh/SkinnedMesh renderers.")]
        [SerializeField] private bool autoIncludeAllRenderers = false;

        [SerializeField] private CensorZone[] zones = Array.Empty<CensorZone>();

        [Header("Gameplay Reactivity")]
        [Tooltip("Optional explicit Enemy reference. If omitted, cached once from this GameObject.")]
        [SerializeField] private Enemy enemy;

        [SerializeField, Range(0f, 1f)] private float chaseHeatBoost = 0.65f;
        [SerializeField, Range(0f, 1f)] private float tetherHeatBoost = 0.45f;
        [SerializeField, Range(0f, 1f)] private float weakStackHeatBoost = 0.15f;
        [SerializeField, Range(0f, 1f)] private float spikeBurstHeat = 0.95f;
        [SerializeField, Min(0.25f)] private float heatSmoothSpeed = 4.5f;
        [SerializeField, Min(0.25f)] private float burstDecaySpeed = 1.9f;
        [SerializeField] private bool reduceOnDeath = true;

        private readonly List<Renderer> appliedRenderers = new();
        private readonly List<uint> savedOriginalLayerMasks = new();
        private MaterialPropertyBlock sharedPropertyBlock;

        private uint appliedLayerBit;
        private float currentHeat;
        private float burstHeat;
        private float objectSeed;
        private float cachedBoundsRadius = 2.5f;
        private Vector3 cachedLocalBoundsCenter = Vector3.up * 1.4f;
        private bool subscribedToEnemyEvents;
        private bool layerCurrentlyApplied;

        private void OnEnable()
        {
            if (enemy == null)
                enemy = GetComponent<Enemy>();

            sharedPropertyBlock ??= new MaterialPropertyBlock();
            objectSeed = Mathf.Abs(GetEntityId().GetHashCode() * 0.6180339f) % 1f;

            SubscribeEnemyEvents();
            EnemyCensorRegistry.Register(this);
            RebuildAppliedRenderers();
            UpdateSuppressionAndPropertyBlocks(force: true);
        }

        private void OnDisable()
        {
            UnsubscribeEnemyEvents();
            EnemyCensorRegistry.Unregister(this);
            RestoreAppliedRenderers();
        }

        private void OnValidate()
        {
            if (!isActiveAndEnabled)
                return;

            RebuildAppliedRenderers();
            UpdateSuppressionAndPropertyBlocks(force: true);
        }

        private void LateUpdate()
        {
            UpdateReactiveHeat();
            UpdateSuppressionAndPropertyBlocks(force: false);
        }

        public void RefreshRenderingLayer()
        {
            if (!isActiveAndEnabled)
                return;

            RebuildAppliedRenderers();
            UpdateSuppressionAndPropertyBlocks(force: true);
        }

        public void TriggerGlitchBurst(float amount = 1f)
        {
            burstHeat = Mathf.Clamp01(Mathf.Max(burstHeat, amount * spikeBurstHeat));
        }

        public bool IsSuppressedByState()
        {
            if (!Application.isPlaying || enemy == null || !enemy.IsSpawned)
                return false;

            return enemy.IsEffectActive(EffectType.Asleep) || enemy.IsBeingCaptured;
        }

        public bool IsVisibleInFrustum(Plane[] frustumPlanes)
        {
            if (!isActiveAndEnabled || appliedRenderers.Count == 0 || IsSuppressedByState())
                return false;

            Vector3 worldCenter = transform.TransformPoint(cachedLocalBoundsCenter);
            Vector3 lossy = transform.lossyScale;
            float maxScale = Mathf.Max(Mathf.Abs(lossy.x), Mathf.Max(Mathf.Abs(lossy.y), Mathf.Abs(lossy.z)));
            float radius = Mathf.Max(1.0f, cachedBoundsRadius * maxScale);
            Bounds worldBounds = new(worldCenter, new Vector3(radius * 2f, radius * 2f, radius * 2f));
            return GeometryUtility.TestPlanesAABB(frustumPlanes, worldBounds);
        }

        private void SubscribeEnemyEvents()
        {
            if (subscribedToEnemyEvents || enemy == null || !Application.isPlaying)
                return;

            enemy.onBite += HandleEnemySpike;
            enemy.onCaptureStruggle += HandleEnemySpike;
            subscribedToEnemyEvents = true;
        }

        private void UnsubscribeEnemyEvents()
        {
            if (!subscribedToEnemyEvents || enemy == null)
                return;

            enemy.onBite -= HandleEnemySpike;
            enemy.onCaptureStruggle -= HandleEnemySpike;
            subscribedToEnemyEvents = false;
        }

        private void HandleEnemySpike()
        {
            TriggerGlitchBurst(1f);
        }

        private void UpdateReactiveHeat()
        {
            if (!Application.isPlaying || enemy == null)
            {
                currentHeat = 0f;
                burstHeat = 0f;
                return;
            }

            float dt = Time.deltaTime;
            if (burstHeat > 0f)
                burstHeat = Mathf.Max(0f, burstHeat - dt * burstDecaySpeed);

            float targetHeat = 0f;
            bool dead = enemy.IsSpawned && enemy.isDead.Value;

            if (!dead && !IsSuppressedByState())
            {
                if (enemy.enemyState == EnemyState.IsChasingPlayer)
                    targetHeat += chaseHeatBoost;

                if (enemy.IsBeingTethered)
                    targetHeat += tetherHeatBoost * (0.45f + 0.55f * enemy.CaptureProgress);

                if (enemy.IsSpawned && enemy.weakStacks.Value > 0)
                    targetHeat += Mathf.Min(0.45f, enemy.weakStacks.Value * weakStackHeatBoost);
            }

            targetHeat = Mathf.Clamp01(Mathf.Max(targetHeat, burstHeat));
            currentHeat = Mathf.MoveTowards(currentHeat, targetHeat, dt * heatSmoothSpeed);
        }

        private void RebuildAppliedRenderers()
        {
            RestoreAppliedRenderers();

            appliedLayerBit = EnemyCensorRegistry.RenderingLayerMask;
            if (appliedLayerBit == 0u)
                return;

            if (zones != null && zones.Length > 0)
            {
                for (int z = 0; z < zones.Length; z++)
                {
                    CensorZone zone = zones[z];
                    if (zone == null || zone.renderers == null)
                        continue;

                    for (int r = 0; r < zone.renderers.Length; r++)
                        TrackRenderer(zone.renderers[r]);
                }
            }
            else if (autoIncludeAllRenderers)
            {
                int radarLayer = LayerMask.NameToLayer("RadarOnly");
                Renderer[] found = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < found.Length; i++)
                {
                    Renderer rend = found[i];
                    if (!IsAutoEligibleRenderer(rend, radarLayer))
                        continue;

                    TrackRenderer(rend);
                }
            }

            RecomputeCachedBounds();
            SetLayerActive(!IsSuppressedByState());
        }

        private void TrackRenderer(Renderer rend)
        {
            if (rend == null || appliedRenderers.Contains(rend))
                return;

            appliedRenderers.Add(rend);
            savedOriginalLayerMasks.Add(rend.renderingLayerMask);
        }

        private void SetLayerActive(bool active)
        {
            if (appliedLayerBit == 0u)
                return;

            layerCurrentlyApplied = active;
            for (int i = 0; i < appliedRenderers.Count; i++)
            {
                Renderer rend = appliedRenderers[i];
                if (rend == null)
                    continue;

                if (active)
                {
                    rend.renderingLayerMask |= appliedLayerBit;
                }
                else if (i < savedOriginalLayerMasks.Count)
                {
                    uint hadBitBefore = savedOriginalLayerMasks[i] & appliedLayerBit;
                    rend.renderingLayerMask = (rend.renderingLayerMask & ~appliedLayerBit) | hadBitBefore;
                }
            }
        }

        private void RestoreAppliedRenderers()
        {
            if (appliedRenderers.Count > 0)
                SetLayerActive(false);

            appliedRenderers.Clear();
            savedOriginalLayerMasks.Clear();
            appliedLayerBit = 0u;
            layerCurrentlyApplied = false;
        }

        private void RecomputeCachedBounds()
        {
            Bounds combined = default;
            bool has = false;
            for (int i = 0; i < appliedRenderers.Count; i++)
            {
                Renderer r = appliedRenderers[i];
                if (r == null)
                    continue;

                if (!has)
                {
                    combined = r.bounds;
                    has = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }

            if (has && combined.size.sqrMagnitude > 0.001f)
            {
                cachedLocalBoundsCenter = transform.InverseTransformPoint(combined.center);
                Vector3 lossy = transform.lossyScale;
                float maxScale = Mathf.Max(0.001f, Mathf.Max(Mathf.Abs(lossy.x), Mathf.Max(Mathf.Abs(lossy.y), Mathf.Abs(lossy.z))));
                cachedBoundsRadius = (combined.extents.magnitude / maxScale) + 0.75f;
            }
            else
            {
                cachedLocalBoundsCenter = Vector3.up * 1.4f;
                cachedBoundsRadius = 2.5f;
            }
        }

        private void UpdateSuppressionAndPropertyBlocks(bool force)
        {
            bool shouldBeActive = !IsSuppressedByState();
            if (shouldBeActive != layerCurrentlyApplied)
            {
                SetLayerActive(shouldBeActive);
                force = true;
            }

            if (!shouldBeActive)
                return;

            if (sharedPropertyBlock == null)
                sharedPropertyBlock = new MaterialPropertyBlock();

            float deathMul = 1f;
            if (Application.isPlaying && reduceOnDeath && enemy != null && enemy.IsSpawned && enemy.isDead.Value)
                deathMul = 0.35f;

            if (zones != null && zones.Length > 0)
            {
                for (int z = 0; z < zones.Length; z++)
                {
                    CensorZone zone = zones[z];
                    if (zone == null || zone.renderers == null)
                        continue;

                    float zoneHeat = Mathf.Clamp01(zone.baseHeat + currentHeat * zone.reactivityMultiplier);
                    Vector4 pack = new(
                        Mathf.Clamp01(zone.censorStrength * deathMul),
                        Mathf.Clamp01(zone.heavyRedact),
                        zoneHeat,
                        Mathf.Max(0f, zone.expandMeters));

                    for (int r = 0; r < zone.renderers.Length; r++)
                    {
                        ApplyBlockIfNeeded(zone.renderers[r], pack, objectSeed + z * 0.19f + r * 0.07f, force);
                    }
                }
            }
            else if (autoIncludeAllRenderers)
            {
                Vector4 pack = new(0.82f * deathMul, 0.35f, Mathf.Clamp01(0.15f + currentHeat), 0f);
                for (int i = 0; i < appliedRenderers.Count; i++)
                {
                    ApplyBlockIfNeeded(appliedRenderers[i], pack, objectSeed + i * 0.07f, force);
                }
            }
        }

        private void ApplyBlockIfNeeded(Renderer rend, Vector4 pack, float seed, bool force)
        {
            if (rend == null)
                return;

            // Preserve any existing properties (such as EntityStatusVisuals wet smoothness)
            // and skip SetPropertyBlock when the current MPB already holds matching censor values.
            rend.GetPropertyBlock(sharedPropertyBlock);
            if (!force)
            {
                Vector4 existing = sharedPropertyBlock.GetVector(CensorParamsId);
                if ((existing - pack).sqrMagnitude <= 0.00001f)
                    return;
            }

            sharedPropertyBlock.SetVector(CensorParamsId, pack);
            sharedPropertyBlock.SetFloat(CensorSeedId, seed);
            rend.SetPropertyBlock(sharedPropertyBlock);
        }

        private static bool IsAutoEligibleRenderer(Renderer rend, int radarLayer)
        {
            if (rend == null)
                return false;
            if (rend is not MeshRenderer && rend is not SkinnedMeshRenderer)
                return false;
            if (radarLayer >= 0 && rend.gameObject.layer == radarLayer)
                return false;

            string lower = rend.gameObject.name.ToLowerInvariant();
            return !lower.Contains("radar")
                && !lower.Contains("captureoverlayclone")
                && !lower.Contains("electriceffect")
                && !lower.Contains("weakvulnerabilityshards");
        }
    }
}
