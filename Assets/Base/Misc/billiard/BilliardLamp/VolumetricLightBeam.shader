Shader "Game/Lighting/VolumetricLightBeam"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color (Top / Center)", Color) = (1.0, 0.86, 0.62, 1.0)
        [HDR] _OuterColor ("Outer Color (Skirt / Bottom)", Color) = (1.0, 0.64, 0.30, 1.0)
        _Intensity ("Intensity", Range(0, 4)) = 0.55

        [Header(Cone Shaping)]
        _FresnelPower ("Edge Softness (Fresnel)", Range(0.5, 6.0)) = 2.2
        _CoreFocus ("Core Concentration", Range(0.5, 6.0)) = 2.4
        _TopFade ("Top Rim Fade", Range(0.01, 0.4)) = 0.08
        _BottomFadeStart ("Bottom Fade Start", Range(0.1, 0.99)) = 0.55
        _LengthFalloff ("Length Falloff", Range(0.2, 4.0)) = 1.35

        [Header(Depth And Camera Fade)]
        _SoftDepthFade ("Soft Geometry Intersection", Range(0.05, 2.0)) = 0.55
        _CameraFadeStart ("Camera Fade Start", Range(0.1, 3.0)) = 0.45
        _CameraFadeEnd ("Camera Fade End", Range(0.5, 6.0)) = 1.65
        _BackFaceWeight ("Back Face Weight", Range(0.0, 1.0)) = 0.55

        [Header(Animated Smoke And Shafts)]
        _NoiseScale ("Smoke Scale", Range(0.2, 5.0)) = 1.35
        _NoiseStrength ("Smoke Contrast", Range(0.0, 1.0)) = 0.55
        _SmokeSpeed ("Smoke Drift (XYZ = Vel, W = Swirl)", Vector) = (0.045, 0.13, -0.035, 0.08)
        _RayStrength ("God-Ray Striations", Range(0.0, 0.8)) = 0.22
        _RayDensity ("Ray Count", Range(2.0, 24.0)) = 9.0
        _RaySpeed ("Ray Shimmer Speed", Range(0.0, 1.0)) = 0.12
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "VolumetricLightBeam"
            Blend One One
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _OuterColor;
                half _Intensity;
                half _FresnelPower;
                half _CoreFocus;
                half _TopFade;
                half _BottomFadeStart;
                half _LengthFalloff;
                half _SoftDepthFade;
                half _CameraFadeStart;
                half _CameraFadeEnd;
                half _BackFaceWeight;
                half _NoiseScale;
                half _NoiseStrength;
                float4 _SmokeSpeed;
                half _RayStrength;
                half _RayDensity;
                half _RaySpeed;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                float4 screenPos : TEXCOORD4;
                float eyeDepth : TEXCOORD5;
            };

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float ValueNoise3D(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);

                float n000 = Hash31(i + float3(0.0, 0.0, 0.0));
                float n100 = Hash31(i + float3(1.0, 0.0, 0.0));
                float n010 = Hash31(i + float3(0.0, 1.0, 0.0));
                float n110 = Hash31(i + float3(1.0, 1.0, 0.0));
                float n001 = Hash31(i + float3(0.0, 0.0, 1.0));
                float n101 = Hash31(i + float3(1.0, 0.0, 1.0));
                float n011 = Hash31(i + float3(0.0, 1.0, 1.0));
                float n111 = Hash31(i + float3(1.0, 1.0, 1.0));

                float nx00 = lerp(n000, n100, u.x);
                float nx10 = lerp(n010, n110, u.x);
                float nx01 = lerp(n001, n101, u.x);
                float nx11 = lerp(n011, n111, u.x);

                float nxy0 = lerp(nx00, nx10, u.y);
                float nxy1 = lerp(nx01, nx11, u.y);

                return lerp(nxy0, nxy1, u.z);
            }

            float SmokeFbm(float3 worldPos)
            {
                float t = _Time.y;
                float3 p1 = worldPos * _NoiseScale - _SmokeSpeed.xyz * t;
                float n1 = ValueNoise3D(p1);

                // Second octave with gentle swirl and counter-drift for organic convection curls.
                float3 swirlOffset = float3(
                    sin(worldPos.y * 1.4 + t * _SmokeSpeed.w * 2.1),
                    0.0,
                    cos(worldPos.y * 1.1 - t * _SmokeSpeed.w * 1.7)) * 0.28;
                float3 p2 = (worldPos + swirlOffset) * (_NoiseScale * 2.15) - _SmokeSpeed.xyz * (t * 1.55) + float3(17.3, 9.1, 4.7);
                float n2 = ValueNoise3D(p2);

                float3 p3 = worldPos * (_NoiseScale * 4.1) - _SmokeSpeed.xyz * (t * 2.2) + float3(3.7, 29.4, 11.2);
                float n3 = ValueNoise3D(p3);

                return n1 * 0.56 + n2 * 0.30 + n3 * 0.14;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionOS = input.positionOS;
                output.uv = input.uv;
                output.screenPos = ComputeScreenPos(output.positionCS);
                output.eyeDepth = -posInputs.positionVS.z;
                return output;
            }

            half4 Frag(Varyings input, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 viewVec = _WorldSpaceCameraPos - input.positionWS;
                float camDist = length(viewVec);
                float3 viewDirWS = viewVec / max(camDist, 1e-4);

                float3 normalWS = normalize(input.normalWS);
                float ndotv = abs(dot(normalWS, viewDirWS));

                // Soft silhouette edge dissolve so no polygon edge is ever visible.
                float ndotvSat = saturate(ndotv);
                float edgeSmooth = smoothstep(0.06, 0.98, ndotvSat);
                float fresnelEdge = pow(edgeSmooth, _FresnelPower);
                float coreWeight = pow(edgeSmooth, _CoreFocus);

                // Vertical profile: uv.y = 0 at shade lip, 1 at bottom skirt.
                float h = saturate(input.uv.y);
                float topFade = smoothstep(0.0, max(_TopFade, 1e-3), h);
                float bottomFade = 1.0 - smoothstep(_BottomFadeStart, 1.0, h);
                float lengthAtten = pow(saturate(1.0 - h * 0.85), _LengthFalloff);
                float verticalProfile = topFade * bottomFade * lengthAtten;

                // Soft scene depth intersection so the beam melts smoothly onto felt, balls, cues, and walls.
                float2 screenUV = input.screenPos.xy / max(input.screenPos.w, 1e-5);
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float depthDiff = sceneEyeDepth - input.eyeDepth;
                float softDepth = saturate(depthDiff / max(_SoftDepthFade, 1e-3));
                softDepth = smoothstep(0.0, 1.0, softDepth);

                // Smooth fade when the player walks directly into or through the cone.
                float cameraFade = smoothstep(_CameraFadeStart, max(_CameraFadeEnd, _CameraFadeStart + 0.05), camDist);

                // Seamless world-space animated smoke / cellar haze wisps.
                float smoke = SmokeFbm(input.positionWS);
                float smokeWisps = smoothstep(0.22, 0.88, smoke);
                float smokeMask = lerp(1.0 - _NoiseStrength, 1.0 + _NoiseStrength * 0.65, smokeWisps);

                // Subtle seamless angular god-ray striations descending from the lamp rim.
                float angle = atan2(input.positionOS.z, input.positionOS.x);
                float tRay = _Time.y * _RaySpeed;
                float raysA = sin(angle * _RayDensity + tRay * 1.3 + input.positionWS.x * 0.5) * 0.5 + 0.5;
                float raysB = cos(angle * (_RayDensity * 1.618) - tRay * 0.85 + input.positionWS.z * 0.5) * 0.5 + 0.5;
                float rayPattern = smoothstep(0.12, 0.95, raysA * 0.6 + raysB * 0.4);
                float rayMask = lerp(1.0 - _RayStrength * 0.55, 1.0 + _RayStrength * 0.55, rayPattern);

                // Balance front/back face contribution so overlapping faces never feel harsh.
                float faceWeight = isFrontFace ? 0.55 : (0.55 * _BackFaceWeight);

                // Subtle luminous golden pool right below the shade rim, blending into smoky amber shafts.
                float lipGlow = exp(-h * 5.6) * coreWeight * 0.24;
                float coreMix = saturate(coreWeight * (1.0 - h * 0.65) + lipGlow);
                half3 beamColor = lerp(_OuterColor.rgb, _CoreColor.rgb, coreMix);

                float alpha = fresnelEdge * verticalProfile * softDepth * cameraFade * smokeMask * rayMask * faceWeight * _Intensity;
                alpha += fresnelEdge * topFade * lipGlow * softDepth * cameraFade * faceWeight * _Intensity * 0.40;
                return half4(beamColor * alpha, saturate(alpha));
            }
            ENDHLSL
        }
    }

    Fallback Off
}
