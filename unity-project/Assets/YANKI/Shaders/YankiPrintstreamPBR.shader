Shader "YANKI/URP/PrintstreamPBR"
{
    Properties
    {
        _BaseColor ("Pearl Base Color", Color) = (0.91, 0.92, 0.95, 1)
        _BaseMap ("Albedo Map", 2D) = "white" {}
        _PearlColorA ("Iridescent Shift A (Pink/Violet)", Color) = (0.95, 0.68, 0.94, 1)
        _PearlColorB ("Iridescent Shift B (Cyan/Aqua)", Color) = (0.52, 0.92, 0.98, 1)
        _PearlStrength ("Pearlescent Intensity", Range(0, 1)) = 0.55
        _PearlPower ("Fresnel Power", Range(1, 6)) = 2.6
        _Metallic ("Metallic", Range(0, 1)) = 0.25
        _Smoothness ("Smoothness", Range(0, 1)) = 0.78
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0, 2)) = 1.0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _BaseMap_ST;
                float4 _PearlColorA;
                float4 _PearlColorB;
                float _PearlStrength;
                float _PearlPower;
                float _Metallic;
                float _Smoothness;
                float _BumpScale;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs norm = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionCS = pos.positionCS;
                OUT.positionWS = pos.positionWS;
                OUT.normalWS = norm.normalWS;
                OUT.tangentWS = float4(norm.tangentWS, IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor;

                // Normal mapping
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale);
                float3 bitangentWS = cross(IN.normalWS, IN.tangentWS.xyz) * IN.tangentWS.w;
                float3 N = normalize(
                    normalTS.x * IN.tangentWS.xyz +
                    normalTS.y * bitangentWS +
                    normalTS.z * IN.normalWS
                );
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Printstream view-dependent pearlescent iridescence
                float NdotV = saturate(dot(N, V));
                float fresnel = pow(1.0 - NdotV, _PearlPower);
                float angleMix = saturate(dot(N, float3(0.5, 0.7, 0.3)) * 0.5 + 0.5);
                half3 irid = lerp(_PearlColorA.rgb, _PearlColorB.rgb, angleMix);
                half3 albedo = lerp(texCol.rgb, irid, fresnel * _PearlStrength);

                // URP Main Light + ARKit/ARCore Ambient SH Probe
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.bakedGI = SampleSH(N);

                SurfaceData surf = (SurfaceData)0;
                surf.albedo = albedo;
                surf.metallic = _Metallic;
                surf.smoothness = _Smoothness;
                surf.occlusion = 1.0;
                surf.alpha = 1.0;

                return UniversalFragmentPBR(inputData, surf);
            }
            ENDHLSL
        }
    }
}
