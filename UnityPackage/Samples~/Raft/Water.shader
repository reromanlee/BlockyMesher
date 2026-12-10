Shader "reromanlee/BlockyMesher/Samples/Water"
{
    Properties
    {
        [MainTexture] _BaseMap ("Water Texture", 2D) = "white" {}
        [MainColor] _BaseColor ("Water Tint", Color) = (0.21, 0.50, 0.74, 1)
        _DetailScale ("Secondary Ripple Scale", Range(0.2, 2.0)) = 0.618
        _DetailBlend ("Secondary Ripple Blend", Range(0, 1)) = 0.5
        _SubBiomeTint ("Sub-Biome Water Variation", Range(0, 0.35)) = 0.12
    }

    SubShader
    {
        PackageRequirements
        {
            "com.unity.render-pipelines.universal": "14.0.0"
        }

        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _DetailScale;
            half _DetailBlend;
            half _SubBiomeTint;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        half4 _BlockySkyColor;

        float2 ComputeSecondaryRippleUV(float2 rawUv, float4 scaleOffset, float detailScale)
        {
            float2 tiled = rawUv * scaleOffset.xy * detailScale;
            // 37-degree rotation + golden-ratio scale breaks periodic grid tiling; integer-matched counter-drift loops seamlessly.
            float2 rotated = float2(tiled.x * 0.7986355 - tiled.y * 0.6018150, tiled.x * 0.6018150 + tiled.y * 0.7986355);
            return rotated + float2(-scaleOffset.w, scaleOffset.z);
        }

        float HashWaterCell(int2 cell)
        {
            uint h = (uint)cell.x * 374761393u + (uint)cell.y * 668265263u + 1442695041u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (float)(h & 0xFFFFu) * (1.0 / 65535.0);
        }

        half SampleWaterMacroWave(float2 worldXZ)
        {
            float2 p = worldXZ * 0.045;
            int2 cell = (int2)floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            float n00 = HashWaterCell(cell);
            float n10 = HashWaterCell(cell + int2(1, 0));
            float n01 = HashWaterCell(cell + int2(0, 1));
            float n11 = HashWaterCell(cell + int2(1, 1));
            return (half)lerp(lerp(n00, n10, u.x), lerp(n01, n11, u.x), u.y);
        }
        ENDHLSL

        Pass
        {
            Name "SampleWaterForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 detailUv : TEXCOORD1;
                float2 worldXZ : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 worldPos = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(worldPos);
                output.uv = input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                output.detailUv = ComputeSecondaryRippleUV(input.uv, _BaseMap_ST, _DetailScale);
                output.worldXZ = worldPos.xz;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 primaryTexel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half3 detailTexel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.detailUv).rgb;
                half3 texel = lerp(primaryTexel, detailTexel, _DetailBlend);
                // Preserve crisp ripple contrast after two-layer mixing and add broad ocean depth-color drift.
                texel = saturate((texel - 0.72h) * 1.25h + 0.72h);
                half macroNoise = SampleWaterMacroWave(input.worldXZ);
                half3 waterTint = _BaseColor.rgb * lerp(half3(1.0h - _SubBiomeTint, 1.0h - _SubBiomeTint * 0.25h, 1.0h + _SubBiomeTint * 0.4h), half3(1.0h + _SubBiomeTint * 0.35h, 1.0h + _SubBiomeTint * 0.5h, 1.0h - _SubBiomeTint * 0.2h), macroNoise);
                half3 color = texel * waterTint * skyColor;
                return half4(MixFog(color, input.fogFactor), 1.0h);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "SampleWaterForward"
            ZWrite On

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _BaseMap;
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _DetailScale;
            half _DetailBlend;
            half _SubBiomeTint;
            half4 _BlockySkyColor;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 detailUv : TEXCOORD1;
                float2 worldXZ : TEXCOORD2;
                UNITY_FOG_COORDS(3)
            };

            float2 ComputeSecondaryRippleUV(float2 rawUv, float4 scaleOffset, float detailScale)
            {
                float2 tiled = rawUv * scaleOffset.xy * detailScale;
                float2 rotated = float2(tiled.x * 0.7986355 - tiled.y * 0.6018150, tiled.x * 0.6018150 + tiled.y * 0.7986355);
                return rotated + float2(-scaleOffset.w, scaleOffset.z);
            }

            float HashWaterCell(int2 cell)
            {
                uint h = (uint)cell.x * 374761393u + (uint)cell.y * 668265263u + 1442695041u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (float)(h & 0xFFFFu) * (1.0 / 65535.0);
            }

            half SampleWaterMacroWave(float2 worldXZ)
            {
                float2 p = worldXZ * 0.045;
                int2 cell = (int2)floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float n00 = HashWaterCell(cell);
                float n10 = HashWaterCell(cell + int2(1, 0));
                float n01 = HashWaterCell(cell + int2(0, 1));
                float n11 = HashWaterCell(cell + int2(1, 1));
                return (half)lerp(lerp(n00, n10, u.x), lerp(n01, n11, u.x), u.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_INITIALIZE_OUTPUT(Varyings, output);
                float3 worldPos = mul(unity_ObjectToWorld, float4(input.positionOS, 1.0)).xyz;
                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.uv = input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                output.detailUv = ComputeSecondaryRippleUV(input.uv, _BaseMap_ST, _DetailScale);
                output.worldXZ = worldPos.xz;
                UNITY_TRANSFER_FOG(output, output.positionCS);
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 primaryTexel = tex2D(_BaseMap, input.uv).rgb;
                half3 detailTexel = tex2D(_BaseMap, input.detailUv).rgb;
                half3 texel = lerp(primaryTexel, detailTexel, _DetailBlend);
                texel = saturate((texel - 0.72h) * 1.25h + 0.72h);
                half macroNoise = SampleWaterMacroWave(input.worldXZ);
                half3 waterTint = _BaseColor.rgb * lerp(half3(1.0h - _SubBiomeTint, 1.0h - _SubBiomeTint * 0.25h, 1.0h + _SubBiomeTint * 0.4h), half3(1.0h + _SubBiomeTint * 0.35h, 1.0h + _SubBiomeTint * 0.5h, 1.0h - _SubBiomeTint * 0.2h), macroNoise);
                half4 color = half4(texel * waterTint * skyColor, 1.0h);
                UNITY_APPLY_FOG(input.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }
}
