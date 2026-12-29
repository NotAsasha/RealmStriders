Shader "Game/Post Processing/Grunge Horror Camera"
{
    Properties
    {
        [Header(Retro CRT Screen)]
        _BaseVirtualHeight ("Base Virtual Height (px)", Range(240.0, 1080.0)) = 720.0
        _DreadVirtualHeight ("Dread Virtual Height (px)", Range(180.0, 720.0)) = 420.0
        _PixelBlend ("Retro Pixel Snap Blend", Range(0.0, 1.0)) = 0.28
        _EdgeFocus ("Edge-Only Focus", Range(0.0, 1.0)) = 0.72

        [Header(Subtle PS1 PS2 Bayer Dithering)]
        _BaseColorLevels ("Base Color Levels", Range(8.0, 64.0)) = 32.0
        _DreadColorLevels ("Dread Color Levels", Range(6.0, 32.0)) = 16.0
        _DitherStrength ("Bayer 4x4 Dither Strength", Range(0.0, 1.5)) = 0.38
        _DreadDitherBoost ("Dread Dither Boost", Range(0.0, 1.2)) = 0.42

        [Header(Authentic NTSC VHS Signal)]
        _ChromaBleedStrength ("YIQ Chroma Bleed Strength", Range(0.0, 1.0)) = 0.58
        _ChromaBleedPx ("YIQ Chroma Smear (px @1080p)", Range(0.5, 8.0)) = 2.6
        _LumaRinging ("VCR Luma Edge Ringing", Range(0.0, 0.5)) = 0.14
        _LinePhaseCrawl ("NTSC Line Phase Crawl", Range(0.0, 0.06)) = 0.012
        _HeadSwitchHeight ("VHS Head-Switch Band Height", Range(0.0, 0.04)) = 0.009
        _HeadSwitchStrength ("VHS Head-Switch Jitter", Range(0.0, 0.08)) = 0.016
        _DropoutStrength ("Magnetic Tape Dropouts", Range(0.0, 1.0)) = 0.35

        [Header(Vidicon Tube Highlight Halation)]
        _HalationStrength ("Highlight Halation Strength", Range(0.0, 1.2)) = 0.32
        _HalationThreshold ("Halation Luma Threshold", Range(0.4, 2.0)) = 0.78
        _HalationTint ("Halation Warm Tint", Color) = (1.0, 0.48, 0.28, 1.0)

        [Header(Archival Film and Tape Color Grade)]
        _Exposure ("Exposure", Range(0.75, 1.25)) = 1.01
        _Contrast ("Contrast", Range(0.9, 1.4)) = 1.07
        _ShadowCrush ("Shadow Depth", Range(0.0, 0.15)) = 0.016
        _Desaturation ("Base Desaturation", Range(0.0, 0.6)) = 0.09
        _DreadDesaturation ("Dread Extra Desaturation", Range(0.0, 0.55)) = 0.24
        _ShadowTint ("Shadow Tint", Color) = (0.93, 0.98, 0.99, 1.0)
        _HighlightTint ("Highlight Tint", Color) = (1.03, 1.00, 0.94, 1.0)

        [Header(CRT Lens Vignette and Scanlines)]
        _Curvature ("CRT Lens Curvature", Range(0.0, 0.14)) = 0.022
        _BaseVignette ("Base Vignette", Range(0.0, 0.65)) = 0.19
        _DreadVignetteBoost ("Dread Vignette Surge", Range(0.0, 0.55)) = 0.28
        _ScanlineStrength ("CRT Scanline Strength", Range(0.0, 0.45)) = 0.17
        _CenterScanlineRatio ("Center Scanline Visibility", Range(0.0, 0.6)) = 0.20
        _DreadScanlineBoost ("Dread Edge Scanlines", Range(0.0, 0.40)) = 0.15
        _ScanlineEdgeStart ("Scanline Edge Start", Range(0.15, 1.0)) = 0.42
        _GrainStrength ("Shadow CCD Luma Grain", Range(0.0, 0.15)) = 0.036
        _ChromaGrainStrength ("Shadow CCD Chroma Speckles", Range(0.0, 0.15)) = 0.028
        _DreadGrainBoost ("Dread Grain Surge", Range(0.0, 0.18)) = 0.055
        _RetroFPS ("Stepped Analog Clock FPS", Range(4.0, 30.0)) = 12.0

        [Header(Enemy Proximity Dread)]
        _BaseChromaPx ("Base Edge Chroma (px @1080p)", Range(0.0, 5.0)) = 0.70
        _DreadChromaPx ("Dread Radial Chroma (px @1080p)", Range(0.0, 18.0)) = 6.5
        _DreadTearStrength ("Dread VHS Tracking Tears", Range(0.0, 1.0)) = 0.58
        _DreadFlicker ("Dread Voltage Flicker", Range(0.0, 0.30)) = 0.07
        _DreadEdgeColor ("Dread Edge Tint", Color) = (0.24, 0.025, 0.03, 1.0)

        [Header(Death Temporal Datamosh)]
        _DatamoshBlockPx ("Datamosh Macroblock Size (px @1080p)", Range(8.0, 48.0)) = 22.0
        _DatamoshDrift ("Datamosh P-Frame Melt Drift", Range(0.0, 4.0)) = 1.35
        _DatamoshChromaCorrupt ("Datamosh YUV Chroma Corruption", Range(0.0, 1.0)) = 0.58

        [Header(Enemy Censor Mosaic)]
        _BodyBlockMinPx ("Censor Body Far (px @1080p)", Range(1.5, 16.0)) = 2.8
        _BodyBlockMaxPx ("Censor Body Close (px @1080p)", Range(3.0, 28.0)) = 6.5
        _HeavyBlockMinPx ("Censor Heavy Far (px @1080p)", Range(2.5, 24.0)) = 4.5
        _HeavyBlockMaxPx ("Censor Heavy Close (px @1080p)", Range(6.0, 48.0)) = 18.0
        _CensorJitterFPS ("Censor Stepped FPS", Range(2.0, 30.0)) = 10.0
        _CensorBodyLevels ("Censor Body Color Levels", Range(6.0, 48.0)) = 24.0
        _CensorHeavyLevels ("Censor Heavy Color Levels", Range(4.0, 32.0)) = 14.0
        _CensorDither ("Censor Bayer Dither", Range(0.0, 1.5)) = 0.45
        _CensorGridSeam ("Censor Heavy Grid Seam", Range(0.0, 0.35)) = 0.10
        _CensorChromaPx ("Censor Chroma Split (px @1080p)", Range(0.0, 10.0)) = 1.8
        _CensorChromaBlend ("Censor Chroma Blend", Range(0.0, 1.0)) = 0.35
        _CensorTearStrength ("Censor Horizontal Glitch", Range(0.0, 1.0)) = 0.30
        _CensorRedactDensity ("Censor Redacted Block Chance", Range(0.0, 0.40)) = 0.06
        _CensorRedactColor ("Censor Redacted Tint (sRGB)", Color) = (0.05, 0.025, 0.03, 1.0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        ZWrite Off
        ZTest Always
        Cull Off
        Blend Off

        Pass
        {
            Name "GrungeHorrorCameraUnified"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D_X(_EnemyCensorMaskTex);
            TEXTURE2D_X_FLOAT(_EnemySceneDepthTex);
            TEXTURE2D_X(_DatamoshHistoryTex);
            float4 _EnemyDepthScaleBias;

            float _ProximityDread;
            float _ProximityHeartbeat;
            float _EnemyCensorActive;
            float _EnableCensorEdgeBleed;
            float _LiteMode;
            float _UserGrainEnabled;
            float _DeathDatamosh;
            float _DeathDatamoshTime;
            float _DeathDatamoshActive;

            CBUFFER_START(UnityPerMaterial)
                float _BaseVirtualHeight;
                float _DreadVirtualHeight;
                float _PixelBlend;
                float _EdgeFocus;

                float _BaseColorLevels;
                float _DreadColorLevels;
                float _DitherStrength;
                float _DreadDitherBoost;

                float _ChromaBleedStrength;
                float _ChromaBleedPx;
                float _LumaRinging;
                float _LinePhaseCrawl;
                float _HeadSwitchHeight;
                float _HeadSwitchStrength;
                float _DropoutStrength;

                float _HalationStrength;
                float _HalationThreshold;
                half4 _HalationTint;

                float _Exposure;
                float _Contrast;
                float _ShadowCrush;
                float _Desaturation;
                float _DreadDesaturation;
                half4 _ShadowTint;
                half4 _HighlightTint;

                float _Curvature;
                float _BaseVignette;
                float _DreadVignetteBoost;
                float _ScanlineStrength;
                float _CenterScanlineRatio;
                float _DreadScanlineBoost;
                float _ScanlineEdgeStart;
                float _GrainStrength;
                float _ChromaGrainStrength;
                float _DreadGrainBoost;
                float _RetroFPS;

                float _BaseChromaPx;
                float _DreadChromaPx;
                float _DreadTearStrength;
                float _DreadFlicker;
                half4 _DreadEdgeColor;

                float _DatamoshBlockPx;
                float _DatamoshDrift;
                float _DatamoshChromaCorrupt;

                float _BodyBlockMinPx;
                float _BodyBlockMaxPx;
                float _HeavyBlockMinPx;
                float _HeavyBlockMaxPx;
                float _CensorJitterFPS;
                float _CensorBodyLevels;
                float _CensorHeavyLevels;
                float _CensorDither;
                float _CensorGridSeam;
                float _CensorChromaPx;
                float _CensorChromaBlend;
                float _CensorTearStrength;
                float _CensorRedactDensity;
                half4 _CensorRedactColor;
            CBUFFER_END

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float Hash13(float3 p3)
            {
                p3 = frac(p3 * 0.1031);
                p3 += dot(p3, p3.zyx + 31.32);
                return frac((p3.x + p3.y) * p3.z);
            }

            float3 RGBtoYIQ(float3 c)
            {
                return float3(
                    0.299000 * c.r + 0.587000 * c.g + 0.114000 * c.b,
                    0.595716 * c.r - 0.274453 * c.g - 0.321263 * c.b,
                    0.211456 * c.r - 0.522591 * c.g + 0.311135 * c.b
                );
            }

            float3 YIQtoRGB(float3 yiq)
            {
                return float3(
                    yiq.x + 0.9563 * yiq.y + 0.6210 * yiq.z,
                    yiq.x - 0.2721 * yiq.y - 0.6474 * yiq.z,
                    yiq.x - 1.1070 * yiq.y + 1.7046 * yiq.z
                );
            }

            float3 LinearToSrgbFast(float3 c)
            {
                return pow(saturate(c), 1.0 / 2.2);
            }

            float3 ExtractHalation(float3 linearRgb, float threshold)
            {
                float lum = dot(linearRgb, float3(0.2126, 0.7152, 0.0722));
                float excess = max(lum - threshold, 0.0);
                // Soft knee so very bright HDR lights bloom gracefully without harsh clipping
                float softExcess = excess / (1.0 + excess * 0.45);
                return linearRgb * (softExcess / max(lum, 1e-4));
            }

            float Bayer4x4(int2 p)
            {
                static const float bayer[16] =
                {
                     0.0 / 16.0,  8.0 / 16.0,  2.0 / 16.0, 10.0 / 16.0,
                    12.0 / 16.0,  4.0 / 16.0, 14.0 / 16.0,  6.0 / 16.0,
                     3.0 / 16.0, 11.0 / 16.0,  1.0 / 16.0,  9.0 / 16.0,
                    15.0 / 16.0,  7.0 / 16.0, 13.0 / 16.0,  5.0 / 16.0
                };
                int x = p.x & 3;
                int y = p.y & 3;
                return bayer[y * 4 + x] - 0.5;
            }

            float2 ToBlitUV(float2 viewportUV)
            {
                float2 halfTexel = _BlitTexture_TexelSize.xy * 0.5;
                float2 limit = _BlitScaleBias.xy + _BlitScaleBias.zw;
                float2 uv = viewportUV * _BlitScaleBias.xy + _BlitScaleBias.zw;
                return clamp(uv, _BlitScaleBias.zw + halfTexel, limit - halfTexel);
            }

            half4 ReadViewportColor(float2 viewportUV)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, ToBlitUV(viewportUV), 0);
            }

            half4 ReadDatamoshHistory(float2 viewportUV)
            {
                float2 clamped = clamp(viewportUV, float2(0.001, 0.001), float2(0.999, 0.999));
                return SAMPLE_TEXTURE2D_X_LOD(_DatamoshHistoryTex, sampler_LinearClamp, clamped, 0);
            }

            // True temporal MPEG P-frame datamoshing: smears coherent macroblock clusters from the frozen
            // feedback buffer with cascading downward melt, horizontal slice shears, and localized YUV faults.
            float3 ApplyDeathDatamosh(float2 uv, float3 liveLinear, float mosh, float moshTime, float resScale)
            {
                float2 screenPx = uv * _ScreenParams.xy;
                float tStep = floor(moshTime * 12.0);

                // Coherent macroblock grid with larger horizontal/vertical MPEG strips
                float baseBlock = max(_DatamoshBlockPx * resScale, 8.0);
                float2 blockCoord = floor(screenPx / baseBlock);
                float2 clusterCoord = floor(blockCoord / float2(3.0, 2.0));

                float hCluster = Hash12(clusterCoord * 1.91 + float2(7.3, 13.7));
                float hBlock = Hash12(blockCoord * 2.37 + float2(tStep * 0.15, 5.1));
                float hSlice = Hash12(float2(floor(blockCoord.y * 0.5) * 3.17, floor(moshTime * 5.0)));

                // Coherent horizontal MPEG slice tear on occasional macroblock rows
                float isTornSlice = step(1.0 - 0.18 * mosh, hSlice);
                float sliceShiftX = isTornSlice * ((Hash12(float2(blockCoord.y * 5.3, tStep * 0.5)) - 0.5) * 2.0 * baseBlock * 3.8);

                // Cascading P-frame motion vector: strong coherent downward melt + subtle diagonal head-fall shear
                float2 fromCenter = uv - 0.5;
                float colSpeed = 0.55 + 1.35 * hCluster + 0.45 * sin(blockCoord.x * 0.35 + moshTime * 2.2);
                float2 driftDir = float2(
                    (hCluster - 0.5) * 1.15 + fromCenter.x * 0.55 + sin(moshTime * 2.4 + blockCoord.y * 0.25) * 0.35,
                    colSpeed + fromCenter.y * 0.25 // positive Y samples ABOVE -> thick downward cascading melt!
                );

                float2 motionPx = (driftDir * baseBlock * 0.36 * _DatamoshDrift * mosh) + float2(sliceShiftX, 0.0);
                float2 histUV = uv + motionPx / _ScreenParams.xy;

                // Block-snapped P-frame macroblock displacement on smeared clusters
                if (hCluster < 0.45 * mosh)
                {
                    float2 snappedPx = (floor((histUV * _ScreenParams.xy) / baseBlock) + 0.5) * baseBlock;
                    histUV = snappedPx / _ScreenParams.xy;
                }

                float3 histLinear = ReadDatamoshHistory(histUV).rgb;

                // High temporal persistence (I-frame dropped!) with selective high-motion live punch-through
                float liveLum = dot(liveLinear, float3(0.2126, 0.7152, 0.0722));
                float histLum = dot(histLinear, float3(0.2126, 0.7152, 0.0722));
                float motionDelta = abs(liveLum - histLum);
                float liveBreakthrough = smoothstep(0.24, 0.75, motionDelta) * 0.24 + step(0.94, hBlock) * 0.28;
                float persistence = saturate(lerp(0.72, 0.965, mosh) * (1.0 - liveBreakthrough * 0.60));

                float3 moshLinear = lerp(liveLinear, histLinear, persistence);

                // Localized MPEG YUV chroma fault ONLY along torn slices or lit/smeared macroblocks (never random black confetti!)
                float contentMask = smoothstep(0.035, 0.22, max(liveLum, histLum));
                float faultZone = saturate(isTornSlice * 0.85 + step(0.86, hCluster) * contentMask);
                if (_DatamoshChromaCorrupt > 0.01 && faultZone > 0.15)
                {
                    float3 s = pow(saturate(moshLinear), 1.0 / 2.2);
                    float3 yiq = RGBtoYIQ(s);
                    // Coarse DCT luma stepping + authentic MPEG chroma shift inside the torn slice
                    yiq.x = floor(yiq.x * 10.0 + 0.5) / 10.0;
                    float shiftDir = (hSlice > 0.5) ? 1.0 : -1.0;
                    yiq.y = clamp(yiq.y * 1.25 + shiftDir * 0.18 * _DatamoshChromaCorrupt * contentMask, -0.5, 0.5);
                    yiq.z = clamp(yiq.z * 1.30 - shiftDir * 0.14 * _DatamoshChromaCorrupt * contentMask, -0.5, 0.5);
                    moshLinear = lerp(moshLinear, pow(saturate(YIQtoRGB(yiq)), 2.2), faultZone * 0.78);
                }

                // Subtle dark crimson-noir decay closing in around the edges during death
                float2 c = uv * 2.0 - 1.0;
                float edgeDecay = smoothstep(0.45, 1.35, dot(c, c)) * mosh;
                moshLinear = lerp(moshLinear, moshLinear * float3(0.72, 0.14, 0.14), edgeDecay * 0.50);

                return lerp(liveLinear, moshLinear, smoothstep(0.0, 0.16, mosh));
            }

            half4 ReadCensorMask(float2 viewportUV)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_EnemyCensorMaskTex, sampler_PointClamp, ToBlitUV(viewportUV), 0);
            }

            float2 ResolveMaskSafeViewportUV(float2 candidateUV, float2 fallbackUV, float minHeavy)
            {
                half4 m0 = ReadCensorMask(candidateUV);
                if (m0.r > 0.01h && m0.g >= (half)minHeavy)
                    return candidateUV;

                float2 midUV = lerp(fallbackUV, candidateUV, 0.5);
                half4 m1 = ReadCensorMask(midUV);
                if (m1.r > 0.01h && m1.g >= (half)minHeavy)
                    return midUV;

                return fallbackUV;
            }

            // Evaluates enemy censorship inline in the same fullscreen pass (saves a full RT read+write).
            bool TryApplyEnemyCensor(
                float2 viewportUV,
                float resScale,
                bool liteMode,
                out float3 censoredLinear,
                out float censorStrength,
                out float alpha)
            {
                censoredLinear = 0.0;
                censorStrength = 0.0;
                alpha = 1.0;

                half4 mask = ReadCensorMask(viewportUV);
                float2 screenPx = viewportUV * _ScreenParams.xy;
                float cFps = max(_CensorJitterFPS, 1.0);
                float tStep = floor(_Time.y * cFps) / cFps;

                float2 anchorUV = viewportUV;

                // Optional close-range square border expansion (HighFidelity only; skipped on Balanced/Performant).
                UNITY_BRANCH
                if (!liteMode && _EnableCensorEdgeBleed > 0.5 && mask.r <= 0.01h)
                {
                    float probeBlockPx = lerp(_HeavyBlockMinPx, _HeavyBlockMaxPx, 0.45) * resScale;
                    float2 probeJitter = (float2(Hash12(float2(tStep, 1.7)), Hash12(float2(tStep, 9.3))) - 0.5) * probeBlockPx * 0.20;
                    float2 probeCell = floor((screenPx + probeJitter) / max(probeBlockPx, 1.0));
                    float2 probeCenterPx = (probeCell + 0.5) * probeBlockPx - probeJitter;
                    float2 probeUV = probeCenterPx / _ScreenParams.xy;
                    half4 coarseMask = ReadCensorMask(probeUV);

                    if (coarseMask.g > 0.60h && coarseMask.b > 0.55h)
                    {
                        float2 pixDepthUV = saturate(viewportUV) * _EnemyDepthScaleBias.xy + _EnemyDepthScaleBias.zw;
                        float2 probeDepthUV = saturate(probeUV) * _EnemyDepthScaleBias.xy + _EnemyDepthScaleBias.zw;
                        float rawPixDepth = SAMPLE_TEXTURE2D_X_LOD(_EnemySceneDepthTex, sampler_PointClamp, UnityStereoTransformScreenSpaceTex(pixDepthUV), 0).r;
                        float rawProbeDepth = SAMPLE_TEXTURE2D_X_LOD(_EnemySceneDepthTex, sampler_PointClamp, UnityStereoTransformScreenSpaceTex(probeDepthUV), 0).r;
                        float pixEyeDepth = LinearEyeDepth(rawPixDepth, _ZBufferParams);
                        float probeEyeDepth = LinearEyeDepth(rawProbeDepth, _ZBufferParams);
                        if (pixEyeDepth >= probeEyeDepth - 0.04)
                        {
                            mask = coarseMask;
                            anchorUV = probeUV;
                        }
                    }
                }

                if (mask.r <= 0.004h)
                    return false;

                censorStrength = mask.r;
                float heavy = mask.g;
                float closeness = mask.b;
                float heat = mask.a;

                float distT = closeness * closeness;
                float bodyPx = lerp(_BodyBlockMinPx, _BodyBlockMaxPx, distT);
                float heavyPx = lerp(_HeavyBlockMinPx, _HeavyBlockMaxPx, distT) + heat * (3.5 * distT);
                float blockPx = lerp(bodyPx, heavyPx, heavy) * resScale;

                if (!liteMode)
                {
                    float2 superCell = floor(screenPx / max(blockPx * 2.0, 2.0));
                    float macroRoll = Hash13(float3(superCell, tStep * 3.7));
                    if (macroRoll < lerp(0.02, 0.14, heavy) + heat * 0.10)
                        blockPx *= 1.4;
                }

                float tearPx = 0.0;
                if (!liteMode && _CensorTearStrength > 0.001)
                {
                    float sliceY = floor(screenPx.y / max(blockPx * 1.25, 2.0));
                    float sliceRoll = Hash12(float2(sliceY * 1.37, tStep * 11.3));
                    if (sliceRoll < _CensorTearStrength * (0.02 + heavy * 0.14 + heat * 0.18))
                    {
                        float tearDir = (Hash12(float2(sliceY * 7.1, tStep * 5.9)) - 0.5) * 2.0;
                        tearPx = tearDir * blockPx * (0.6 + heavy * 1.0 + heat * 0.9);
                    }
                }

                float2 gridOffset = (float2(Hash12(float2(tStep, 1.7)), Hash12(float2(tStep, 9.3))) - 0.5)
                    * blockPx * (heavy * 0.28 + heat * 0.20);

                float2 shiftedPx = screenPx + float2(tearPx, 0.0) + gridOffset;
                float2 cellF = shiftedPx / max(blockPx, 1.0);
                float2 cellCoord = floor(cellF);
                float2 cellFrac = frac(cellF);
                float2 snappedPx = (cellCoord + 0.5) * blockPx - gridOffset;
                float2 snappedUV = snappedPx / _ScreenParams.xy;

                float minHeavyReq = (heavy > 0.55) ? 0.45 : 0.0;
                float2 sampleUV = ResolveMaskSafeViewportUV(snappedUV, anchorUV, minHeavyReq);

                half4 centerSample = ReadViewportColor(sampleUV);
                alpha = centerSample.a;
                float3 colLinear = centerSample.rgb;

                // Conditional chroma split inside heavy censored parts (skipped on LiteMode and when split ~ 0).
                if (!liteMode)
                {
                    float splitPx = _CensorChromaPx * (0.25 + heavy * 0.75 + heat * 0.55) * resScale;
                    if (splitPx > 0.35 && _CensorChromaBlend > 0.01)
                    {
                        float splitU = splitPx / _ScreenParams.x;
                        float2 uvR = ResolveMaskSafeViewportUV(sampleUV + float2(splitU, 0.0), sampleUV, minHeavyReq);
                        float2 uvB = ResolveMaskSafeViewportUV(sampleUV - float2(splitU, 0.0), sampleUV, minHeavyReq);
                        float3 splitCol = float3(ReadViewportColor(uvR).r, colLinear.g, ReadViewportColor(uvB).b);
                        colLinear = lerp(colLinear, splitCol, _CensorChromaBlend * (0.35 + heavy * 0.65));
                    }
                }

                float3 hdrExcess = max(colLinear - 1.0, 0.0);
                float3 srgb = pow(saturate(colLinear), 1.0 / 2.2);

                float maxChan = max(srgb.r, max(srgb.g, srgb.b));
                float minChan = min(srgb.r, min(srgb.g, srgb.b));
                float sat = (maxChan > 0.001) ? (maxChan - minChan) / maxChan : 0.0;
                float vfxPreserve = smoothstep(0.60, 0.95, maxChan) * smoothstep(0.35, 0.75, sat);

                if (!liteMode)
                {
                    float ditherStepPx = max(blockPx * 0.5, 3.0 * resScale);
                    int2 ditherCoord = int2(floor(shiftedPx / ditherStepPx));
                    float bayer = Bayer4x4(ditherCoord);
                    float levels = max(lerp(_CensorBodyLevels, _CensorHeavyLevels, heavy) - heat * 2.0, 6.0);
                    srgb = floor(saturate(srgb + bayer * _CensorDither / levels) * levels + 0.5) / levels;

                    float edgeLine = step(0.92, max(cellFrac.x, cellFrac.y));
                    srgb *= 1.0 - edgeLine * _CensorGridSeam * smoothstep(0.45, 0.85, heavy);
                }

                float redactZone = smoothstep(0.55, 0.88, heavy);
                if (redactZone > 0.01 && _CensorRedactDensity > 0.001)
                {
                    float cellHash = Hash13(float3(cellCoord, tStep * 7.3));
                    float chance = (_CensorRedactDensity + heat * 0.08) * redactZone;
                    if (cellHash < chance)
                    {
                        float3 deadBlock = _CensorRedactColor.rgb;
                        if (cellHash < chance * 0.30)
                            deadBlock += float3(0.18, 0.015, 0.02);
                        srgb = lerp(saturate(deadBlock), srgb, vfxPreserve * 0.6);
                    }
                }

                censoredLinear = pow(saturate(srgb), 2.2) + hdrExcess;
                return true;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 rawUV = input.texcoord;
                float2 viewportUV = (rawUV - _BlitScaleBias.zw) / max(_BlitScaleBias.xy, 0.0001);

                float dread = saturate(_ProximityDread);
                float pulse = saturate(_ProximityHeartbeat);
                float dreadPulse = saturate(dread * (0.84 + 0.26 * pulse));

                float fps = max(_RetroFPS, 2.0);
                float tStep = floor(_Time.y * fps) / fps;
                float tGrain = floor(_Time.y * (fps * 1.5)) / (fps * 1.5);
                float resScale = max(_ScreenParams.y / 1080.0, 0.5);

                float2 centered = viewportUV * 2.0 - 1.0;
                float r2 = dot(centered, centered);

                // ── LITE MODE (Performant Tier): minimal samples, zero curvature/chroma/Bayer overhead ──
                UNITY_BRANCH
                if (_LiteMode > 0.5)
                {
                    float tearX = 0.0;
                    if (dread > 0.12 && _DreadTearStrength > 0.001)
                    {
                        float bandY = floor(viewportUV.y * 28.0);
                        float bandRoll = Hash12(float2(bandY * 1.73, tStep * 9.7));
                        if (bandRoll < _DreadTearStrength * dread * dread * 0.22)
                        {
                            float dir = (Hash12(float2(bandY * 5.31, tStep * 3.13)) - 0.5) * 2.0;
                            tearX = dir * (0.005 + dreadPulse * 0.018);
                        }
                    }

                    float2 liteUV = viewportUV + float2(tearX, 0.0);
                    half4 baseSample = ReadViewportColor(liteUV);
                    float3 colLinear = baseSample.rgb;

                    UNITY_BRANCH
                    if (_EnemyCensorActive > 0.5)
                    {
                        float3 censoredLinear;
                        float censorStrength;
                        float cAlpha;
                        if (TryApplyEnemyCensor(liteUV, resScale, true, censoredLinear, censorStrength, cAlpha))
                        {
                            colLinear = lerp(colLinear, censoredLinear, censorStrength);
                        }
                    }

                    if (dread > 0.04)
                    {
                        float vigDist = length(centered * float2(0.88, 1.0));
                        float vigMask = smoothstep(lerp(0.72, 0.46, dreadPulse), lerp(1.52, 1.18, dreadPulse), vigDist);
                        float vigAmount = saturate(_BaseVignette * 0.6 + _DreadVignetteBoost * dreadPulse);
                        colLinear *= 1.0 - vigMask * vigAmount;

                        float edgeDread = smoothstep(0.62, 1.32, vigDist) * dreadPulse;
                        float3 dreadTintLinear = pow(saturate(_DreadEdgeColor.rgb), 2.2);
                        colLinear = lerp(colLinear, dreadTintLinear * (0.55 + 0.65 * pulse), edgeDread * 0.34);
                    }

                    UNITY_BRANCH
                    if (_DeathDatamoshActive > 0.5)
                    {
                        colLinear = ApplyDeathDatamosh(liteUV, colLinear, saturate(_DeathDatamosh), _DeathDatamoshTime, resScale);
                    }

                    return half4((half3)colLinear, baseSample.a);
                }

                // ── FULL / BALANCED MODE ──
                float curveAmount = _Curvature * (1.0 + dreadPulse * 1.15);
                float2 curvedCentered = centered * (1.0 + curveAmount * r2);
                float2 curvedUV = curvedCentered * 0.5 + 0.5;

                float outOfBounds = step(curvedUV.x, 0.0) + step(1.0, curvedUV.x) + step(curvedUV.y, 0.0) + step(1.0, curvedUV.y);
                if (outOfBounds > 0.5)
                    return half4(0.0h, 0.0h, 0.0h, 1.0h);

                float aspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
                float virtualH = lerp(_BaseVirtualHeight, _DreadVirtualHeight, dreadPulse * dreadPulse);
                float2 virtualRes = float2(max(virtualH * aspect, 64.0), max(virtualH, 64.0));

                // 1) VHS Head-Switching Noise strictly along the bottom 6–14 scanlines (UV.y near 0 in Unity)
                float headSwitchMask = 0.0;
                float headSwitchOffsetX = 0.0;
                float headHeight = _HeadSwitchHeight * (1.0 + dreadPulse * 1.6);
                if (headHeight > 0.0005 && curvedUV.y < headHeight)
                {
                    headSwitchMask = smoothstep(headHeight, 0.0, curvedUV.y);
                    float hsRow = floor(curvedUV.y * virtualRes.y);
                    float hsJitter = (Hash12(float2(hsRow * 3.17, tGrain * 29.1)) - 0.5) * 2.0;
                    headSwitchOffsetX = hsJitter * headSwitchMask * _HeadSwitchStrength * (1.0 + dreadPulse * 1.8);
                }

                // 2) Enemy Proximity VHS Tracking Tears
                float tearOffsetX = headSwitchOffsetX;
                if (dread > 0.08 && _DreadTearStrength > 0.001)
                {
                    float bandY = floor(curvedUV.y * lerp(38.0, 24.0, dread));
                    float bandRoll = Hash12(float2(bandY * 1.73, tStep * 9.7));
                    float tearProb = _DreadTearStrength * dread * dread * 0.28;
                    if (bandRoll < tearProb)
                    {
                        float dir = (Hash12(float2(bandY * 5.31, tStep * 3.13)) - 0.5) * 2.0;
                        tearOffsetX += dir * (0.005 + dreadPulse * 0.022);
                    }

                    float fineDread = smoothstep(0.45, 1.0, dread);
                    float fineRow = floor(curvedUV.y * virtualRes.y * 0.5);
                    float fineNoise = (Hash12(float2(fineRow, tGrain * 17.3)) - 0.5) * 2.0;
                    tearOffsetX += fineNoise * fineDread * 0.003 * (0.35 + 0.65 * r2);
                }

                float2 workingUV = curvedUV + float2(tearOffsetX, 0.0);
                float2 snappedUV = (floor(workingUV * virtualRes) + 0.5) / virtualRes;
                float edgeMask = smoothstep(0.28, 1.18, r2);
                float screenEffectWeight = lerp(1.0, edgeMask, _EdgeFocus * (1.0 - dreadPulse * 0.45));
                float2 sampleUV = lerp(workingUV, snappedUV, saturate((_PixelBlend + dread * 0.32) * screenEffectWeight));

                half4 centerSample = ReadViewportColor(sampleUV);
                float3 colLinear = centerSample.rgb;

                // 3) Shared 4-tap Horizontal Analog Kernel:
                //    Powers NTSC YIQ Chroma Bleed + VCR Luma Edge Ringing + Vidicon Highlight Halation in one go.
                float chromaBleedAmt = saturate(_ChromaBleedStrength * (1.0 + dreadPulse * 0.65));
                bool runAnalogKernel = chromaBleedAmt > 0.01 || _LumaRinging > 0.005 || _HalationStrength > 0.005;

                float3 halationAdd = 0.0;
                float lumaOvershoot = 0.0;

                UNITY_BRANCH
                if (runAnalogKernel)
                {
                    float tapNear = (_ChromaBleedPx * resScale) / _ScreenParams.x;
                    float tapFar = tapNear * 2.35;

                    float3 colL1 = ReadViewportColor(sampleUV - float2(tapNear, 0.0)).rgb;
                    float3 colR1 = ReadViewportColor(sampleUV + float2(tapNear, 0.0)).rgb;
                    float3 colL2 = ReadViewportColor(sampleUV - float2(tapFar, 0.0)).rgb;
                    float3 colR2 = ReadViewportColor(sampleUV + float2(tapFar, 0.0)).rgb;

                    // Vidicon / Tube-Camera Horizontal Highlight Halation (evaluated in HDR linear space)
                    if (_HalationStrength > 0.005)
                    {
                        float3 exC = ExtractHalation(colLinear, _HalationThreshold);
                        float3 exL1 = ExtractHalation(colL1, _HalationThreshold);
                        float3 exR1 = ExtractHalation(colR1, _HalationThreshold);
                        float3 exL2 = ExtractHalation(colL2, _HalationThreshold);
                        float3 exR2 = ExtractHalation(colR2, _HalationThreshold);
                        // Slight rightward comet-tail bias mimicking 1980s tube camera horizontal lag
                        float3 halBlur = exL2 * 0.11 + exL1 * 0.22 + exC * 0.18 + exR1 * 0.29 + exR2 * 0.20;
                        halationAdd = halBlur * _HalationTint.rgb * (_HalationStrength * (1.0 + dreadPulse * 0.35));
                    }

                    // NTSC YIQ Chroma Subsampling & Rightward Bleed (in perceptual sRGB so colors stay physically accurate)
                    float3 sC = LinearToSrgbFast(colLinear);
                    float3 sL1 = LinearToSrgbFast(colL1);
                    float3 sR1 = LinearToSrgbFast(colR1);
                    float3 sR2 = LinearToSrgbFast(colR2);

                    float3 yiqC = RGBtoYIQ(sC);
                    float3 yiqL1 = RGBtoYIQ(sL1);
                    float3 yiqR1 = RGBtoYIQ(sR1);
                    float3 yiqR2 = RGBtoYIQ(sR2);

                    // VCR Horizontal Luma Ringing / Overshoot (free from L1 & R1)
                    if (_LumaRinging > 0.005)
                    {
                        float avgNeighborY = 0.5 * (yiqL1.x + yiqR1.x);
                        lumaOvershoot = clamp((yiqC.x - avgNeighborY) * _LumaRinging, -0.11, 0.11);
                    }

                    if (chromaBleedAmt > 0.01)
                    {
                        float2 smearedIQ = yiqC.yz * 0.36 + yiqL1.yz * 0.14 + yiqR1.yz * 0.30 + yiqR2.yz * 0.20;
                        float3 yiqBleed = float3(yiqC.x, lerp(yiqC.yz, smearedIQ, chromaBleedAmt));
                        float3 bleedSrgb = saturate(YIQtoRGB(yiqBleed));
                        float3 hdrTail = max(colLinear - 1.0, 0.0);
                        colLinear = pow(bleedSrgb, 2.2) + hdrTail;
                    }
                }

                // 4) Conditional Radial Lens Chromatic Aberration (outer lens edges & dread)
                float edgeFactor = smoothstep(0.30, 1.28, r2);
                float chromaPx = (_BaseChromaPx * edgeFactor + _DreadChromaPx * dreadPulse * (0.12 + 0.88 * edgeFactor)) * resScale;

                UNITY_BRANCH
                if (chromaPx > 0.15)
                {
                    float2 radialDir = (r2 > 0.0001) ? normalize(centered) : float2(1.0, 0.0);
                    float2 chromaOffset = radialDir * (chromaPx / _ScreenParams.xy);
                    colLinear.r = lerp(colLinear.r, ReadViewportColor(sampleUV + chromaOffset).r, 0.85);
                    colLinear.b = lerp(colLinear.b, ReadViewportColor(sampleUV - chromaOffset).b, 0.85);
                }

                // Add Vidicon highlight halation before censor/grade so hot lamps feel optically physical
                colLinear += halationAdd;

                // 5) Inline Enemy Censorship (single-pass merge — skipped when no censored enemy is visible)
                UNITY_BRANCH
                if (_EnemyCensorActive > 0.5)
                {
                    float3 censoredLinear;
                    float censorStrength;
                    float cAlpha;
                    if (TryApplyEnemyCensor(workingUV, resScale, false, censoredLinear, censorStrength, cAlpha))
                    {
                        colLinear = lerp(colLinear, censoredLinear, censorStrength);
                    }
                }

                // 5b) Temporal MPEG Death Datamoshing (0 ms when alive)
                UNITY_BRANCH
                if (_DeathDatamoshActive > 0.5)
                {
                    colLinear = ApplyDeathDatamosh(workingUV, colLinear, saturate(_DeathDatamosh), _DeathDatamoshTime, resScale);
                }

                float flickerDip = 1.0;
                if (dread > 0.45 && _DreadFlicker > 0.001)
                {
                    float fRoll = Hash12(float2(tGrain * 13.7, 4.2));
                    float fMask = smoothstep(0.45, 1.0, dread);
                    if (fRoll < 0.16 * fMask)
                        flickerDip = 1.0 - _DreadFlicker * fMask * (0.4 + 0.6 * fRoll * 5.0);
                }

                colLinear *= _Exposure * flickerDip;

                float3 hdrExcess = max(colLinear - 1.0, 0.0);
                float3 srgb = pow(saturate(colLinear), 1.0 / 2.2);

                // Apply VCR luma edge overshoot cleanly in perceptual space
                srgb = saturate(srgb + lumaOvershoot);

                float maxC = max(srgb.r, max(srgb.g, srgb.b));
                float minC = min(srgb.r, min(srgb.g, srgb.b));
                float sat = (maxC > 0.001) ? (maxC - minC) / maxC : 0.0;
                float emissivePreserve = smoothstep(0.68, 0.96, maxC) * smoothstep(0.28, 0.70, sat);

                float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                float desat = saturate(_Desaturation + _DreadDesaturation * dreadPulse) * (1.0 - emissivePreserve * 0.70);
                srgb = lerp(srgb, luma.xxx, desat);

                // Archival VHS Split-Tone Color Chemistry — strictly luminance-preserving so night scenes never darken
                float3 rawSplitTint = lerp(_ShadowTint.rgb, _HighlightTint.rgb, smoothstep(0.12, 0.78, luma));
                float tintLuma = max(dot(rawSplitTint, float3(0.2126, 0.7152, 0.0722)), 0.1);
                float3 splitTint = rawSplitTint / tintLuma;
                srgb *= lerp(splitTint, float3(1.0, 1.0, 1.0), emissivePreserve * 0.65);

                // Shadow-safe contrast: protects deep night shadows (e.g. Field) from being crushed toward black
                float contrast = _Contrast + dreadPulse * 0.08;
                float shadowProtect = smoothstep(0.02, 0.24, luma);
                float3 contrasted = saturate((srgb - 0.5) * contrast + 0.5);
                srgb = lerp(srgb, contrasted, shadowProtect);
                if (_ShadowCrush > 0.0001)
                {
                    float crush = _ShadowCrush * (1.0 + dreadPulse * 0.45);
                    srgb = saturate((srgb - crush) / max(1.0 - crush, 0.2));
                }

                // 6) Subtle PS1/PS2 Bayer 4x4 Dithering
                float ditherWeight = saturate(screenEffectWeight + dreadPulse * 0.35);
                if (ditherWeight > 0.01)
                {
                    int2 virtualPixel = int2(floor(workingUV * virtualRes));
                    float bayer = Bayer4x4(virtualPixel);
                    float levels = lerp(_BaseColorLevels, _DreadColorLevels, dreadPulse);
                    float ditherAmp = (_DitherStrength + _DreadDitherBoost * dreadPulse) / max(levels, 2.0);
                    float3 ditheredSrgb = floor(saturate(srgb + bayer * ditherAmp) * levels + 0.5) / levels;
                    srgb = lerp(srgb, ditheredSrgb, ditherWeight);
                }

                // 7) Luminance-Neutral Feathered CRT Scanlines + Subtle NTSC Line Phase Crawl
                float scanEdgeMask = lerp(_CenterScanlineRatio, 1.0, smoothstep(_ScanlineEdgeStart, 1.25, r2));
                float scanStrength = (_ScanlineStrength + _DreadScanlineBoost * dreadPulse) * scanEdgeMask;
                float scanRow = fmod(floor(workingUV.y * virtualRes.y), 2.0);
                if (scanStrength > 0.0005)
                {
                    // Symmetric +/-0.5 modulation preserves average screen brightness (zero net darkening!)
                    float scanFactor = (scanRow < 1.0) ? (1.0 + scanStrength * 0.5) : (1.0 - scanStrength * 0.5);
                    srgb = saturate(srgb * scanFactor);
                }

                if (_LinePhaseCrawl > 0.0005)
                {
                    float phaseSign = (fmod(floor(workingUV.y * virtualRes.y) + floor(tStep * 12.0), 2.0) < 1.0) ? 1.0 : -1.0;
                    float crawlAmp = _LinePhaseCrawl * (0.25 + 0.75 * edgeFactor + dreadPulse * 0.65);
                    srgb.r = saturate(srgb.r + phaseSign * crawlAmp * 0.65);
                    srgb.b = saturate(srgb.b - phaseSign * crawlAmp * 0.65);
                }

                // 8) Low-Light CCD Analog Sensor Grain (Luma + Colored Chroma Speckles concentrated in shadows)
                // Respects streamer-friendly user setting (_UserGrainEnabled = 0 disables high-frequency noise for clean video bitrate)
                float grainToggle = saturate(_UserGrainEnabled);
                float lumaGrainAmp = (_GrainStrength + _DreadGrainBoost * dreadPulse) * grainToggle;
                float chromaGrainAmp = (_ChromaGrainStrength + _DreadGrainBoost * 0.65 * dreadPulse) * grainToggle;
                if (lumaGrainAmp > 0.0001 || chromaGrainAmp > 0.0001)
                {
                    // Authentic CCD dark-current profile: vivid & tactile in dark corners, ultra-clean in bright highlights
                    float shadowMask = lerp(0.18, 1.35, pow(saturate(1.0 - luma * 1.35), 1.55));
                    float2 gCell = floor(workingUV * virtualRes * 0.85);
                    float gLuma = (Hash13(float3(gCell, tGrain * 19.3)) - 0.5) * 2.0;
                    float3 grainRgb = gLuma.xxx * (lumaGrainAmp * shadowMask);

                    if (chromaGrainAmp > 0.0001)
                    {
                        // Coarser chroma grain grid (VHS chroma is lower res than luma!)
                        float2 cCell = floor(workingUV * float2(virtualRes.x * 0.35, virtualRes.y * 0.65));
                        float gI = (Hash13(float3(cCell + 17.1, tGrain * 13.7)) - 0.5) * 2.0;
                        float gQ = (Hash13(float3(cCell + 43.9, tGrain * 11.3)) - 0.5) * 2.0;
                        float3 chromaDelta = YIQtoRGB(float3(0.0, gI, gQ)) * (chromaGrainAmp * shadowMask);
                        grainRgb += chromaDelta;
                    }

                    srgb = saturate(srgb + grainRgb);
                }

                // 9) Rare Horizontal Magnetic-Tape Dropouts + Head-Switch Static Strip
                float effectiveDropout = _DropoutStrength * grainToggle;
                if (effectiveDropout > 0.005)
                {
                    float dropRow = floor(workingUV.y * virtualRes.y * 0.5);
                    float dropRoll = Hash12(float2(dropRow * 2.71, tGrain * 23.17));
                    float dropChance = effectiveDropout * (0.0014 + dreadPulse * dreadPulse * 0.014);
                    if (dropRoll < dropChance)
                    {
                        float dropStart = Hash12(float2(dropRow * 7.13, tGrain * 5.91));
                        float dropLen = lerp(0.025, 0.095, Hash12(float2(dropRow * 11.3, tGrain * 3.1)));
                        float relX = (workingUV.x - dropStart) / max(dropLen, 0.005);
                        if (relX >= 0.0 && relX <= 1.0)
                        {
                            float tail = (1.0 - relX) * (1.0 - relX);
                            float isBright = step(0.28, Hash12(float2(dropRow * 13.7, tGrain * 9.3)));
                            float3 streakCol = lerp(float3(0.04, 0.04, 0.05), float3(0.88, 0.90, 0.94), isBright);
                            srgb = lerp(srgb, streakCol, tail * (0.45 + 0.35 * dreadPulse));
                        }
                    }
                }

                if (headSwitchMask > 0.01)
                {
                    float hsSnow = Hash13(float3(floor(workingUV * virtualRes), tGrain * 37.0));
                    srgb = lerp(srgb, lerp(srgb * 0.65, hsSnow.xxx * 0.55, 0.45), headSwitchMask * 0.55);
                }

                // 10) CRT Optical Lens Vignette + Enemy Proximity Dread Edge Surge
                float vigDist = length(centered * float2(0.88, 1.0));
                float vigStart = lerp(0.76, 0.48, dreadPulse);
                float vigEnd = lerp(1.56, 1.18, dreadPulse);
                float vigMask = smoothstep(vigStart, vigEnd, vigDist);
                float vigAmount = saturate(_BaseVignette + _DreadVignetteBoost * dreadPulse);
                srgb *= 1.0 - vigMask * vigAmount;

                if (dread > 0.10)
                {
                    float edgeDread = smoothstep(0.58, 1.30, vigDist) * dreadPulse;
                    srgb = lerp(srgb, _DreadEdgeColor.rgb * (0.55 + 0.65 * pulse), edgeDread * 0.38);
                }

                float3 finalLinear = pow(saturate(srgb), 2.2) + hdrExcess * (1.0 - vigMask * vigAmount * 0.4);
                return half4((half3)finalLinear, centerSample.a);
            }
            ENDHLSL
        }
    }
}
