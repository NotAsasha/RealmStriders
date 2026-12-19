Shader "Game/Enemies/Censor Mask"
{
    Properties
    {
        _CensorParams ("Censor Params (Strength, Heavy, Heat, Expand)", Vector) = (0.78, 0.35, 0.2, 0.0)
        _CensorSeed ("Censor Seed", Float) = 0.37
        _DepthBias ("Depth Bias (m)", Range(0.0, 0.5)) = 0.03
        _MaskJitterFPS ("Mask Wobble FPS", Range(2.0, 30.0)) = 10.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
        }

        Pass
        {
            Name "EnemyCensorMask"

            ZWrite Off
            ZTest Always
            Cull Off
            Blend One One
            BlendOp Max

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D_X_FLOAT(_EnemySceneDepthTex);
            float4 _EnemyDepthScaleBias;

            CBUFFER_START(UnityPerMaterial)
                float4 _CensorParams; // x = strength, y = heavy redact, z = dynamic heat, w = expand (m)
                float _CensorSeed;
                float _DepthBias;
                float _MaskJitterFPS;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 screenPos : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float expand = _CensorParams.w;

                if (expand > 0.0001)
                {
                    float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                    float fps = max(_MaskJitterFPS, 1.0);
                    float tStep = floor(_Time.y * fps) / fps;
                    float heat = saturate(_CensorParams.z);

                    // Stepped PS1-era silhouette shudder for heavy-censored parts (e.g. face/eye).
                    float wobble = (Hash11(tStep * 17.13 + _CensorSeed * 31.7 + dot(floor(positionWS * 6.0), float3(1.1, 2.3, 3.7))) - 0.5) * 2.0;
                    float pulse = 1.0 + heat * 0.45 + wobble * (0.28 + heat * 0.35);
                    positionWS += normalWS * (expand * max(pulse, 0.25));
                }

                output.positionCS = TransformWorldToHClip(positionWS);
                output.screenPos = ComputeScreenPos(output.positionCS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float strength = saturate(_CensorParams.x);
                if (strength <= 0.001)
                    discard;

                // Resolution-independent screen UV so depth occlusion is exact even when rendering into a half-res mask RT.
                float2 screenUV = saturate(input.screenPos.xy / max(input.screenPos.w, 0.0001));
                float2 depthUV = screenUV * _EnemyDepthScaleBias.xy + _EnemyDepthScaleBias.zw;
                float rawSceneDepth = SAMPLE_TEXTURE2D_X_LOD(_EnemySceneDepthTex, sampler_PointClamp, UnityStereoTransformScreenSpaceTex(depthUV), 0).r;
                float sceneEyeDepth = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                float fragEyeDepth = LinearEyeDepth(input.positionCS.z, _ZBufferParams);

                // Occlude cleanly behind walls and foreground props.
                if (fragEyeDepth > sceneEyeDepth + _DepthBias)
                    discard;

                float heavy = saturate(_CensorParams.y);
                float heat = saturate(_CensorParams.z);
                float closeness = 1.0 - saturate(fragEyeDepth / 24.0);

                return half4((half)strength, (half)heavy, (half)closeness, (half)heat);
            }
            ENDHLSL
        }
    }
}
