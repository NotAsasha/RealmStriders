Shader "Christmas/Frozen Ice"
{
    Properties
    {
        _DeepColor ("Deep Abyssal Color", Color) = (0.015, 0.022, 0.024, 1)
        _SurfaceColor ("Ice Surface Tint", Color) = (0.11, 0.13, 0.13, 1)
        _CrackColor ("Crack Highlight", Color) = (0.62, 0.66, 0.65, 1)
        _FrostColor ("Edge Ash-Snow Color", Color) = (0.50, 0.52, 0.50, 1)
        _CrackScale ("Crack Scale", Range(0.05, 1.5)) = 0.34
        _CrackSharpness ("Crack Sharpness", Range(6, 48)) = 28
        _ParallaxDepth ("Subsurface Depth", Range(0, 0.5)) = 0.22
        _FresnelPower ("Fresnel Power", Range(1, 6)) = 3.0
        _SpecularPower ("Specular Tightness", Range(8, 128)) = 64
        _SpecularStrength ("Specular Strength", Range(0, 2)) = 0.75
        _EdgeFrostStart ("Edge Frost Start (UV dist)", Range(0.2, 0.95)) = 0.64
        _EdgeFrostEnd ("Edge Frost End (UV dist)", Range(0.4, 1.0)) = 0.96
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor;
                half4 _SurfaceColor;
                half4 _CrackColor;
                half4 _FrostColor;
                float _CrackScale;
                float _CrackSharpness;
                float _ParallaxDepth;
                float _FresnelPower;
                float _SpecularPower;
                float _SpecularStrength;
                float _EdgeFrostStart;
                float _EdgeFrostEnd;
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
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float fogFactor : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash22(i).x;
                float b = Hash22(i + float2(1, 0)).x;
                float c = Hash22(i + float2(0, 1)).x;
                float d = Hash22(i + float2(1, 1)).x;
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float VoronoiEdge(float2 x)
            {
                float2 n = floor(x);
                float2 f = frac(x);
                float md1 = 8.0;
                float md2 = 8.0;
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
                        if (d < md1)
                        {
                            md2 = md1;
                            md1 = d;
                        }
                        else if (d < md2)
                        {
                            md2 = d;
                        }
                    }
                }
                return sqrt(md2) - sqrt(md1);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 N = normalize(input.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));

                float2 pXZ = input.positionWS.xz;
                float2 deepXZ = pXZ - V.xz * _ParallaxDepth * 4.5;

                // Jagged spiderweb ice fractures + deeper submerged fissure layer
                float warp = ValueNoise(pXZ * 0.22) * 0.55 + ValueNoise(pXZ * 0.65) * 0.18;
                float edgeTop = VoronoiEdge(pXZ * _CrackScale + warp);
                float edgeFine = VoronoiEdge(pXZ * (_CrackScale * 2.35) - warp * 0.6);
                float edgeDeep = VoronoiEdge(deepXZ * (_CrackScale * 1.35) - warp * 0.45);

                float crackTop = exp2(-_CrackSharpness * edgeTop);
                float crackFine = exp2(-(_CrackSharpness * 1.4) * edgeFine) * 0.42;
                float crackDeep = exp2(-(_CrackSharpness * 0.55) * edgeDeep) * 0.48;

                // Eerie dark submerged voids & cloudy frost grunge patches
                float deepVoid = smoothstep(0.32, 0.76, ValueNoise(deepXZ * 0.24) * 0.7 + ValueNoise(deepXZ * 0.55) * 0.3);
                float cloud = ValueNoise(pXZ * 0.16) * 0.55 + ValueNoise(pXZ * 0.52) * 0.30 + ValueNoise(pXZ * 1.8) * 0.15;
                float grime = ValueNoise(pXZ * 2.8);

                float2 centeredUV = input.uv * 2.0 - 1.0;
                float radialDist = length(centeredUV) + (cloud - 0.5) * 0.26;
                float edgeFrost = smoothstep(_EdgeFrostStart, _EdgeFrostEnd, radialDist);

                // Gritty scratched ice micro-normal
                float nx = (ValueNoise(pXZ * 1.3 + float2(3.1, 0.0)) - 0.5) + (grime - 0.5) * 0.35;
                float nz = (ValueNoise(pXZ * 1.3 + float2(0.0, 5.7)) - 0.5) + (ValueNoise(pXZ * 2.9 + 9.2) - 0.5) * 0.35;
                float3 iceN = normalize(N + float3(nx, 0.0, nz) * (0.08 + edgeFrost * 0.12));

                float ndotv = saturate(dot(iceN, V));
                float fresnel = pow(1.0 - ndotv, _FresnelPower);

                // Dark drowned black-ice body with eerie voids and white frost cracks
                half3 baseIce = lerp(_DeepColor.rgb * 0.45, _SurfaceColor.rgb, saturate(cloud * 0.62 * deepVoid + fresnel * 0.38));
                // Subtle dried-rust / dark organic stain trapped along deep cracks
                baseIce = lerp(baseIce, half3(0.14, 0.05, 0.04), saturate(crackDeep * (1.0 - deepVoid) * 0.55));
                half3 albedo = lerp(baseIce, _CrackColor.rgb, saturate(crackTop * 0.88 + crackFine + crackDeep * 0.40));
                albedo = lerp(albedo, _FrostColor.rgb * (0.86 + grime * 0.24), edgeFrost);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                // Guarantee bleak overcast sky illumination even when APV replaces legacy SH or in deep tree shadows
                half3 shAmbient = SampleSH(iceN);
                half3 ambient = max(shAmbient, half3(0.32, 0.34, 0.33));

                float NdotL = saturate(dot(iceN, mainLight.direction));
                float3 H = normalize(mainLight.direction + V);
                float spec = pow(saturate(dot(iceN, H)), _SpecularPower) * _SpecularStrength * (1.0 - edgeFrost * 0.88);

                half3 lit = albedo * (ambient + mainLight.color * (NdotL * mainLight.shadowAttenuation))
                          + mainLight.color * (spec * mainLight.shadowAttenuation);

                // Internal frost scatter along jagged spiderweb fractures (readable in shadow and from Radar!)
                lit += _CrackColor.rgb * saturate(crackTop * 0.65 + crackFine * 0.40 + crackDeep * 0.25) * 0.26 * (1.0 - edgeFrost * 0.6);

                // Bleak overcast ash-pewter sky grazing reflection (no cartoon cyan!)
                lit += half3(0.24, 0.26, 0.25) * fresnel * (1.0 - edgeFrost * 0.82) * 0.42;

                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    for (uint li = 0u; li < lightCount; li++)
                    {
                        Light addLight = GetAdditionalLight(li, input.positionWS);
                        float addNdotL = saturate(dot(iceN, addLight.direction));
                        float3 addH = normalize(addLight.direction + V);
                        float addSpec = pow(saturate(dot(iceN, addH)), _SpecularPower * 0.65) * _SpecularStrength * 1.15 * (1.0 - edgeFrost * 0.8);
                        half atten = addLight.distanceAttenuation * addLight.shadowAttenuation;
                        lit += (albedo * addNdotL + addSpec) * addLight.color * atten;
                    }
                #endif

                lit = MixFog(lit, input.fogFactor);
                return half4(lit, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
