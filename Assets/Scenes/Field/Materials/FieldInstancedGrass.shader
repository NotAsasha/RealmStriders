Shader "Game/Field/InstancedGrass"
{
    Properties
    {
        [MainTexture] _BaseMap ("Grass Texture", 2D) = "white" {}
        _HealthyColor ("Healthy Color", Color) = (1, 1, 1, 1)
        _DryColor ("Dry Color", Color) = (0.85, 0.85, 0.78, 1)
        _Cutoff ("Alpha Cutoff", Range(0.05, 0.95)) = 0.42
        _NoiseScale ("Color Noise Scale", Range(0.01, 2.0)) = 0.12
        _WindStrength ("Wind Strength", Range(0.0, 1.0)) = 0.18
        _WindSpeed ("Wind Speed", Range(0.0, 5.0)) = 1.35
        _WindFrequency ("Wind Frequency", Range(0.05, 2.0)) = 0.35
        _AmbientBoost ("Ambient Lift", Range(0.5, 2.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "IgnoreProjector" = "True"
        }

        Cull Off

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _HealthyColor;
                half4 _DryColor;
                half _Cutoff;
                float _NoiseScale;
                float _WindStrength;
                float _WindSpeed;
                float _WindFrequency;
                half _AmbientBoost;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half3 colorTint : TEXCOORD3;
                float fogCoord : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 ApplyGrassWind(float3 positionWS, float heightWeight)
            {
                float bend = heightWeight * heightWeight;
                float phase = (positionWS.x * 0.73 + positionWS.z * 0.61) * _WindFrequency + _Time.y * _WindSpeed;
                float gust = sin(phase) + 0.35 * sin(phase * 2.17 + 1.3);
                float crossGust = cos(phase * 0.83 + 0.7);
                positionWS.x += gust * _WindStrength * bend;
                positionWS.z += crossGust * (_WindStrength * 0.55) * bend;
                positionWS.y -= abs(gust) * (_WindStrength * 0.14) * bend;
                return positionWS;
            }

            half3 EvaluateGrassTint(float3 rootWS)
            {
                float n = sin(rootWS.x * _NoiseScale) * cos(rootWS.z * _NoiseScale * 1.13 + 0.8);
                float t = saturate(n * 0.5 + 0.5);
                return lerp(_DryColor.rgb, _HealthyColor.rgb, (half)t);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 rootWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                positionWS = ApplyGrassWind(positionWS, saturate(input.uv.y));

                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);

                // Bias normals strongly upward for lush, even meadow shading across crossed quads.
                float3 rawNormalWS = TransformObjectToWorldNormal(input.normalOS);
                output.normalWS = (half3)normalize(lerp(rawNormalWS, float3(0.0, 1.0, 0.0), 0.75));
                output.colorTint = EvaluateGrassTint(rootWS);
                output.fogCoord = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(tex.a - _Cutoff);

                half3 albedo = tex.rgb * input.colorTint;
                // Subtle root ambient occlusion grounds the blades on the terrain.
                half rootAO = lerp(0.58h, 1.0h, saturate((half)input.uv.y));
                half3 normalWS = normalize(input.normalWS);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half mainNdotL = saturate(dot(normalWS, mainLight.direction) * 0.65h + 0.35h);
                half3 lighting = SampleSH(normalWS) * _AmbientBoost;
                lighting += mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation * mainNdotL);

                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light light = GetAdditionalLight(lightIndex, input.positionWS);
                        half ndotl = saturate(dot(normalWS, light.direction) * 0.65h + 0.35h);
                        lighting += light.color * (light.distanceAttenuation * light.shadowAttenuation * ndotl);
                    LIGHT_LOOP_END
                #endif

                half3 color = albedo * lighting * rootAO;
                color = MixFog(color, input.fogCoord);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma target 3.5

            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _HealthyColor;
                half4 _DryColor;
                half _Cutoff;
                float _NoiseScale;
                float _WindStrength;
                float _WindSpeed;
                float _WindFrequency;
                half _AmbientBoost;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 ApplyGrassWind(float3 positionWS, float heightWeight)
            {
                float bend = heightWeight * heightWeight;
                float phase = (positionWS.x * 0.73 + positionWS.z * 0.61) * _WindFrequency + _Time.y * _WindSpeed;
                float gust = sin(phase) + 0.35 * sin(phase * 2.17 + 1.3);
                float crossGust = cos(phase * 0.83 + 0.7);
                positionWS.x += gust * _WindStrength * bend;
                positionWS.z += crossGust * (_WindStrength * 0.55) * bend;
                positionWS.y -= abs(gust) * (_WindStrength * 0.14) * bend;
                return positionWS;
            }

            Varyings DepthVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                positionWS = ApplyGrassWind(positionWS, saturate(input.uv.y));
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half DepthFrag(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                clip(alpha - _Cutoff);
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
