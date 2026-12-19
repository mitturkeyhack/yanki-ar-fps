Shader "YANKI/UI/DamageBloodVignette"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        _Intensity ("Hit Red Intensity", Range(0, 1)) = 0.0
        _LowHpPulse ("Low HP Heartbeat Pulse", Range(0, 1)) = 0.0
        _HitAngle ("Directional Hit Angle (Rad)", Float) = 0.0
        _DirStrength ("Directional Edge Boost", Range(0, 1)) = 0.0
        _BloodColor ("Arterial Crimson Color", Color) = (0.78, 0.03, 0.04, 1)
        _EdgeColor ("Deep Edge Crimson", Color) = (0.38, 0.0, 0.01, 1)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off Lighting Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
                float _LowHpPulse;
                float _HitAngle;
                float _DirStrength;
                float4 _BloodColor;
                float4 _EdgeColor;
            CBUFFER_END

            // Procedural organic splatter / arterial edge noise (zero texture memory overhead!)
            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1));
                float d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 centered = IN.uv * 2.0 - 1.0;
                float dist = length(centered * float2(1.0, 1.12));

                // Organic splatter veins near screen border
                float n1 = vnoise(IN.uv * 9.0 + float2(0.0, _Time.y * 0.15));
                float n2 = vnoise(IN.uv * 22.0 - float2(_Time.y * 0.25, 0.0));
                float organic = n1 * 0.65 + n2 * 0.35;

                // Edge vignette mask
                float edge = smoothstep(0.46, 1.38, dist + (organic - 0.5) * 0.26);

                // Directional edge flare pointing toward attacker
                float2 dirVec = float2(sin(_HitAngle), cos(_HitAngle));
                float dirDot = saturate(dot(normalize(centered + 0.0001), dirVec));
                float dirFlare = pow(dirDot, 3.0) * smoothstep(0.32, 1.05, dist) * _DirStrength;

                // Heartbeat low-HP pulse
                float beat = (0.55 + 0.45 * pow(abs(sin(_Time.y * 4.2)), 3.0)) * _LowHpPulse;

                float totalAlpha = saturate(edge * (_Intensity * 0.92 + beat * 0.65) + dirFlare * 0.85);
                half3 col = lerp(_BloodColor.rgb, _EdgeColor.rgb, saturate(dist * 0.72));
                // Bright arterial edge highlight on fresh impact
                col += half3(0.32, 0.02, 0.02) * dirFlare;

                return half4(col, totalAlpha);
            }
            ENDHLSL
        }
    }
}
