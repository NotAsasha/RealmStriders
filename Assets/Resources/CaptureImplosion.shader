Shader "ProjectPortal/Capture Implosion"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        [HDR] _EmissionColor("Phosphor Accent Color", Color) = (1.0, 0.52, 0.16, 1)
        _CaptureProgress("Capture Progress", Range(0, 1)) = 0
        _CaptureCenterWS("Capture Center", Vector) = (0, 0, 0, 0)
        _CaptureRadius("Capture Radius", Float) = 1.4
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+15" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "CaptureImplosion"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _EmissionColor;
                float _CaptureProgress;
                float3 _CaptureCenterWS;
                float _CaptureRadius;
            CBUFFER_END

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 originalPositionWS : TEXCOORD2;
                float3 normalWS : TEXCOORD3;
            };

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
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
                return bayer[(p.y & 3) * 4 + (p.x & 3)] - 0.5;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float p = saturate(_CaptureProgress);
                float3 origWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = normalize(TransformObjectToWorldNormal(input.normalOS));

                // Stepped 14 FPS analog clock so glitches and VHS tears snap like haunted tape.
                float tStep = floor((_Time.y + p * 2.5) * 14.0) / 14.0;
                float radius = max(_CaptureRadius, 0.5);

                // Phase 1 (0.00 -> 0.44): VHS horizontal slice tear + PS1 vertex shudder.
                float tearRamp = smoothstep(0.0, 0.35, p) * (1.0 - smoothstep(0.62, 0.85, p));
                float sliceIdx = floor(origWS.y * 9.0 + tStep * 3.0);
                float sliceRand = Hash11(sliceIdx * 7.13 + tStep * 19.3);
                float sliceBurst = step(0.42 - p * 0.28, sliceRand);
                float sliceDir = (Hash11(sliceIdx * 3.71 + tStep * 11.7) - 0.5) * 2.0;

                // Camera-right axis for crisp screen-aligned horizontal VHS slices.
                float3 camRight = normalize(float3(UNITY_MATRIX_V[0].x, 0.0, UNITY_MATRIX_V[0].z) + float3(0.0001, 0.0, 0.0));
                float3 deltaWS = origWS - _CaptureCenterWS;
                deltaWS += camRight * (sliceDir * sliceBurst * tearRamp * radius * (0.20 + p * 0.32));

                // Stepped PS1 spatial vertex jitter.
                float jitterAmp = tearRamp * 0.045;
                float3 jCell = floor(origWS * 12.0);
                float3 jitter = (float3(
                    Hash31(jCell + tStep * 5.1),
                    Hash31(jCell + tStep * 8.3 + 3.1),
                    Hash31(jCell + tStep * 12.7 + 7.7)) - 0.5) * 2.0 * jitterAmp;
                deltaWS += jitter;

                // Phase 2A (0.38 -> 0.70): CRT vertical tube collapse into a razor-thin horizontal ribbon.
                float vCollapse = smoothstep(0.36, 0.70, p);
                vCollapse = vCollapse * vCollapse * (3.0 - 2.0 * vCollapse);
                float yScale = lerp(1.0, 0.014, vCollapse);

                // Slight horizontal stretch right as the tube flattens (classic CRT cathode flare).
                float hStretch = 1.0 + sin(vCollapse * PI) * 0.28;

                // Phase 2B (0.64 -> 0.88): Whip-fast horizontal collapse into a single pinpoint dot.
                float hCollapse = smoothstep(0.64, 0.88, p);
                hCollapse = hCollapse * hCollapse * hCollapse;
                float xzScale = lerp(hStretch, 0.008, hCollapse);

                deltaWS.y *= yScale;
                deltaWS.xz *= xzScale;

                float3 finalWS = _CaptureCenterWS + deltaWS;
                output.positionWS = finalWS;
                output.originalPositionWS = origWS;
                output.normalWS = normalWS;
                output.positionCS = TransformWorldToHClip(finalWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float p = saturate(_CaptureProgress);
                if (p >= 0.90)
                    discard;

                float tStep = floor((_Time.y + p * 2.5) * 14.0) / 14.0;
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;

                // Screen-space 4x4 Bayer dithered disintegration (blocks of 3px for crisp PS1 horror texture).
                int2 bayerCoord = int2(floor(input.positionCS.xy / 3.0));
                float bayer = Bayer4x4(bayerCoord);

                // World-space blocky dissolve threshold modulated by Bayer matrix.
                float3 voxCell = floor(input.originalPositionWS * 7.5 + float3(0.0, tStep * 2.0, 0.0));
                float voxNoise = Hash31(voxCell);
                float dissolveProgress = smoothstep(0.10, 0.86, p);
                float dissolveVal = voxNoise * 0.65 + (bayer + 0.5) * 0.35;

                // Keep a bright collapsing CRT core intact until the final snap so the horizontal line reads clearly.
                float coreKeep = smoothstep(0.40, 0.66, p) * (1.0 - smoothstep(0.84, 0.90, p));
                if (dissolveVal < dissolveProgress * (1.0 - coreKeep * 0.72))
                    discard;

                // Scrolling CRT scanlines across the monster body.
                float scanWave = 0.5 + 0.5 * sin(input.positionCS.y * 1.15 - _Time.y * 32.0);
                float scanMul = lerp(0.55, 1.25, scanWave);

                // Brief high-contrast horror negative / X-ray flicker frames during destabilization.
                float negFlash1 = smoothstep(0.18, 0.21, p) * (1.0 - smoothstep(0.24, 0.27, p));
                float negFlash2 = smoothstep(0.38, 0.40, p) * (1.0 - smoothstep(0.43, 0.46, p));
                float negFlash = saturate(negFlash1 + negFlash2);

                float3 viewDirWS = normalize(_WorldSpaceCameraPos - input.positionWS);
                float fresnel = pow(saturate(1.0 - abs(dot(normalize(input.normalWS), viewDirWS))), 2.2);

                // Retro color crunch + hot phosphor overdrive as the tube collapses into a line.
                float3 srgb = pow(saturate(baseSample.rgb), 1.0 / 2.2);
                srgb = floor(saturate(srgb + bayer * 0.14) * 8.0 + 0.5) / 8.0;

                float luma = dot(srgb, float3(0.2126, 0.7152, 0.0722));
                float3 negativeCol = lerp(float3(0.03, 0.02, 0.02), float3(1.0, 0.94, 0.82), step(0.32, 1.0 - luma + bayer * 0.3));
                srgb = lerp(srgb, negativeCol, negFlash);

                // Phosphor overdrive: burns from industrial amber/accent into blinding CRT phosphor white.
                float3 phosphorAccent = lerp(float3(1.0, 0.56, 0.18), _EmissionColor.rgb, 0.55);
                float3 phosphorWhite = float3(1.15, 1.08, 0.95);
                float burn = smoothstep(0.32, 0.78, p);
                float edgeBurn = saturate(fresnel * (0.6 + p * 1.6) + smoothstep(dissolveProgress - 0.12, dissolveProgress + 0.02, dissolveVal) * (1.0 - burn) * 0.4);

                float3 linearBase = pow(saturate(srgb), 2.2) * scanMul;
                float3 hotPhosphor = lerp(phosphorAccent, phosphorWhite, smoothstep(0.45, 0.80, p));
                float3 finalRgb = lerp(linearBase, hotPhosphor * (1.8 + p * 2.4), saturate(burn * 0.92 + edgeBurn * 0.65));

                // Final impact snap: punch blinding white right before vanishing into the pinpoint spark.
                float finalFlash = smoothstep(0.76, 0.87, p);
                finalRgb += phosphorWhite * (finalFlash * 2.8);

                half alpha = saturate(baseSample.a * (1.0 - smoothstep(0.85, 0.90, p)));
                return half4((half3)finalRgb, alpha);
            }
            ENDHLSL
        }
    }
}
