Shader "ProjectPortal/Water Stream"
{
    Properties
    {
        _BaseColor("Water Color", Color) = (0.62, 0.88, 0.99, 0.58)
        _FoamColor("Specular Highlight", Color) = (0.98, 0.995, 1.0, 0.96)
        _ScrollSpeed("Scroll Speed", Float) = 12.0
        _NoiseScale("Noise Scale", Float) = 14.0
        _Alpha("Alpha", Range(0.0, 1.0)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+15" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "WaterStream"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _FoamColor;
                float _ScrollSpeed;
                float _NoiseScale;
                half _Alpha;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float t = _Time.y;
                float u = input.uv.x;
                float vDist = abs(input.uv.y * 2.0 - 1.0);

                // Rounded droplet-like head and tail caps so each squirt reads as real liquid, not a laser.
                half endCap = saturate(smoothstep(0.0, 0.07, u) * smoothstep(1.0, 0.88, u));

                // Surface tension beading (Rayleigh-Plateau instability): water pinches into rounded droplets as it flies!
                float beadWave = sin(u * 26.0 - t * _ScrollSpeed * 1.4) * 0.5 + 0.5;
                float turb = ValueNoise(float2(u * _NoiseScale - t * _ScrollSpeed, input.uv.y * 4.5));
                float pinch = lerp(0.92, 0.56, u * 0.85) - (1.0 - beadWave) * lerp(0.06, 0.34, u) - (1.0 - turb) * 0.14;

                half liquidBody = smoothstep(pinch, pinch * 0.32, vDist);

                // Clear-liquid look: translucent glassy interior + crisp bright wet rim & offset sunlight specular streak.
                half glassRim = smoothstep(pinch * 0.45, pinch * 0.92, vDist) * liquidBody;
                float specV = abs(input.uv.y - 0.32);
                half wetSpecular = smoothstep(0.20, 0.02, specV) * liquidBody * (0.65h + 0.35h * (half)beadWave);
                half aeratedFoam = smoothstep(0.58, 0.88, turb) * liquidBody * (0.35h + 0.65h * (half)u);

                half3 col = lerp(_BaseColor.rgb, _FoamColor.rgb, saturate(wetSpecular * 0.92h + glassRim * 0.45h + aeratedFoam * 0.55h));
                col *= input.color.rgb;

                // Translucent core (reads like real clear water rather than opaque paint/laser) + opaque bright highlights.
                half baseAlpha = lerp(_BaseColor.a * 0.68h, 0.94h, saturate(wetSpecular * 0.85h + glassRim * 0.55h + aeratedFoam * 0.4h));
                half finalAlpha = saturate(liquidBody * endCap * baseAlpha * _Alpha * input.color.a);
                clip(finalAlpha - 0.02h);
                return half4(col, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
