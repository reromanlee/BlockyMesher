Shader "reromanlee/BlockyMesher/Blocks"
{
    Properties
    {
        [NoScaleOffset] _Textures ("Block Textures", 2DArray) = "" {}
        [NoScaleOffset] _Occlusion ("Ambient Occlusion Tiles", 2DArray) = "" {}
        _OcclusionStrength ("Ambient Occlusion Strength", Range(0, 1)) = 1
        _DirectionalShading ("Directional Face Shading", Range(0, 1)) = 0
        _MinimumLight ("Minimum Light", Range(0, 1)) = 0
        _DarkestLightColor ("Darkest Light Color", Color) = (0, 0, 0, 1)
        _LightFalloff ("Light Falloff Curve", Range(0, 1)) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5

        // Render states configured per pass by BlockRegistry.
        [HideInInspector] _SrcBlend ("Source Blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth Write", Float) = 1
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
            half _OcclusionStrength;
            half _DirectionalShading;
            half _MinimumLight;
            half4 _DarkestLightColor;
            half _LightFalloff;
            half _Cutoff;
            float4 _Occlusion_TexelSize;
        CBUFFER_END

        TEXTURE2D_ARRAY(_Textures);
        SAMPLER(sampler_Textures);
        TEXTURE2D_ARRAY(_Occlusion);
        SAMPLER(sampler_Occlusion);

        // Set globally from C# via BlockLighting so day/night and cave darkness changes never rebuild meshes.
        half4 _BlockySkyColor;
        half4 _BlockyDarkestLightColor;

        half ApplyFalloffScalar(half level)
        {
            half clamped = saturate(level);
            return lerp(clamped, clamped * (2.0h - clamped), _LightFalloff);
        }

        half3 ApplyFalloffColor(half3 color)
        {
            half peak = max(color.r, max(color.g, color.b));
            if (peak <= 0.0001h)
            {
                return (half3)0.0h;
            }
            half curvedPeak = ApplyFalloffScalar(peak);
            return color * (curvedPeak / peak);
        }

        half3 ResolveDarkestLight()
        {
            return _BlockyDarkestLightColor.a > 0.001h
                ? _BlockyDarkestLightColor.rgb
                : max(_DarkestLightColor.rgb, (half3)_MinimumLight);
        }

        // Packed 12-byte UNorm8x4 layout matching SectionVertex.cs.
        struct Attributes
        {
            float4 positionAndCorner : POSITION;
            half4 blockLight : COLOR;
            float4 face : TEXCOORD0;
        };

        float2 UnpackUV(float3 pos, uint corner, uint faceIndex, uint isGreedy)
        {
            if (isGreedy == 0u)
            {
                // Corners follow FaceFrame clockwise winding: 0=(0,0), 1=(0,1), 2=(1,1), 3=(1,0).
                float u = (float)((corner >> 1u) & 1u);
                float v = (float)((corner ^ (corner >> 1u)) & 1u);
                return float2(u, v);
            }
            if (faceIndex == 0u)
            {
                return float2(pos.z, pos.y);
            }
            if (faceIndex == 1u)
            {
                return float2(16.0 - pos.z, pos.y);
            }
            if (faceIndex == 2u)
            {
                return float2(pos.x, pos.z);
            }
            if (faceIndex == 3u)
            {
                return float2(16.0 - pos.x, pos.z);
            }
            if (faceIndex == 4u)
            {
                return float2(16.0 - pos.x, pos.y);
            }
            return float2(pos.x, pos.y);
        }

        half FaceShade(uint faceIndex)
        {
            half shade = 0.80h;
            if (faceIndex == 2u)
            {
                shade = 1.0h;
            }
            else if (faceIndex <= 1u)
            {
                shade = 0.86h;
            }
            else if (faceIndex == 3u)
            {
                shade = 0.65h;
            }
            return lerp(1.0h, shade, _DirectionalShading);
        }

        void UnpackVertex(Attributes input, out float3 positionOS, out float2 uv, out uint faceIndex)
        {
            positionOS = round(input.positionAndCorner.xyz * 255.0);
            uint packed = (uint)round(input.positionAndCorner.w * 255.0);
            uint corner = packed & 3u;
            faceIndex = (packed >> 2u) & 7u;
            uint isGreedy = (packed >> 5u) & 1u;
            uv = UnpackUV(positionOS, corner, faceIndex, isGreedy);
        }
        ENDHLSL

        Pass
        {
            Name "BlockyForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma require 2darray
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _ALPHATEST_ON

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float2 layers : TEXCOORD1;
                half3 light : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionOS;
                float2 uv;
                uint faceIndex;
                UnpackVertex(input, positionOS, uv, faceIndex);

                output.positionCS = TransformObjectToHClip(positionOS);
                output.uv = uv;
                output.layers = round(input.face.xy * 255.0);

                // Normalized UNorm8 sky level (0..1 across any Landscape.LightLevels) and hue-preserving falloff curve.
                half skyLevel = ApplyFalloffScalar((half)input.face.z);
                half3 blockLight = ApplyFalloffColor(input.blockLight.rgb);
                half3 light = max(_BlockySkyColor.rgb * skyLevel, blockLight);
                output.light = max(light, ResolveDarkestLight()) * FaceShade(faceIndex);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 albedo = SAMPLE_TEXTURE2D_ARRAY(_Textures, sampler_Textures, input.uv, input.layers.x);
                #if defined(_ALPHATEST_ON)
                    clip(albedo.a - _Cutoff);
                #endif

                half occlusion = 1.0h;
                if (input.layers.y > 0.5)
                {
                    // Inset by half a texel and sample explicit mip 0 to avoid non-uniform branch LOD hazards on GLES3/WebGL2.
                    float2 occlusionUV = input.uv * (1.0 - _Occlusion_TexelSize.xy) + 0.5 * _Occlusion_TexelSize.xy;
                    occlusion = SAMPLE_TEXTURE2D_ARRAY_LOD(_Occlusion, sampler_Occlusion, occlusionUV, input.layers.y, 0).r;
                }

                half3 color = albedo.rgb * input.light * lerp(1.0h, occlusion, _OcclusionStrength);
                return half4(MixFog(color, input.fogFactor), albedo.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.5
            #pragma require 2darray
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_local _ _ALPHATEST_ON

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float layer : TEXCOORD1;
            };

            DepthVaryings DepthVert(Attributes input)
            {
                DepthVaryings output;
                float3 positionOS;
                float2 uv;
                uint faceIndex;
                UnpackVertex(input, positionOS, uv, faceIndex);

                output.positionCS = TransformObjectToHClip(positionOS);
                output.uv = uv;
                output.layer = round(input.face.x * 255.0);
                return output;
            }

            half DepthFrag(DepthVaryings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    clip(SAMPLE_TEXTURE2D_ARRAY(_Textures, sampler_Textures, input.uv, input.layer).a - _Cutoff);
                #endif
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "BlockyForward"
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            CGPROGRAM
            #pragma target 3.5
            #pragma require 2darray
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _ALPHATEST_ON
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_Textures);
            UNITY_DECLARE_TEX2DARRAY(_Occlusion);

            half _OcclusionStrength;
            half _DirectionalShading;
            half _MinimumLight;
            half4 _DarkestLightColor;
            half _LightFalloff;
            half _Cutoff;
            float4 _Occlusion_TexelSize;

            // Set globally from C# via BlockLighting so day/night and cave darkness changes never rebuild meshes.
            half4 _BlockySkyColor;
            half4 _BlockyDarkestLightColor;

            half ApplyFalloffScalar(half level)
            {
                half clamped = saturate(level);
                return lerp(clamped, clamped * (2.0h - clamped), _LightFalloff);
            }

            half3 ApplyFalloffColor(half3 color)
            {
                half peak = max(color.r, max(color.g, color.b));
                if (peak <= 0.0001h)
                {
                    return (half3)0.0h;
                }
                half curvedPeak = ApplyFalloffScalar(peak);
                return color * (curvedPeak / peak);
            }

            half3 ResolveDarkestLight()
            {
                return _BlockyDarkestLightColor.a > 0.001h
                    ? _BlockyDarkestLightColor.rgb
                    : max(_DarkestLightColor.rgb, (half3)_MinimumLight);
            }

            // Packed 12-byte UNorm8x4 layout matching SectionVertex.cs.
            struct Attributes
            {
                float4 positionAndCorner : POSITION;
                half4 blockLight : COLOR;
                float4 face : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float2 layers : TEXCOORD1;
                half3 light : TEXCOORD2;
                UNITY_FOG_COORDS(3)
            };

            float2 UnpackUV(float3 pos, uint corner, uint faceIndex, uint isGreedy)
            {
                if (isGreedy == 0u)
                {
                    // Corners follow FaceFrame clockwise winding: 0=(0,0), 1=(0,1), 2=(1,1), 3=(1,0).
                    float u = (float)((corner >> 1u) & 1u);
                    float v = (float)((corner ^ (corner >> 1u)) & 1u);
                    return float2(u, v);
                }
                if (faceIndex == 0u)
                {
                    return float2(pos.z, pos.y);
                }
                if (faceIndex == 1u)
                {
                    return float2(16.0 - pos.z, pos.y);
                }
                if (faceIndex == 2u)
                {
                    return float2(pos.x, pos.z);
                }
                if (faceIndex == 3u)
                {
                    return float2(16.0 - pos.x, pos.z);
                }
                if (faceIndex == 4u)
                {
                    return float2(16.0 - pos.x, pos.y);
                }
                return float2(pos.x, pos.y);
            }

            half FaceShade(uint faceIndex)
            {
                half shade = 0.80h;
                if (faceIndex == 2u)
                {
                    shade = 1.0h;
                }
                else if (faceIndex <= 1u)
                {
                    shade = 0.86h;
                }
                else if (faceIndex == 3u)
                {
                    shade = 0.65h;
                }
                return lerp(1.0h, shade, _DirectionalShading);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_INITIALIZE_OUTPUT(Varyings, output);

                float3 positionOS = round(input.positionAndCorner.xyz * 255.0);
                uint packed = (uint)round(input.positionAndCorner.w * 255.0);
                uint corner = packed & 3u;
                uint faceIndex = (packed >> 2u) & 7u;
                uint isGreedy = (packed >> 5u) & 1u;

                output.positionCS = UnityObjectToClipPos(positionOS);
                output.uv = UnpackUV(positionOS, corner, faceIndex, isGreedy);
                output.layers = round(input.face.xy * 255.0);

                // Normalized UNorm8 sky level (0..1 across any Landscape.LightLevels) and hue-preserving falloff curve.
                half skyLevel = ApplyFalloffScalar((half)input.face.z);
                half3 blockLight = ApplyFalloffColor(input.blockLight.rgb);
                half3 light = max(_BlockySkyColor.rgb * skyLevel, blockLight);
                output.light = max(light, ResolveDarkestLight()) * FaceShade(faceIndex);
                UNITY_TRANSFER_FOG(output, output.positionCS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 albedo = UNITY_SAMPLE_TEX2DARRAY(_Textures, float3(input.uv, input.layers.x));
                #if defined(_ALPHATEST_ON)
                    clip(albedo.a - _Cutoff);
                #endif

                half occlusion = 1.0h;
                if (input.layers.y > 0.5)
                {
                    // Inset by half a texel and sample explicit mip 0 to avoid non-uniform branch LOD hazards on GLES3/WebGL2.
                    float2 occlusionUV = input.uv * (1.0 - _Occlusion_TexelSize.xy) + 0.5 * _Occlusion_TexelSize.xy;
                    occlusion = UNITY_SAMPLE_TEX2DARRAY_LOD(_Occlusion, float3(occlusionUV, input.layers.y), 0).r;
                }

                half4 finalColor = half4(albedo.rgb * input.light * lerp(1.0h, occlusion, _OcclusionStrength), albedo.a);
                UNITY_APPLY_FOG(input.fogCoord, finalColor);
                return finalColor;
            }
            ENDCG
        }
    }
}
