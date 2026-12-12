Shader "ProjectPortal/Entity Capture Overlay"
{
    Properties
    {
        [HDR] _WarmColor("Early Capture Color", Color) = (1.0, 0.44, 0.08, 1.0)
        [HDR] _ReadyColor("High Capture Color", Color) = (0.14, 0.94, 1.0, 1.0)
        _CaptureProgress("Capture Progress", Range(0.0, 1.0)) = 0.0
        _ActiveWeight("Active Tether Weight", Range(0.0, 1.0)) = 0.0
        _SurgeFlash("Surge Flash", Range(0.0, 1.0)) = 0.0
        _StruggleFlash("Struggle Flash", Range(0.0, 1.0)) = 0.0
        _BoundsMinY("World Bounds Min Y", Float) = 0.0
        _BoundsMaxY("World Bounds Max Y", Float) = 2.0
        _ShellExtrude("Shell Extrude", Range(0.0, 0.06)) = 0.012
        _HexScale("Hex Lattice Scale", Float) = 7.5

        [HDR] _WeakColor("Weak Fracture Color", Color) = (0.62, 0.24, 1.0, 1.0)
        [HDR] _WeakCoreColor("Weak Fracture Core", Color) = (0.94, 0.88, 1.0, 1.0)
        _WeakWeight("Weakness Weight", Range(0.0, 1.0)) = 0.0
        _WeakLevel("Weakness Intensity", Range(0.0, 1.0)) = 0.0
        _WeakExpiring("Weakness Expiring", Range(0.0, 1.0)) = 0.0
        _WeakHitFlash("Weakness Apply Flash", Range(0.0, 1.0)) = 0.0
        _CrackScale("Fracture Scale", Float) = 2.65
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Back
        ZTest LEqual

        Pass
        {
            Name "EntityCaptureOverlay"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WarmColor;
                half4 _ReadyColor;
                float _CaptureProgress;
                half _ActiveWeight;
                half _SurgeFlash;
                half _StruggleFlash;
                float _BoundsMinY;
                float _BoundsMaxY;
                float _ShellExtrude;
                float _HexScale;

                half4 _WeakColor;
                half4 _WeakCoreColor;
                half _WeakWeight;
                float _WeakLevel;
                half _WeakExpiring;
                half _WeakHitFlash;
                float _CrackScale;
                float4x4 _EntityInvPose;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float3 entityPos : TEXCOORD3;
                float3 entityNormal : TEXCOORD4;
                half glitchBand : TEXCOORD5;
            };

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            // Procedural 2D hexagonal grid distance (0 at cell border, >0 inside cell).
            float HexEdgeDistance(float2 p)
            {
                const float2 r = float2(1.0, 1.7320508);
                const float2 h = r * 0.5;
                float2 a = fmod(p, r) - h;
                float2 b = fmod(p - h, r) - h;
                float2 gv = dot(a, a) < dot(b, b) ? a : b;
                float2 ag = abs(gv);
                float edge = max(dot(ag, normalize(r)), ag.x);
                return 0.5 - edge;
            }

            // Triplanar hex lattice so every mesh (even without clean UVs) gets crisp uniform shield cells.
            float TriplanarHexGrid(float3 worldPos, float3 worldNormal, float scale)
            {
                float3 blend = abs(worldNormal);
                blend = pow(blend, 3.0);
                blend /= max(dot(blend, float3(1.0, 1.0, 1.0)), 0.0001);

                float hx = HexEdgeDistance(worldPos.zy * scale);
                float hy = HexEdgeDistance(worldPos.xz * scale);
                float hz = HexEdgeDistance(worldPos.xy * scale);
                float edgeDist = hx * blend.x + hy * blend.y + hz * blend.z;
                return 1.0 - smoothstep(0.025, 0.095, edgeDist);
            }

            // Exact Voronoi border distance (0 along jagged fracture line, >0 inside shards).
            float VoronoiEdgeDistance(float2 x, out float cellId)
            {
                float2 n = floor(x);
                float2 f = frac(x);

                float2 mg = 0.0;
                float2 mr = 0.0;
                float md = 8.0;
                cellId = 0.0;

                [unroll]
                for (int j = -1; j <= 1; j++)
                {
                    [unroll]
                    for (int i = -1; i <= 1; i++)
                    {
                        float2 g = float2((float)i, (float)j);
                        float2 o = Hash22(n + g);
                        float2 r = g + o - f;
                        float d = dot(r, r);
                        if (d < md)
                        {
                            md = d;
                            mr = r;
                            mg = g;
                            cellId = o.x;
                        }
                    }
                }

                md = 8.0;
                [unroll]
                for (int j2 = -1; j2 <= 1; j2++)
                {
                    [unroll]
                    for (int i2 = -1; i2 <= 1; i2++)
                    {
                        float2 g = mg + float2((float)i2, (float)j2);
                        float2 o = Hash22(n + g);
                        float2 r = g + o - f;
                        float2 diff = r - mr;
                        float lenSq = dot(diff, diff);
                        if (lenSq > 0.00001)
                        {
                            float edgeDist = dot(0.5 * (mr + r), diff * rsqrt(lenSq));
                            md = min(md, edgeDist);
                        }
                    }
                }
                return md;
            }

            // Jagged domain-warped Voronoi fracture distance in 2D.
            float JaggedFracture2D(float2 p, out float cellId)
            {
                float2 warp = float2(
                    sin(p.y * 3.1 + 1.15) * 0.14 + sin(p.y * 7.3 - 0.6) * 0.05,
                    cos(p.x * 2.9 - 0.85) * 0.14 + cos(p.x * 6.7 + 1.4) * 0.05
                );
                return VoronoiEdgeDistance(p + warp, cellId);
            }

            // Triplanar organic fracture network locked to entity-local metric coordinates.
            void TriplanarFractures(float3 localPos, float3 localNormal, float scale, out float edgeDist, out float cellId)
            {
                float3 blend = abs(localNormal);
                blend = pow(blend, 3.0);
                blend /= max(dot(blend, float3(1.0, 1.0, 1.0)), 0.0001);

                float cx, cy, cz;
                float dx = JaggedFracture2D(localPos.zy * scale, cx);
                float dy = JaggedFracture2D(localPos.xz * scale + 3.7, cy);
                float dz = JaggedFracture2D(localPos.xy * scale - 2.3, cz);

                edgeDist = dx * blend.x + dy * blend.y + dz * blend.z;
                cellId = cx * blend.x + cy * blend.y + cz * blend.z;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 worldPosRaw = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));
                float3 entityPos = mul(_EntityInvPose, float4(worldPosRaw, 1.0)).xyz;
                float3 entityNormal = normalize(mul((float3x3)_EntityInvPose, normalWS));

                float t = _Time.y;
                float weakLvl = saturate(_WeakLevel);
                float weakW = (float)_WeakWeight;
                float capW = (float)_ActiveWeight;

                // Subtle shell inflation for both active capture shield and weak destabilization fissures.
                float capRipple = sin(worldPosRaw.y * 16.0 - t * (10.0 + _CaptureProgress * 18.0)) * 0.35 + 0.65;
                float capExtrude = _ShellExtrude * (0.65 + _CaptureProgress * 0.9 + (float)_StruggleFlash * 1.1) * capRipple * capW;

                float weakPulse = sin(entityPos.y * 11.0 - t * (4.5 + weakLvl * 7.0)) * 0.25 + 0.75;
                float weakExtrude = _ShellExtrude * (0.55 + weakLvl * 0.65 + (float)_WeakHitFlash * 1.15) * weakPulse * weakW;

                float extrude = max(capExtrude, weakExtrude);

                // Phase-desync horizontal glitch slices escalating cleanly across 1 -> 2 -> 3+ Weak stacks.
                float glitchStrength = 0.0;
                float3 glitchOffset = float3(0.0, 0.0, 0.0);
                if (weakW > 0.01)
                {
                    float glitchRate = lerp(6.0, 15.0, weakLvl);
                    float tick = floor(t * glitchRate);
                    float bandFreq = lerp(5.5, 11.5, weakLvl);
                    float bandId = floor(entityPos.y * bandFreq + Hash11(tick * 1.73) * 4.0);
                    float bandRand = Hash11(bandId * 17.31 + tick * 43.17);
                    float tickGate = Hash11(tick * 29.71 + 3.1);

                    // 1 stack: rare subtle micro-shiver; 2 stacks: periodic horizontal slices; 3+ stacks: frequent tearing.
                    float gateChance = lerp(0.18, 0.76, weakLvl);
                    float bandChance = lerp(0.16, 0.56, weakLvl);
                    float sliceActive = step(1.0 - gateChance, tickGate) * step(1.0 - bandChance, bandRand);

                    float dirSign = Hash11(bandId * 5.9 + tick * 13.7) > 0.5 ? 1.0 : -1.0;
                    float sliceAmp = lerp(0.010, 0.062, weakLvl * weakLvl) * (1.0 + (float)_WeakHitFlash * 0.85);

                    // Subtle continuous ghostly phase-hover at high stacks (2-3+).
                    float ghostHover = max(0.0, weakLvl - 0.35) * 0.022 * sin(t * 17.0 + entityPos.y * 8.0);

                    float3 viewDirRaw = GetWorldSpaceViewDir(worldPosRaw);
                    float3 screenRight = normalize(cross(float3(0.0, 1.0, 0.0), viewDirRaw) + float3(0.0001, 0.0, 0.0));
                    glitchOffset = screenRight * ((sliceActive * dirSign * sliceAmp + ghostHover) * weakW);
                    glitchStrength = saturate(sliceActive * (0.45 + 0.55 * weakLvl) + (float)_WeakHitFlash * 0.55);
                }

                float3 extrudedWS = worldPosRaw + normalWS * extrude + glitchOffset;

                output.positionWS = extrudedWS;
                output.normalWS = normalWS;
                output.viewDirWS = GetWorldSpaceViewDir(extrudedWS);
                output.entityPos = entityPos;
                output.entityNormal = entityNormal;
                output.glitchBand = (half)glitchStrength;
                output.positionCS = TransformWorldToHClip(extrudedWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_ActiveWeight <= 0.005h && _WeakWeight <= 0.005h) discard;

                float3 N = normalize(input.normalWS);
                float3 V = normalize(input.viewDirWS);
                float t = _Time.y;
                half NdotV = saturate(dot(N, V));

                half3 totalRgb = half3(0.0h, 0.0h, 0.0h);
                half totalAlpha = 0.0h;

                // -----------------------------------------------------------------
                // 1. ACTIVE CAPTURE OVERLAY (only while tethered: orange -> cyan hex shield)
                // -----------------------------------------------------------------
                half3 activeShieldColor = half3(0.18h, 0.82h, 0.95h);
                if (_ActiveWeight > 0.005h)
                {
                    float heightSpan = max(0.25, _BoundsMaxY - _BoundsMinY);
                    float heightNorm = saturate((input.positionWS.y - _BoundsMinY) / heightSpan);

                    float fillFront = lerp(0.18, 1.08, _CaptureProgress);
                    half belowFill = 1.0h - smoothstep(fillFront - 0.14, fillFront + 0.04, heightNorm);
                    half waveFront = exp(-abs(heightNorm - fillFront) * 18.0);

                    half fresnel = pow(1.0h - NdotV, 2.25h);

                    float3 scrollPos = input.positionWS - float3(0.0, t * (0.35 + _CaptureProgress * 0.95), 0.0);
                    half hexLines = (half)TriplanarHexGrid(scrollPos, N, _HexScale);

                    float scan = 0.5 + 0.5 * sin(input.positionWS.y * 24.0 - t * (7.0 + _CaptureProgress * 16.0));
                    half scanBand = smoothstep(0.72, 0.99, scan) * 0.38h;

                    half3 midColor = half3(0.18h, 0.82h, 0.95h);
                    half p = (half)_CaptureProgress;
                    half3 shieldColor = p < 0.45h
                        ? lerp(_WarmColor.rgb, midColor, saturate(p / 0.45h))
                        : lerp(midColor, _ReadyColor.rgb, saturate((p - 0.45h) / 0.55h));
                    shieldColor = lerp(shieldColor, half3(0.85h, 1.0h, 1.0h) * 2.0h, _SurgeFlash);
                    shieldColor = lerp(shieldColor, half3(1.0h, 0.16h, 0.08h) * 2.1h, _StruggleFlash);
                    activeShieldColor = shieldColor;

                    half bodyLattice = hexLines * (0.24h + 0.76h * belowFill) * (0.40h + 0.60h * fresnel + 0.30h * p);
                    half rimGlow = fresnel * (0.62h + 0.68h * belowFill + 0.38h * p);
                    half leadingGlow = waveFront * (0.60h + 0.50h * hexLines);

                    half intensity = saturate(rimGlow * 0.75h + bodyLattice * 1.15h + leadingGlow * 1.05h + scanBand * belowFill * 0.8h);

                    half3 hotEdgeTint = shieldColor * (leadingGlow * 0.45h + fresnel * p * 0.25h);
                    totalRgb += shieldColor * intensity * (1.15h + p * 0.65h) + hotEdgeTint;
                    totalAlpha = max(totalAlpha, saturate(intensity * _ActiveWeight * (0.58h + 0.34h * p)));
                }

                // -----------------------------------------------------------------
                // 2. WEAK DESTABILIZATION CRACKS + PHASE DESYNC (diegetic, zero UI)
                // -----------------------------------------------------------------
                if (_WeakWeight > 0.005h)
                {
                    float weakLvl = saturate(_WeakLevel);
                    float3 ePos = input.entityPos;
                    float3 eNorm = normalize(input.entityNormal);

                    // Primary jagged Voronoi fault lines locked solidly to the monster's body.
                    float edgeDist;
                    float cellId;
                    TriplanarFractures(ePos, eNorm, _CrackScale, edgeDist, cellId);

                    // Expiring soon: unstable dying-signal stutter & narrowing fissures.
                    float expireFlicker = 1.0;
                    float widthShrink = 1.0;
                    if (_WeakExpiring > 0.05h)
                    {
                        float stutterA = sin(t * 28.0) * 0.5 + 0.5;
                        float stutterB = Hash11(floor(t * 14.0) * 19.37);
                        float flick = lerp(0.18, 1.0, saturate(stutterA * 0.55 + step(0.42, stutterB) * 0.65));
                        expireFlicker = lerp(1.0, flick, (float)_WeakExpiring);
                        widthShrink = lerp(1.0, 0.66, (float)_WeakExpiring);
                    }

                    // Spatial coverage grows unmistakably across 1 -> 2 -> 3+ stacks.
                    // 1 stack (~0.33): sparse localized fractures (~42% patches);
                    // 2 stacks (~0.67): branching body-wide fissures (~80%);
                    // 3+ stacks (1.0): full-body shattering (100%).
                    float spatialPatch = 0.5 + 0.5 * sin(ePos.x * 2.4 + ePos.y * 1.9 - ePos.z * 2.1 + cellId * 5.2);
                    float patchThreshold = lerp(0.56, -0.05, weakLvl);
                    half coverageMask = (half)smoothstep(patchThreshold - 0.14, patchThreshold + 0.14, spatialPatch);
                    half weakFresnel = pow(1.0h - NdotV, 2.5h);
                    coverageMask = saturate(coverageMask + weakFresnel * (0.28h + 0.35h * (half)weakLvl) + _WeakHitFlash);

                    // Primary crack outer glow + razor-sharp incandescent inner rift core.
                    float glowWidth = lerp(0.064, 0.175, weakLvl) * widthShrink * (1.0 + (float)_WeakHitFlash * 0.45);
                    float coreWidth = lerp(0.016, 0.058, weakLvl) * widthShrink * (1.0 + (float)_WeakHitFlash * 0.55);

                    half crackGlow = (1.0h - (half)smoothstep(0.0, glowWidth, edgeDist)) * coverageMask;
                    half crackCore = (1.0h - (half)smoothstep(0.0, coreWidth, edgeDist)) * coverageMask;

                    // Secondary fine spiderweb splintering emerging around faults at 2-3+ stacks.
                    float webNoise = abs(
                        sin(ePos.x * 13.5 + sin(ePos.y * 9.2 + ePos.z * 7.8)) *
                        cos(ePos.y * 12.0 + sin(ePos.z * 10.4 - ePos.x * 6.5))
                    );
                    half webMask = (1.0h - (half)smoothstep(0.0, 0.11, webNoise))
                        * (1.0h - (half)smoothstep(0.05, 0.30, edgeDist))
                        * (half)saturate((weakLvl - 0.35) / 0.65)
                        * coverageMask;

                    // Organic traveling destabilization pulse along the cracks.
                    float pulseWave = 0.78 + 0.22 * sin(t * lerp(3.6, 10.5, weakLvl) - ePos.y * 5.5 + cellId * 6.28);

                    // Phase-desync glitch scanline streak when a horizontal slice shears.
                    float fineScan = 0.5 + 0.5 * sin(input.positionWS.y * 64.0 + t * 44.0);
                    half glitchStreak = input.glitchBand * (0.24h + 0.36h * (half)fineScan + 0.45h * weakFresnel);

                    // Spectral violet-amethyst destabilization palette -> incandescent white-lavender core;
                    // while actively tethered, dampen weak layer so the crisp capture hex lattice stays sharp
                    // while glowing fault lines still read through it.
                    half tetherDamp = lerp(1.0h, 0.34h, _ActiveWeight);
                    half3 baseFractureCol = lerp(_WeakColor.rgb, activeShieldColor, _ActiveWeight * 0.35h);
                    half3 coreCol = lerp(_WeakCoreColor.rgb, half3(0.92h, 1.0h, 1.0h) * 1.45h, _ActiveWeight * 0.40h);
                    half3 glitchTint = lerp(half3(0.45h, 0.85h, 1.0h), _WeakColor.rgb * 1.35h, (half)fineScan);

                    // Rim scales clearly: subtle whisper at 1 stack, ghostly silhouette rim at 2-3+ stacks.
                    half rimStrength = weakFresnel * (half)lerp(0.15, 0.68, weakLvl);

                    half weakEnergy = (crackGlow * (0.68h + 0.62h * (half)weakLvl)
                        + webMask * 0.55h
                        + rimStrength * 0.58h) * (half)pulseWave;
                    weakEnergy += _WeakHitFlash * (crackGlow * 1.10h + weakFresnel * 0.80h);

                    half3 weakRgb = baseFractureCol * weakEnergy * (0.95h + 0.65h * (half)weakLvl)
                        + coreCol * (crackCore * (0.78h + 1.05h * (half)weakLvl + _WeakHitFlash * 1.15h))
                        + glitchTint * glitchStreak * (0.72h + 0.45h * (half)weakLvl);

                    weakRgb *= (half)expireFlicker * _WeakWeight * tetherDamp;

                    half weakAlpha = saturate((crackGlow * 0.78h + crackCore * 0.92h + webMask * 0.38h + rimStrength * 0.48h + glitchStreak * 0.55h)
                        * (half)expireFlicker * _WeakWeight * tetherDamp * (half)lerp(0.55, 0.95, weakLvl));

                    totalRgb += weakRgb;
                    totalAlpha = max(totalAlpha, weakAlpha);
                }

                if (totalAlpha <= 0.005h) discard;
                return half4(totalRgb, totalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
