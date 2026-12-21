Shader "ProjectPortal/VFX/OrbitalBeamParticles"
{
    Properties
    {
        [Enum(PlasmaSpark, 0, EmberFlake, 1, IonGlint, 2, PlasmaTrail, 3)] _ParticleMode ("Particle Mode", Float) = 0
        [HDR] _CoreColor ("Hot Core Color", Color) = (6.0, 4.5, 1.8, 1.0)
        [HDR] _OuterColor ("Outer Glow Color", Color) = (3.5, 1.1, 0.08, 1.0)
        _Intensity ("Emission Intensity", Range(0.1, 8.0)) = 1.6
        _CoreSharpness ("Core Sharpness", Range(1.0, 24.0)) = 7.5
        _CoreMix ("Core Color Blend", Range(0.0, 1.0)) = 0.72
        _FlickerSpeed ("Thermal Flicker Speed", Range(0.0, 40.0)) = 14.0
        _FlickerAmount ("Thermal Flicker Amount", Range(0.0, 0.8)) = 0.25
        _TrailNoiseScale ("Trail Plasma Noise Scale", Range(1.0, 24.0)) = 8.0
        _TrailScrollSpeed ("Trail Plasma Scroll Speed", Range(0.0, 20.0)) = 7.0
        _DepthFade ("Soft Depth Intersection Distance", Range(0.01, 4.0)) = 0.35
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+60"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "OrbitalBeamParticlesForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _CoreColor;
                float4 _OuterColor;
                float _ParticleMode;
                float _Intensity;
                float _CoreSharpness;
                float _CoreMix;
                float _FlickerSpeed;
                float _FlickerAmount;
                float _TrailNoiseScale;
                float _TrailScrollSpeed;
                float _DepthFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
                half4  color      : TEXCOORD2;
                half   fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);

                output.positionCS = posInputs.positionCS;
                output.uv = input.uv;
                output.screenPos = ComputeScreenPos(posInputs.positionCS);
                output.color = input.color;
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float time = _Time.y;
                float2 uv = input.uv;
                float2 p = uv * 2.0 - 1.0;

                // Stable per-particle phase derived from vertex color variation (no extra vertex streams required).
                float phase = dot(input.color.rgb, float3(37.2, 71.5, 19.8));
                float flicker = 1.0 - _FlickerAmount * (0.5 + 0.5 * sin(time * _FlickerSpeed + phase));

                float mask = 0.0;
                float coreWeight = 0.0;

                if (_ParticleMode > 2.5)
                {
                    // Mode 3: Molten Plasma Ribbon Trail (uv.x = along trail, uv.y = across width)
                    float v = abs(p.y);
                    float edgeFade = pow(saturate(1.0 - v), 2.1);
                    float coreLine = exp(-v * v * _CoreSharpness);

                    float flow1 = ValueNoise(float2(uv.x * _TrailNoiseScale - time * _TrailScrollSpeed, uv.y * 3.0 + phase * 0.1));
                    float flow2 = ValueNoise(float2(uv.x * _TrailNoiseScale * 2.1 - time * _TrailScrollSpeed * 1.6, uv.y * 5.0));
                    float plasma = 0.65 + 0.7 * lerp(flow1, flow2, 0.45);

                    float lengthFade = smoothstep(0.0, 0.06, uv.x) * smoothstep(1.0, 0.08, uv.x);
                    mask = (edgeFade * 0.65 + coreLine * 0.95) * plasma * lengthFade;
                    coreWeight = saturate(coreLine * 1.15 * lengthFade);
                }
                else if (_ParticleMode > 1.5)
                {
                    // Mode 2: Ion Electric Starburst Glint (4-point anisotropic flare + crackling core)
                    float ax = abs(p.x);
                    float ay = abs(p.y);
                    float r = length(p);

                    float horizRay = exp(-ay * 13.5) * pow(saturate(1.0 - ax), 1.45);
                    float vertRay = exp(-ax * 13.5) * pow(saturate(1.0 - ay), 1.45);
                    float2 diag = float2(p.x + p.y, p.x - p.y) * 0.7071;
                    float diagRays = (exp(-abs(diag.x) * 16.0) * pow(saturate(1.0 - abs(diag.y)), 2.0)
                                    + exp(-abs(diag.y) * 16.0) * pow(saturate(1.0 - abs(diag.x)), 2.0)) * 0.52;

                    float core = exp(-dot(p, p) * _CoreSharpness);
                    float halo = pow(saturate(1.0 - r), 2.5) * 0.62;

                    float crackle = 0.80 + 0.42 * Hash21(float2(floor(time * 28.0), floor(phase * 10.0)));
                    mask = saturate(horizRay + vertRay + diagRays + core * 1.3 + halo) * crackle;
                    coreWeight = saturate(core * 1.3 + (horizRay + vertRay) * 0.55);
                }
                else if (_ParticleMode > 0.5)
                {
                    // Mode 1: Irregular Incandescent Ember / Cinder Flake
                    float r = length(p);
                    float ang = atan2(p.y, p.x);

                    // Faceted asymmetric coal/cinder silhouette
                    float lobe = 1.0
                        + 0.22 * sin(ang * 3.0 + phase)
                        + 0.14 * cos(ang * 5.0 - phase * 1.7)
                        + 0.08 * sin(ang * 2.0 + phase * 0.6);
                    float shapedR = r / max(lobe, 0.45);

                    float cinderBody = 1.0 - smoothstep(0.32, 0.88, shapedR);
                    float softHalo = pow(saturate(1.0 - shapedR * 0.92), 2.4) * 0.65;
                    float hotCenter = exp(-shapedR * shapedR * _CoreSharpness);

                    // Subtle glowing crackle across the flake surface
                    float emberGrain = 0.75 + 0.5 * ValueNoise(p * 3.5 + float2(phase, time * 1.4));
                    mask = saturate((cinderBody * emberGrain + softHalo) * (1.0 - smoothstep(0.85, 1.0, r)));
                    coreWeight = saturate(hotCenter * 1.15 + cinderBody * 0.28);
                }
                else
                {
                    // Mode 0: Tapered Plasma Spark / Meteor Streak (works cleanly with Stretched Billboard)
                    float r = length(p);
                    float2 spindle = float2(p.x * 1.25, p.y);
                    float core = exp(-dot(spindle, spindle) * _CoreSharpness);
                    float needle = exp(-abs(p.x) * 6.5) * pow(saturate(1.0 - abs(p.y)), 1.35);
                    float halo = pow(saturate(1.0 - r), 2.3) * 0.65;

                    mask = saturate(core * 1.25 + needle * 0.75 + halo);
                    coreWeight = saturate(core * 1.2 + needle * 0.45);
                }

                clip(mask - 0.008);

                // Soft scene depth intersection to prevent harsh planar clipping into walls and ground.
                float2 screenUV = input.screenPos.xy / max(input.screenPos.w, 1e-5);
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = (unity_OrthoParams.w == 0.0)
                    ? LinearEyeDepth(rawDepth, _ZBufferParams)
                    : LinearDepthToEyeDepth(rawDepth);
                float fragmentEyeDepth = (unity_OrthoParams.w == 0.0)
                    ? input.screenPos.w
                    : LinearDepthToEyeDepth(input.positionCS.z);

                float depthDelta = max(0.0, sceneEyeDepth - fragmentEyeDepth);
                float depthFade = saturate(depthDelta / max(_DepthFade, 1e-4));

                // Blend outer thermal glow into white-hot core, tinted by particle vertex color.
                float3 palette = lerp(_OuterColor.rgb, _CoreColor.rgb, saturate(coreWeight * _CoreMix));
                float3 tinted = palette * input.color.rgb;

                // Preserve blazing hot-white center even when vertex color shifts toward deeper orange/cyan.
                float3 hotHighlight = _CoreColor.rgb * (coreWeight * coreWeight * 0.35);
                float3 finalHDR = (tinted + hotHighlight) * (_Intensity * flicker * mask * depthFade * input.color.a);

                // Additive fog attenuation (MixFogColor safely leaves finalHDR untouched when scene fog is disabled).
                finalHDR = MixFogColor(finalHDR, half3(0.0h, 0.0h, 0.0h), input.fogFactor);

                return half4(finalHDR, saturate(mask * depthFade * input.color.a));
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}

