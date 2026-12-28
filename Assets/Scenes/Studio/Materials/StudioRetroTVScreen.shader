Shader "Game/Studio/RetroTVScreen"
{
    Properties
    {
        [Header(Screen UV Remap for PF_Studio_RetroTV)]
        _UvBounds ("UV Bounds (X=uMin, Y=uMax, Z=vMin, W=vMax)", Vector) = (0.735, 0.956, 0.437, 0.779)
        _SwapAndFlip ("X=SwapUV, Y=FlipX, Z=FlipY", Vector) = (1, 0, 1, 0)

        [Header(CRT Look)]
        _Brightness ("Base Screen Brightness", Range(0.2, 4.0)) = 1.45
        _ScanlineCount ("CRT Scanline Count", Range(40.0, 240.0)) = 115.0
        _ScanlineDepth ("Scanline Darkness", Range(0.0, 0.85)) = 0.42
        _StaticStrength ("Analog Snow Strength", Range(0.0, 1.0)) = 0.32
        _HumBarSpeed ("Rolling Hum Bar Speed", Range(-2.0, 2.0)) = 0.28
        _HumBarStrength ("Hum Bar Strength", Range(0.0, 0.6)) = 0.22
        _GlitchStrength ("Tracking Tear Strength", Range(0.0, 1.0)) = 0.24
        _TubeVignette ("CRT Glass Vignette", Range(0.0, 1.5)) = 0.65
        _GlassSheen ("Glass Tube Sheen", Range(0.0, 0.6)) = 0.16

        [Header(Channel Palette)]
        [HDR] _IdleTint ("Standby Channel Tint", Color) = (0.76, 0.96, 1.12, 1.0)
        [HDR] _AlertColor ("ON AIR Alert Primary", Color) = (2.8, 0.16, 0.10, 1.0)
        [HDR] _AlertAccent ("ON AIR Alert Accent", Color) = (1.1, 0.04, 0.03, 1.0)

        [Header(Runtime Driven via MaterialPropertyBlock)]
        _AlertLevel ("ON AIR Alert Blend (0..1)", Range(0.0, 1.0)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "RetroTVScreen"
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _UvBounds;
                float4 _SwapAndFlip;
                half _Brightness;
                half _ScanlineCount;
                half _ScanlineDepth;
                half _StaticStrength;
                half _HumBarSpeed;
                half _HumBarStrength;
                half _GlitchStrength;
                half _TubeVignette;
                half _GlassSheen;
                half4 _IdleTint;
                half4 _AlertColor;
                half4 _AlertAccent;
                half _AlertLevel;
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
                float2 uv : TEXCOORD2;
                float objSeed : TEXCOORD3;
            };

            float Hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            // Classic 1970s/80s SMPTE broadcast color bars
            half3 EvaluateSmpteBars(float2 suv)
            {
                half3 bar;
                if (suv.y > 0.28)
                {
                    int idx = (int)floor(saturate(suv.x) * 7.0);
                    if (idx == 0) bar = half3(0.82, 0.82, 0.80);      // 75% White
                    else if (idx == 1) bar = half3(0.85, 0.78, 0.14); // Yellow
                    else if (idx == 2) bar = half3(0.14, 0.78, 0.82); // Cyan
                    else if (idx == 3) bar = half3(0.16, 0.74, 0.20); // Green
                    else if (idx == 4) bar = half3(0.76, 0.18, 0.74); // Magenta
                    else if (idx == 5) bar = half3(0.78, 0.14, 0.14); // Red
                    else bar = half3(0.14, 0.22, 0.82);               // Blue
                }
                else if (suv.y > 0.19)
                {
                    int idx = (int)floor(saturate(suv.x) * 7.0);
                    if (idx == 0) bar = half3(0.14, 0.22, 0.82);
                    else if (idx == 1) bar = half3(0.08, 0.08, 0.09);
                    else if (idx == 2) bar = half3(0.76, 0.18, 0.74);
                    else if (idx == 3) bar = half3(0.08, 0.08, 0.09);
                    else if (idx == 4) bar = half3(0.14, 0.78, 0.82);
                    else if (idx == 5) bar = half3(0.08, 0.08, 0.09);
                    else bar = half3(0.82, 0.82, 0.80);
                }
                else
                {
                    if (suv.x < 0.20) bar = half3(0.05, 0.18, 0.34);
                    else if (suv.x < 0.40) bar = half3(0.92, 0.92, 0.90);
                    else if (suv.x < 0.60) bar = half3(0.22, 0.06, 0.42);
                    else bar = half3(0.06, 0.06, 0.07);
                }
                return bar;
            }

            // Vintage circular TV test card + VHF snow
            half3 EvaluateTestCardAndSnow(float2 suv, float snow, float t)
            {
                float2 centered = (suv - 0.5) * float2(1.33, 1.0);
                float r = length(centered);
                float ringOuter = smoothstep(0.018, 0.004, abs(r - 0.38));
                float ringInner = smoothstep(0.014, 0.004, abs(r - 0.18));
                float crossX = smoothstep(0.009, 0.002, abs(centered.x)) * step(r, 0.42);
                float crossY = smoothstep(0.009, 0.002, abs(centered.y)) * step(r, 0.42);
                float grid = max(
                    smoothstep(0.018, 0.005, abs(frac(suv.x * 8.0) - 0.5)),
                    smoothstep(0.018, 0.005, abs(frac(suv.y * 6.0) - 0.5))) * 0.25;
                float card = saturate(max(max(ringOuter, ringInner), max(crossX, crossY)) + grid);

                float signalFade = 0.55 + 0.45 * sin(t * 0.75 + suv.y * 3.0);
                half3 base = lerp(half3(0.10, 0.16, 0.21), half3(0.75, 0.90, 0.96), card * signalFade);
                return lerp(base, half3(snow, snow * 1.04, snow * 1.12), 0.52);
            }

            // Dead-channel nostalgic cyan-grey VHF static with faint rolling broadcast ghost
            half3 EvaluateStaticChannel(float2 suv, float snow, float t, float seed)
            {
                float band = sin(suv.y * 18.0 + t * 2.4 + seed * 6.28) * 0.5 + 0.5;
                float ghost = smoothstep(0.65, 0.95, sin((suv.y + t * 0.14) * 9.0 + sin(suv.x * 5.0) * 0.6));
                half3 staticCol = half3(0.55, 0.80, 0.95) * (0.32 + snow * 0.72);
                staticCol += half3(0.18, 0.30, 0.38) * band * 0.35 + half3(0.35, 0.48, 0.55) * ghost * 0.28;
                return staticCol;
            }

            // ON AIR emergency red broadcast alert screen (flashing warning bars + heavy glitch)
            half3 EvaluateOnAirAlert(float2 suv, float snow, float t, float seed)
            {
                float strobe = 0.68 + 0.32 * sin(t * 6.2 + seed * 4.0);
                // Bold horizontal hazard band across middle + outer red signal stripes
                float centerBox = step(0.30, suv.y) * step(suv.y, 0.70) * step(0.10, suv.x) * step(suv.x, 0.90);
                float border = step(0.27, suv.y) * step(suv.y, 0.73) * step(0.07, suv.x) * step(suv.x, 0.93) - centerBox;

                // Diagonal caution chevrons on top/bottom bands
                float stripe = step(0.5, frac((suv.x * 6.0 + suv.y * 3.0) + t * 0.85));
                float outerBand = (step(0.80, suv.y) + step(suv.y, 0.20)) * stripe;

                // Center pulsing broadcast waveform line
                float waveY = 0.5 + 0.11 * sin(suv.x * 26.0 - t * 14.0 + seed * 10.0) * sin(suv.x * 3.14159);
                float waveLine = smoothstep(0.032, 0.008, abs(suv.y - waveY)) * centerBox;

                half3 col = _AlertAccent.rgb * (0.28 + 0.55 * snow);
                col += _AlertColor.rgb * (border * 0.85 + outerBand * 0.65 + waveLine * 1.15) * strobe;
                col += _AlertColor.rgb * centerBox * (0.20 + 0.22 * strobe);
                return col;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;

                // Stable deterministic seed per TV instance from object world origin
                float3 objPos = UNITY_MATRIX_M._m03_m13_m23;
                output.objSeed = Hash12(floor(objPos.xz * 2.0) + floor(objPos.y * 4.0));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Remap PF_Studio_RetroTV submesh UV rect to normalized [0..1] screen UV
                float uNorm = saturate((input.uv.x - _UvBounds.x) / max(_UvBounds.y - _UvBounds.x, 1e-4));
                float vNorm = saturate((input.uv.y - _UvBounds.z) / max(_UvBounds.w - _UvBounds.z, 1e-4));
                float2 suv = _SwapAndFlip.x > 0.5 ? float2(vNorm, uNorm) : float2(uNorm, vNorm);
                if (_SwapAndFlip.y > 0.5) suv.x = 1.0 - suv.x;
                if (_SwapAndFlip.z > 0.5) suv.y = 1.0 - suv.y;

                // Subtle CRT glass barrel curvature inside the screen rect
                float2 c = suv * 2.0 - 1.0;
                float r2 = dot(c, c);
                suv = saturate(0.5 + c * (0.5 + 0.045 * r2));

                float seed = input.objSeed;
                float alert = saturate(_AlertLevel);
                float t = _Time.y;
                float tStep = floor(t * 18.0 + seed * 31.0);

                // Sporadic horizontal VHS sync tear
                float tearRoll = frac(t * (0.22 + alert * 0.55) + seed * 3.7);
                float tearBand = exp(-abs(suv.y - tearRoll) * 32.0);
                float tearChance = step(0.62 - alert * 0.45, Hash11(floor(t * 2.5 + seed * 17.0)));
                float tearJitter = (Hash12(float2(floor(suv.y * 42.0), tStep)) - 0.5) * 0.14;
                suv.x = frac(suv.x + tearBand * tearChance * tearJitter * (_GlitchStrength + alert * 0.65));

                // Fine analog VHF snow (pixel-stepped horizontally for authentic RF grain)
                float2 snowGrid = float2(floor(suv.x * 110.0), floor(suv.y * 85.0));
                float snow = Hash12(snowGrid + float2(tStep * 1.37, seed * 97.1));

                // Choose one of 3 retro broadcast channels per TV instance
                half3 normalCol;
                if (seed < 0.36)
                {
                    normalCol = EvaluateSmpteBars(suv);
                    normalCol = lerp(normalCol, half3(snow, snow, snow), _StaticStrength * 0.55);
                }
                else if (seed < 0.68)
                {
                    normalCol = EvaluateTestCardAndSnow(suv, snow, t + seed * 12.0);
                }
                else
                {
                    normalCol = EvaluateStaticChannel(suv, snow, t, seed);
                }
                normalCol *= _IdleTint.rgb;

                // Blend smoothly into unmistakable ON AIR crimson broadcast alert
                half3 alertCol = EvaluateOnAirAlert(suv, snow, t, seed);
                half3 screenCol = lerp(normalCol, alertCol, alert);

                // Crisp horizontal CRT phosphor scanlines
                float scanWave = sin(suv.y * _ScanlineCount * 3.14159265) * 0.5 + 0.5;
                float scanMask = lerp(1.0 - _ScanlineDepth, 1.0, scanWave);

                // Rolling 50/60Hz AC power hum bar
                float humPhase = frac(suv.y + t * _HumBarSpeed + seed);
                float humBar = 1.0 + sin(humPhase * 6.2831853) * _HumBarStrength;

                // Subtle overall analog power flicker
                float flicker = 0.94 + 0.06 * Hash11(floor(t * 24.0 + seed * 53.0));

                // CRT glass corner shadow / bezel vignette
                float2 edgeD = abs(suv * 2.0 - 1.0);
                float cornerMask = saturate(1.0 - pow(max(edgeD.x, edgeD.y), 5.0) * 0.65);
                float vignette = saturate(1.0 - r2 * 0.32 * _TubeVignette) * cornerMask;

                half3 finalRgb = screenCol * scanMask * humBar * flicker * vignette * _Brightness;

                // Faint Fresnel glass tube sheen so screen still reads as curved glass at oblique angles
                float3 viewDir = normalize(_WorldSpaceCameraPos - input.positionWS);
                float fresnel = pow(1.0 - saturate(dot(normalize(input.normalWS), viewDir)), 3.2);
                finalRgb += lerp(half3(0.18, 0.24, 0.30), half3(0.35, 0.08, 0.07), alert) * fresnel * _GlassSheen;

                return half4(finalRgb, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/Unlit"
}
