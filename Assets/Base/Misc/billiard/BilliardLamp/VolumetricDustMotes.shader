Shader "Game/Lighting/VolumetricDustMotes"
{
    Properties
    {
        [HDR] _Tint ("Mote Tint", Color) = (1.0, 0.85, 0.58, 1.0)
        _Softness ("Edge Softness", Range(1.0, 10.0)) = 4.2
        _CoreBoost ("Core Sparkle Boost", Range(0.0, 3.0)) = 1.15
        _SoftDepthFade ("Soft Geometry Fade", Range(0.05, 1.0)) = 0.25
        _CameraFadeStart ("Camera Fade Start", Range(0.1, 1.5)) = 0.35
        _CameraFadeEnd ("Camera Fade End", Range(0.4, 3.0)) = 1.1
        _TwinkleSpeed ("Twinkle Speed", Range(0.0, 4.0)) = 1.25
        _TwinkleAmount ("Twinkle Strength", Range(0.0, 0.85)) = 0.45

        [Header(Light Cone Illumination Mask)]
        _ConeOriginWS ("Center Shade Lip World Pos", Vector) = (12.49, -47.20, -5.27, 1.0)
        _ConeParams ("X=ZSpacing, Y=TopRadius, Z=SlopeTan, W=MaxDrop", Vector) = (1.04, 0.20, 0.62, 2.25)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+1"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "VolumetricDustMotes"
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
                half4 _Tint;
                half _Softness;
                half _CoreBoost;
                half _SoftDepthFade;
                half _CameraFadeStart;
                half _CameraFadeEnd;
                half _TwinkleSpeed;
                half _TwinkleAmount;
                float4 _ConeOriginWS;
                float4 _ConeParams;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 color : COLOR;
                float2 uv : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                float eyeDepth : TEXCOORD3;
            };

            float EvaluateSingleConeIllum(float3 worldPos, float3 lipPos, float topR, float slopeTan, float maxDrop)
            {
                float drop = lipPos.y - worldPos.y;
                if (drop <= 0.0 || drop >= maxDrop)
                    return 0.0;

                float allowedR = topR + drop * slopeTan;
                float2 horiz = worldPos.xz - lipPos.xz;
                float rNorm = length(horiz) / max(allowedR, 1e-3);

                float radial = 1.0 - smoothstep(0.45, 1.0, rNorm);
                float topSmooth = smoothstep(0.03, 0.22, drop);
                float botSmooth = 1.0 - smoothstep(maxDrop * 0.72, maxDrop, drop);
                float atten = 1.0 / (1.0 + drop * 0.55);
                return radial * topSmooth * botSmooth * atten;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.color = input.color;
                output.uv = input.uv;
                output.screenPos = ComputeScreenPos(output.positionCS);
                output.eyeDepth = -posInputs.positionVS.z;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 centered = input.uv * 2.0 - 1.0;
                float r2 = dot(centered, centered);
                clip(1.0 - r2);

                // Only illuminate dust motes physically inside the 3 downward spotlight cones.
                float coneIllum = 1.0;
                if (_ConeOriginWS.w > 0.5)
                {
                    float zSp = _ConeParams.x;
                    float topR = _ConeParams.y;
                    float slope = _ConeParams.z;
                    float maxD = _ConeParams.w;
                    float c0 = EvaluateSingleConeIllum(input.positionWS, _ConeOriginWS.xyz + float3(0.0, 0.0, -zSp), topR, slope, maxD);
                    float c1 = EvaluateSingleConeIllum(input.positionWS, _ConeOriginWS.xyz, topR, slope, maxD);
                    float c2 = EvaluateSingleConeIllum(input.positionWS, _ConeOriginWS.xyz + float3(0.0, 0.0, zSp), topR, slope, maxD);
                    coneIllum = saturate(c0 + c1 + c2);
                    clip(coneIllum - 0.005);
                }

                // Smooth Gaussian halo plus crisp luminous dust center.
                float halo = exp(-r2 * _Softness) * saturate(1.0 - r2);
                float core = exp(-r2 * (_Softness * 3.8)) * _CoreBoost;
                float shape = halo + core;

                // Soft scene depth fade so motes vanish smoothly near surfaces.
                float2 screenUV = input.screenPos.xy / max(input.screenPos.w, 1e-5);
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float depthFade = saturate((sceneEyeDepth - input.eyeDepth) / max(_SoftDepthFade, 1e-3));

                // Smooth near-camera fade so specks never pop in front of the player's eyes.
                float camDist = length(_WorldSpaceCameraPos - input.positionWS);
                float camFade = smoothstep(_CameraFadeStart, max(_CameraFadeEnd, _CameraFadeStart + 0.05), camDist);

                // Gentle continuous rotational glint as each mote drifts through the spotlight.
                float phase = input.positionWS.x * 9.3 + input.positionWS.y * 13.7 + input.positionWS.z * 7.9;
                float glint = 0.5 + 0.5 * sin(_Time.y * _TwinkleSpeed + phase);
                float twinkle = lerp(1.0 - _TwinkleAmount, 1.0 + _TwinkleAmount * 0.5, glint * glint);

                half3 rgb = _Tint.rgb * input.color.rgb;
                float alpha = shape * coneIllum * depthFade * camFade * twinkle * input.color.a * _Tint.a;
                return half4(rgb * alpha, saturate(alpha));
            }
            ENDHLSL
        }
    }

    Fallback Off
}
