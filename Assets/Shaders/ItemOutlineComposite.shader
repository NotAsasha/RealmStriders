Shader "Game/Items/Outline Composite"
{
    Properties
    {
        _VisibleColor ("Visible Color", Color) = (0.78, 0.96, 1.0, 0.92)
        _OccludedColor ("Occluded Color", Color) = (0.52, 0.84, 1.0, 0.34)
        _OutlineThickness ("Outline Thickness (px at 1080p)", Range(0.5, 6.0)) = 2.2
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        ZWrite Off
        ZTest Always
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "ItemOutlineComposite"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _VisibleColor;
                half4 _OccludedColor;
                float _OutlineThickness;
            CBUFFER_END

            half2 ReadMask(float2 uv)
            {
                float2 halfTexel = _BlitTexture_TexelSize.xy * 0.5;
                float2 limit = _BlitScaleBias.xy + _BlitScaleBias.zw;
                uv = clamp(uv, _BlitScaleBias.zw + halfTexel, limit - halfTexel);
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rg;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;
                half2 center = ReadMask(uv);
                if (center.r > 0.01h)
                    return half4(0.0h, 0.0h, 0.0h, 0.0h);

                float resolutionScale = _ScreenParams.y / 1080.0;
                float2 stepUV = _BlitTexture_TexelSize.xy * (_OutlineThickness * resolutionScale);
                float2 diagUV = stepUV * 0.70710678;

                half2 n0 = ReadMask(uv + float2( stepUV.x,  0.0));
                half2 n1 = ReadMask(uv + float2(-stepUV.x,  0.0));
                half2 n2 = ReadMask(uv + float2( 0.0,  stepUV.y));
                half2 n3 = ReadMask(uv + float2( 0.0, -stepUV.y));
                half2 n4 = ReadMask(uv + float2( diagUV.x,  diagUV.y));
                half2 n5 = ReadMask(uv + float2(-diagUV.x,  diagUV.y));
                half2 n6 = ReadMask(uv + float2( diagUV.x, -diagUV.y));
                half2 n7 = ReadMask(uv + float2(-diagUV.x, -diagUV.y));

                half2 maxNeighbor = max(max(max(n0, n1), max(n2, n3)), max(max(n4, n5), max(n6, n7)));
                half maxMask = maxNeighbor.r;
                if (maxMask <= 0.001h)
                    return half4(0.0h, 0.0h, 0.0h, 0.0h);

                half visRatio = saturate(maxNeighbor.g / max(maxMask, 0.0001h));
                half4 outlineColor = lerp(_OccludedColor, _VisibleColor, visRatio);
                outlineColor.a *= maxMask;
                return outlineColor;
            }
            ENDHLSL
        }
    }
}
