Shader "Game/Items/Outline Mask"
{
    Properties
    {
        _OutlineMaxDistance ("Max Distance", Range(1.0, 20.0)) = 5.0
        _OutlineFadeStart ("Fade Start Distance", Range(0.5, 19.0)) = 3.0
        _DepthBias ("Depth Bias (m)", Range(0.0, 0.5)) = 0.06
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
            Name "ItemOutlineMask"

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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _OutlineMaxDistance;
                float _OutlineFadeStart;
                float _DepthBias;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float dist = distance(input.positionWS, _WorldSpaceCameraPos);
                float fadeRange = max(_OutlineMaxDistance - _OutlineFadeStart, 0.001);
                float fade = saturate((_OutlineMaxDistance - dist) / fadeRange);
                fade = fade * fade * (3.0 - 2.0 * fade);

                if (fade <= 0.001)
                    return half4(0.0, 0.0, 0.0, 0.0);

                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float rawSceneDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                float fragEyeDepth = LinearEyeDepth(input.positionCS.z, _ZBufferParams);

                float isVisible = (fragEyeDepth <= sceneEyeDepth + _DepthBias) ? 1.0 : 0.0;

                return half4((half)fade, (half)(fade * isVisible), 0.0, 1.0);
            }
            ENDHLSL
        }
    }
}
