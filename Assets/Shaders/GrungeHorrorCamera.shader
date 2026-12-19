Shader "Game/Post Processing/Grunge Horror Camera"
{
    Properties
    {
        [Header(Retro CRT Screen)]
        _BaseVirtualHeight ("Base Virtual Height (px)", Range(240.0, 1080.0)) = 720.0
        _DreadVirtualHeight ("Dread Virtual Height (px)", Range(180.0, 720.0)) = 420.0
        _PixelBlend ("Retro Pixel Snap Blend", Range(0.0, 1.0)) = 0.25
        _EdgeFocus ("Edge-Only Focus", Range(0.0, 1.0)) = 0.78

        [Header(Subtle PS1 PS2 Bayer Dithering)]
        _BaseColorLevels ("Base Color Levels", Range(8.0, 64.0)) = 36.0
        _DreadColorLevels ("Dread Color Levels", Range(6.0, 32.0)) = 18.0
        _DitherStrength ("Bayer 4x4 Dither Strength", Range(0.0, 1.5)) = 0.32
        _DreadDitherBoost ("Dread Dither Boost", Range(0.0, 1.2)) = 0.38

        [Header(Original Brightness Preserving Grade)]
        _Exposure ("Exposure", Range(0.75, 1.25)) = 1.0
        _Contrast ("Contrast", Range(0.9, 1.4)) = 1.02
        _ShadowCrush ("Shadow Depth", Range(0.0, 0.15)) = 0.0
        _Desaturation ("Base Desaturation", Range(0.0, 0.6)) = 0.04
        _DreadDesaturation ("Dread Extra Desaturation", Range(0.0, 0.55)) = 0.22
        _ShadowTint ("Shadow Tint", Color) = (1.0, 1.0, 1.0, 1.0)
        _HighlightTint ("Highlight Tint", Color) = (1.0, 1.0, 1.0, 1.0)

        [Header(CRT Lens Vignette and Edge Scanlines)]
        _Curvature ("CRT Lens Curvature", Range(0.0, 0.14)) = 0.015
        _BaseVignette ("Base Vignette", Range(0.0, 0.65)) = 0.12
        _DreadVignetteBoost ("Dread Vignette Surge", Range(0.0, 0.55)) = 0.26
        _ScanlineStrength ("Edge CRT Scanlines", Range(0.0, 0.45)) = 0.14
        _DreadScanlineBoost ("Dread Edge Scanlines", Range(0.0, 0.40)) = 0.14
        _ScanlineEdgeStart ("Scanline Edge Start", Range(0.15, 1.0)) = 0.50
        _GrainStrength ("Base Static Grain (0 = Off)", Range(0.0, 0.15)) = 0.0
        _DreadGrainBoost ("Dread Static Grain (0 = Off)", Range(0.0, 0.18)) = 0.0
        _RetroFPS ("Stepped Analog Clock FPS", Range(4.0, 30.0)) = 12.0

        [Header(Enemy Proximity Dread)]
        _BaseChromaPx ("Base Edge Chroma (px @1080p)", Range(0.0, 5.0)) = 0.55
        _DreadChromaPx ("Dread Radial Chroma (px @1080p)", Range(0.0, 18.0)) = 6.0
        _DreadTearStrength ("Dread VHS Tracking Tears", Range(0.0, 1.0)) = 0.52
        _DreadFlicker ("Dread Voltage Flicker", Range(0.0, 0.30)) = 0.05
        _DreadEdgeColor ("Dread Edge Tint", Color) = (0.22, 0.025, 0.03, 1.0)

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
            float4 _EnemyDepthScaleBias;

            float _ProximityDread;
            float _ProximityHeartbeat;
            float _EnemyCensorActive;
            float _EnableCensorEdgeBleed;
            float _LiteMode;

            CBUFFER_START(UnityPerMaterial)
                float _BaseVirtualHeight;
                float _DreadVirtualHeight;
                float _PixelBlend;
                float _EdgeFocus;

                float _BaseColorLevels;
                float _DreadColorLevels;
                float _DitherStrength;
                float _DreadDitherBoost;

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
                float _DreadScanlineBoost;
                float _ScanlineEdgeStart;
                float _GrainStrength;
                float _DreadGrainBoost;
                float _RetroFPS;

                float _BaseChromaPx;
                float _DreadChromaPx;
                float _DreadTearStrength;
                float _DreadFlicker;
                half4 _DreadEdgeColor;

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

                float tearOffsetX = 0.0;
                if (dread > 0.08 && _DreadTearStrength > 0.001)
                {
                    float bandY = floor(curvedUV.y * lerp(38.0, 24.0, dread));
                    float bandRoll = Hash12(float2(bandY * 1.73, tStep * 9.7));
                    float tearProb = _DreadTearStrength * dread * dread * 0.28;
                    if (bandRoll < tearProb)
                    {
                        float dir = (Hash12(float2(bandY * 5.31, tStep * 3.13)) - 0.5) * 2.0;
                        tearOffsetX = dir * (0.005 + dreadPulse * 0.022);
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

                // Conditional radial chromatic aberration: 1 sample across the clean center, 3 only at edges/dread.
                float edgeFactor = smoothstep(0.30, 1.28, r2);
                float chromaPx = (_BaseChromaPx * edgeFactor + _DreadChromaPx * dreadPulse * (0.12 + 0.88 * edgeFactor)) * resScale;

                half4 centerSample = ReadViewportColor(sampleUV);
                float3 colLinear = centerSample.rgb;

                UNITY_BRANCH
                if (chromaPx > 0.15)
                {
                    float2 radialDir = (r2 > 0.0001) ? normalize(centered) : float2(1.0, 0.0);
                    float2 chromaOffset = radialDir * (chromaPx / _ScreenParams.xy);
                    colLinear.r = ReadViewportColor(sampleUV + chromaOffset).r;
                    colLinear.b = ReadViewportColor(sampleUV - chromaOffset).b;
                }

                // Inline Enemy Censorship (single-pass merge — skipped completely when no censored enemy is visible).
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

                float maxC = max(srgb.r, max(srgb.g, srgb.b));
                float minC = min(srgb.r, min(srgb.g, srgb.b));
                float sat = (maxC > 0.001) ? (maxC - minC) / maxC : 0.0;
                float emissivePreserve = smoothstep(0.68, 0.96, maxC) * smoothstep(0.28, 0.70, sat);

                float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                float desat = saturate(_Desaturation + _DreadDesaturation * dreadPulse) * (1.0 - emissivePreserve * 0.70);
                srgb = lerp(srgb, luma.xxx, desat);

                float3 splitTint = lerp(_ShadowTint.rgb, _HighlightTint.rgb, smoothstep(0.15, 0.80, luma));
                srgb *= lerp(splitTint, float3(1.0, 1.0, 1.0), emissivePreserve * 0.6);

                float contrast = _Contrast + dreadPulse * 0.10;
                srgb = saturate((srgb - 0.5) * contrast + 0.5);
                if (_ShadowCrush > 0.0001)
                {
                    float crush = _ShadowCrush * (1.0 + dreadPulse * 0.4);
                    srgb = saturate((srgb - crush) / max(1.0 - crush, 0.2));
                }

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

                // CRT scanlines strictly near the outer edges, leaving the center completely clear.
                float scanEdgeMask = smoothstep(_ScanlineEdgeStart, 1.28, r2);
                float scanStrength = (_ScanlineStrength + _DreadScanlineBoost * dreadPulse) * scanEdgeMask;
                if (scanStrength > 0.0005)
                {
                    float scanRow = fmod(floor(workingUV.y * virtualRes.y), 2.0);
                    float scanFactor = (scanRow < 1.0) ? (1.0 + scanStrength * 0.35) : (1.0 - scanStrength * 0.65);
                    srgb = saturate(srgb * scanFactor);
                }

                float grainAmp = _GrainStrength + _DreadGrainBoost * dreadPulse;
                if (grainAmp > 0.0001)
                {
                    float shadowWeight = lerp(1.25, 0.6, luma);
                    float grain = (Hash13(float3(floor(workingUV * virtualRes), tGrain * 19.3)) - 0.5) * 2.0;
                    srgb = saturate(srgb + grain * grainAmp * shadowWeight);
                }

                float vigDist = length(centered * float2(0.88, 1.0));
                float vigStart = lerp(0.72, 0.46, dreadPulse);
                float vigEnd = lerp(1.52, 1.18, dreadPulse);
                float vigMask = smoothstep(vigStart, vigEnd, vigDist);
                float vigAmount = saturate(_BaseVignette + _DreadVignetteBoost * dreadPulse);
                srgb *= 1.0 - vigMask * vigAmount;

                if (dread > 0.10)
                {
                    float edgeDread = smoothstep(0.60, 1.32, vigDist) * dreadPulse;
                    srgb = lerp(srgb, _DreadEdgeColor.rgb * (0.55 + 0.65 * pulse), edgeDread * 0.36);
                }

                float3 finalLinear = pow(saturate(srgb), 2.2) + hdrExcess * (1.0 - vigMask * vigAmount * 0.4);
                return half4((half3)finalLinear, centerSample.a);
            }
            ENDHLSL
        }
    }
}
