Shader "Christmas/Snow Particle"
{
    Properties
    {
        _BaseMap ("Particle Texture", 2D) = "white" {}
        _BaseColor ("Tint Color", Color) = (0.95, 0.98, 1.0, 0.92)
        _NearFadeStart ("Near Camera Fade Start (m)", Range(0.05, 10.0)) = 0.95
        _NearFadeEnd ("Near Camera Fade End (m)", Range(0.2, 16.0)) = 2.40
        _FarFadeStart ("Far Distance Fade Start (m)", Range(10.0, 120.0)) = 28.0
        _FarFadeEnd ("Far Distance Fade End (m)", Range(15.0, 180.0)) = 55.0
        _FogBlend ("Fog Blend", Range(0.0, 1.0)) = 0.72
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "ChristmasSnowParticle"
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _NearFadeStart;
                float _NearFadeEnd;
                float _FarFadeStart;
                float _FarFadeEnd;
                float _FogBlend;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float eyeDepth : TEXCOORD1;
                float fogFactor : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.color = input.color * _BaseColor;
                output.eyeDepth = max(0.0, -posInputs.positionVS.z);
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half4 col = tex * input.color;

                float nearEnd = max(_NearFadeEnd, _NearFadeStart + 0.05);
                float farEnd = max(_FarFadeEnd, _FarFadeStart + 0.5);
                float nearFade = smoothstep(_NearFadeStart, nearEnd, input.eyeDepth);
                float farFade = 1.0 - smoothstep(_FarFadeStart, farEnd, input.eyeDepth);

                col.a *= (half)(nearFade * farFade);
                if (col.a <= 0.002h)
                    discard;

                half3 fogged = MixFog(col.rgb, input.fogFactor);
                col.rgb = lerp(col.rgb, fogged, (half)_FogBlend);
                return col;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
