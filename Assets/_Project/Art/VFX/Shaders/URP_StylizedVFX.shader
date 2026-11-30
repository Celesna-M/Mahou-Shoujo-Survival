// Universal Stylized VFX Shader for Unity 6 URP (SRP Batcher + GPU Instancing + Soft Particles)
Shader "Custom/URP_StylizedVFX"
{
    Properties
    {
        [MainTexture] _NoiseTex ("Procedural Noise / Rune Texture", 2D) = "white" {}
        [HDR] _CoreColor ("Core HDR Color", Color) = (2.8, 3.4, 4.4, 1.0)
        [HDR] _EdgeColor ("Edge HDR Color", Color) = (0.12, 1.4, 4.5, 1.0)
        _ScrollSpeed ("UV Scroll Speed (XY)", Vector) = (1.1, -0.9, 0, 0)
        _DistortionStrength ("Distortion Strength", Range(0.0, 1.0)) = 0.26
        _DissolveThreshold ("Erosion / Dissolve Threshold", Range(0.0, 1.0)) = 0.30
        _Sharpness ("Cel Sharpness", Range(0.05, 0.99)) = 0.86
        _FresnelPower ("Fresnel Rim Power", Range(0.5, 6.0)) = 2.4
        _FresnelIntensity ("Fresnel Rim Glow", Range(0.0, 3.0)) = 1.5
        _SoftParticlesRange ("Soft Particles Depth Fade Range (0=Off)", Range(0.0, 3.0)) = 0.35
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Pass
        {
            Name "StylizedVFXUnlit"
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 uv         : TEXCOORD0;
                half4 color       : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 viewDirWS  : TEXCOORD2;
                half4 color       : COLOR;
                float fogCoord    : TEXCOORD3;
                float4 screenPos  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _NoiseTex_ST;
                half4 _CoreColor;
                half4 _EdgeColor;
                float4 _ScrollSpeed;
                float _DistortionStrength;
                float _DissolveThreshold;
                float _Sharpness;
                float _FresnelPower;
                float _FresnelIntensity;
                float _SoftParticlesRange;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.uv.xy = TRANSFORM_TEX(IN.uv.xy, _NoiseTex);
                // Pass ParticleSystem Custom1.xy (z = dissolve override, w = HDR glow multiplier)
                OUT.uv.zw = IN.uv.zw;
                OUT.normalWS = normInputs.normalWS;
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(posInputs.positionWS);
                OUT.color = IN.color;
                OUT.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                OUT.screenPos = ComputeScreenPos(posInputs.positionCS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float2 uv1 = IN.uv.xy + _ScrollSpeed.xy * _Time.y;
                float2 uv2 = IN.uv.xy * 1.6 - _ScrollSpeed.xy * _Time.y * 0.6;
                float dSample = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv2).r;
                float nVal = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv1 + (dSample - 0.5) * _DistortionStrength).r;

                float edgeMask = sin(saturate(IN.uv.y) * 3.14159265);
                float combined = nVal * (0.45 + 0.55 * edgeMask);

                float hdrMult = IN.uv.w > 0.001 ? IN.uv.w : 1.0;
                float dynDissolve = saturate(_DissolveThreshold + (1.0 - IN.color.a) * 0.65);
                float feather = lerp(0.26, 0.025, _Sharpness);
                float alphaMask = smoothstep(dynDissolve, dynDissolve + feather, combined);

                float coreBand = smoothstep(dynDissolve + 0.15, dynDissolve + 0.15 + feather * 1.4, combined);
                float edgeRim = smoothstep(dynDissolve, dynDissolve + feather * 2.2, combined) * (1.0 - coreBand);

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(IN.viewDirWS);
                float fresnel = pow(1.0 - saturate(abs(dot(N, V))), _FresnelPower) * _FresnelIntensity;

                // Optional URP Soft Particles depth fade (zero hard seams on ground domes/rings)
                float softFade = 1.0;
                if (_SoftParticlesRange > 0.001)
                {
                    float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 0.0001);
                    float rawDepth = SampleSceneDepth(screenUV);
                    float sceneEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                    float partEyeDepth = LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                    softFade = saturate((sceneEyeDepth - partEyeDepth) / _SoftParticlesRange);
                }

                half finalAlpha = saturate(alphaMask * IN.color.a * softFade);
                half3 finalColor = lerp(_EdgeColor.rgb, _CoreColor.rgb, coreBand) * hdrMult;
                finalColor += _EdgeColor.rgb * hdrMult * (fresnel + edgeRim * 0.85);
                finalColor *= IN.color.rgb;

                return half4(finalColor, finalAlpha);
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Particles/Unlit"
}
