Shader "ProjectPortal/Entity Capture Overlay"
{
    Properties
    {
        [HDR] _WarmColor("Early Capture Color", Color) = (1.0, 0.44, 0.08, 1.0)
        [HDR] _ReadyColor("High Capture Color", Color) = (0.14, 0.94, 1.0, 1.0)
        _CaptureProgress("Capture Progress", Range(0.0, 1.0)) = 0.0
        _ActiveWeight("Active Tether Weight", Range(0.0, 1.0)) = 0.0
        _SurgeFlash("Surge Flash", Range(0.0, 1.0)) = 0.0
        _StruggleFlash("Struggle Flash", Range(0.0, 1.0)) = 0.0
        _BoundsMinY("World Bounds Min Y", Float) = 0.0
        _BoundsMaxY("World Bounds Max Y", Float) = 2.0
        _ShellExtrude("Shell Extrude", Range(0.0, 0.06)) = 0.012
        _HexScale("Hex Lattice Scale", Float) = 7.5
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Back
        ZTest LEqual

        Pass
        {
            Name "EntityCaptureOverlay"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WarmColor;
                half4 _ReadyColor;
                float _CaptureProgress;
                half _ActiveWeight;
                half _SurgeFlash;
                half _StruggleFlash;
                float _BoundsMinY;
                float _BoundsMaxY;
                float _ShellExtrude;
                float _HexScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
            };

            // Procedural 2D hexagonal grid distance (0 at cell border, >0 inside cell).
            float HexEdgeDistance(float2 p)
            {
                const float2 r = float2(1.0, 1.7320508);
                const float2 h = r * 0.5;
                float2 a = fmod(p, r) - h;
                float2 b = fmod(p - h, r) - h;
                float2 gv = dot(a, a) < dot(b, b) ? a : b;
                float2 ag = abs(gv);
                float edge = max(dot(ag, normalize(r)), ag.x);
                return 0.5 - edge;
            }

            // Triplanar hex lattice so every mesh (even without clean UVs) gets crisp uniform shield cells.
            float TriplanarHexGrid(float3 worldPos, float3 worldNormal, float scale)
            {
                float3 blend = abs(worldNormal);
                blend = pow(blend, 3.0);
                blend /= max(dot(blend, float3(1.0, 1.0, 1.0)), 0.0001);

                float hx = HexEdgeDistance(worldPos.zy * scale);
                float hy = HexEdgeDistance(worldPos.xz * scale);
                float hz = HexEdgeDistance(worldPos.xy * scale);
                float edgeDist = hx * blend.x + hy * blend.y + hz * blend.z;
                return 1.0 - smoothstep(0.025, 0.095, edgeDist);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 worldPosRaw = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                // Subtle energetic shell inflation + trembling vibration scaled by capture progress & struggle.
                float t = _Time.y;
                float ripple = sin(worldPosRaw.y * 16.0 - t * (10.0 + _CaptureProgress * 18.0)) * 0.35 + 0.65;
                float extrude = _ShellExtrude * (0.65 + _CaptureProgress * 0.9 + _StruggleFlash * 1.1) * ripple;
                float3 extrudedWS = worldPosRaw + normalize(normalWS) * extrude;

                output.positionWS = extrudedWS;
                output.normalWS = normalWS;
                output.viewDirWS = GetWorldSpaceViewDir(extrudedWS);
                output.positionCS = TransformWorldToHClip(extrudedWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_ActiveWeight <= 0.005h) discard;

                float3 N = normalize(input.normalWS);
                float3 V = normalize(input.viewDirWS);
                float t = _Time.y;

                // Normalized vertical height along the entity [0 = feet .. 1 = head].
                float heightSpan = max(0.25, _BoundsMaxY - _BoundsMinY);
                float heightNorm = saturate((input.positionWS.y - _BoundsMinY) / heightSpan);

                // Rising containment veil fills upward across the monster as capture progress builds.
                float fillFront = lerp(0.18, 1.08, _CaptureProgress);
                half belowFill = 1.0h - smoothstep(fillFront - 0.14, fillFront + 0.04, heightNorm);
                half waveFront = exp(-abs(heightNorm - fillFront) * 18.0);

                // Crisp Fresnel energy rim hugging every claw, limb, and silhouette edge.
                half NdotV = saturate(dot(N, V));
                half fresnel = pow(1.0h - NdotV, 2.25h);

                // Scrolling triplanar hex shield lattice directly on the animated model.
                float3 scrollPos = input.positionWS - float3(0.0, t * (0.35 + _CaptureProgress * 0.95), 0.0);
                half hexLines = (half)TriplanarHexGrid(scrollPos, N, _HexScale);

                // Subtle upward scanline shimmer that accelerates near 100%.
                float scan = 0.5 + 0.5 * sin(input.positionWS.y * 24.0 - t * (7.0 + _CaptureProgress * 16.0));
                half scanBand = smoothstep(0.72, 0.99, scan) * 0.38h;

                // Saturated 3-stop energy transition: fiery amber-orange -> vivid cyan-teal -> blazing electric cyan
                // (avoids desaturated grey-white in the middle of a linear orange->cyan RGB lerp).
                half3 midColor = half3(0.18h, 0.82h, 0.95h);
                half p = (half)_CaptureProgress;
                half3 shieldColor = p < 0.45h
                    ? lerp(_WarmColor.rgb, midColor, saturate(p / 0.45h))
                    : lerp(midColor, _ReadyColor.rgb, saturate((p - 0.45h) / 0.55h));
                shieldColor = lerp(shieldColor, half3(0.85h, 1.0h, 1.0h) * 2.0h, _SurgeFlash);
                shieldColor = lerp(shieldColor, half3(1.0h, 0.16h, 0.08h) * 2.1h, _StruggleFlash);

                // Combine: Fresnel coat across entire silhouette + crisp hex shield below fill wave + bright leading edge.
                half bodyLattice = hexLines * (0.24h + 0.76h * belowFill) * (0.40h + 0.60h * fresnel + 0.30h * p);
                half rimGlow = fresnel * (0.62h + 0.68h * belowFill + 0.38h * p);
                half leadingGlow = waveFront * (0.60h + 0.50h * hexLines);

                half intensity = saturate(rimGlow * 0.75h + bodyLattice * 1.15h + leadingGlow * 1.05h + scanBand * belowFill * 0.8h);

                half3 hotEdgeTint = shieldColor * (leadingGlow * 0.45h + fresnel * p * 0.25h);
                half3 finalRgb = shieldColor * intensity * (1.15h + p * 0.65h) + hotEdgeTint;
                half finalAlpha = saturate(intensity * _ActiveWeight * (0.58h + 0.34h * p));

                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
