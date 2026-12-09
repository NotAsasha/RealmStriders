Shader "ProjectPortal/Containment Field"
{
    Properties
    {
        [HDR] _IntactColor("Primary Vortex Color", Color) = (1.0, 0.45, 0.10, 1.0)
        [HDR] _WeakenedColor("Weak Shard Color", Color) = (0.16, 0.90, 1.0, 0.95)
        [HDR] _ReadyColor("High Progress Color", Color) = (0.16, 0.96, 1.0, 1.0)
        _TotalStars("Weak Shard Count", Float) = 1.0
        _EffectiveStars("Effective Stars", Float) = 1.0
        _CaptureProgress("Capture Progress", Range(0.0, 1.0)) = 0.0
        _Alpha("Overall Alpha", Range(0.0, 1.0)) = 1.0
        _SurgeFlash("Surge Flash", Range(0.0, 1.0)) = 0.0
        _StruggleFlash("Struggle Flash", Range(0.0, 1.0)) = 0.0
        _ExpiringPulse("Expiring Pulse", Range(0.0, 1.0)) = 0.0
        _Mode("Mode (0=WeakShards, 1=GroundVortex)", Float) = 0.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+25" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "ContainmentField"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _IntactColor;
                half4 _WeakenedColor;
                half4 _ReadyColor;
                float _TotalStars;
                float _EffectiveStars;
                float _CaptureProgress;
                half _Alpha;
                half _SurgeFlash;
                half _StruggleFlash;
                half _ExpiringPulse;
                float _Mode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            // Mode 0: Compact fractured cyan vulnerability shards showing ONLY active Weak stacks
            // (never reveals the monster's secret total/remaining stars, preserving Scanner's role).
            half4 FragWeakShards(Varyings input)
            {
                float count = max(1.0, floor(_TotalStars + 0.5));
                float t = _Time.y;

                float cellX = input.uv.x * count;
                float idx = floor(cellX);
                float localX = frac(cellX) * 2.0 - 1.0;
                float localY = input.uv.y * 2.0 - 1.0;

                // Crisp downward-pointing vulnerability chevron / cracked diamond sigil.
                float d = abs(localX) * 1.15 + abs(localY);
                float aa = max(fwidth(d), 0.04);

                // Clean diagonal shatter crack through the rune so it reads unmistakably as "weakened/cracked".
                float crackDist = abs(localX - localY * 0.65);
                half crackCut = smoothstep(0.06, 0.13, crackDist);

                half outerMask = 1.0h - smoothstep(0.72 - aa, 0.72 + aa, d);
                half innerCut = smoothstep(0.38 - aa, 0.38 + aa, d);
                half innerCore = 1.0h - smoothstep(0.24 - aa, 0.24 + aa, d);

                half shape = saturate((outerMask * innerCut + innerCore * 0.55h) * crackCut);

                float subtlePulse = 0.88 + 0.12 * sin(t * 4.5 + idx * 1.7);
                float expireBlink = 1.0 + _ExpiringPulse * 1.25 * (0.5 + 0.5 * sin(t * 18.0));

                half3 baseCol = lerp(_WeakenedColor.rgb, half3(0.72h, 0.42h, 1.0h), 0.22h);
                baseCol = lerp(baseCol, half3(1.0h, 0.62h, 0.16h), _ExpiringPulse * 0.55h);
                baseCol = lerp(baseCol, half3(0.90h, 1.0h, 1.0h) * 2.0h, _SurgeFlash);
                baseCol = lerp(baseCol, half3(1.0h, 0.22h, 0.12h) * 1.8h, _StruggleFlash);

                half alpha = saturate(shape * 0.90h * _Alpha * (half)(subtlePulse * expireBlink));
                clip(alpha - 0.02h);
                return half4(baseCol * (half)(1.25 * subtlePulse * expireBlink), alpha);
            }

            // Mode 1: Spinning Ghostbusters-style Floor Containment Trap Vortex beneath the monster's feet.
            half4 FragGroundVortex(Varyings input)
            {
                float2 p = input.uv * 2.0 - 1.0;
                float r = length(p);
                if (r > 1.0) discard;

                float t = _Time.y;
                float angle = atan2(p.y, p.x);

                // Smooth swirling spiral arms pulling inward toward the trap center.
                float spinSpeed = 2.6 + _CaptureProgress * 7.5;
                float spiralPhase = angle * 4.0 + r * (7.5 + _CaptureProgress * 6.0) - t * spinSpeed;
                float spiralArms = pow(saturate(0.5 + 0.5 * sin(spiralPhase)), 2.2);

                // Outer rotating containment ring + inner contracting capture ring.
                float outerRingDist = abs(r - 0.86);
                half outerRing = 1.0h - smoothstep(0.025, 0.075, outerRingDist);
                float outerTicks = smoothstep(-0.2, 0.2, sin(angle * 8.0 + t * spinSpeed * 0.6));
                outerRing *= (0.45h + 0.55h * (half)outerTicks);

                float innerRingRadius = lerp(0.58, 0.28, _CaptureProgress);
                half innerRing = 1.0h - smoothstep(0.02, 0.065, abs(r - innerRingRadius));

                // Soft glowing vortex core + radial falloff.
                half centerGlow = pow(saturate(1.0h - r * 1.15h), 2.4h) * (0.45h + 0.75h * (half)_CaptureProgress);
                half radialFade = smoothstep(1.0, 0.72, r) * smoothstep(0.04, 0.22, r);

                half vortexIntensity = saturate((half)spiralArms * radialFade * 0.85h + outerRing * 1.05h + innerRing * 1.15h + centerGlow);

                // Warm fiery Ghostbusters amber-orange shifting toward bright electric cyan near 100%.
                half3 warmCol = _IntactColor.rgb;
                half3 hotCol = lerp(warmCol, _ReadyColor.rgb, (half)(_CaptureProgress * 0.82));
                hotCol = lerp(hotCol, half3(0.92h, 1.0h, 1.0h) * 2.2h, _SurgeFlash);
                hotCol = lerp(hotCol, half3(1.0h, 0.16h, 0.08h) * 2.1h, _StruggleFlash);

                half3 finalRgb = hotCol * (1.25h + (half)_CaptureProgress * 0.75h) + half3(1.0h, 0.92h, 0.72h) * (innerRing * 0.65h + centerGlow * 0.5h);
                half finalAlpha = saturate(vortexIntensity * _Alpha * (0.62h + 0.38h * (half)_CaptureProgress));
                clip(finalAlpha - 0.015h);
                return half4(finalRgb, finalAlpha);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_Mode > 0.5)
                {
                    return FragGroundVortex(input);
                }
                return FragWeakShards(input);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
