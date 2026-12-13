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
        _LightFalloff ("Light Falloff Curve", Range(0, 1)) = 0.5
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5

        // Surface variation, tint LUTs, and render states configured by BlockRegistry and SectionPresenter.
        [HideInInspector] [NoScaleOffset] _SurfaceStyleData ("Surface Style Data", 2D) = "black" {}
        [HideInInspector] [NoScaleOffset] _TintGradients ("Sub-Biome Tint Gradients", 2D) = "white" {}
        [HideInInspector] _RegistryWorldSeed ("Registry World Seed", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SectionOrigin ("Section Origin", Vector) = (0, 0, 0, 0)
        [HideInInspector] _BlockyCutawayParams ("Cutaway Parameters", Vector) = (0, 0, 0, 0)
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
            float4 _Textures_TexelSize;
            float4 _Occlusion_TexelSize;
            float4 _SurfaceStyleData_TexelSize;
            float4 _TintGradients_TexelSize;
            float4 _RegistryWorldSeed;
            float4 _SectionOrigin;
            float4 _BlockyCutawayParams;
        CBUFFER_END

        TEXTURE2D_ARRAY(_Textures);
        SAMPLER(sampler_Textures);
        TEXTURE2D_ARRAY(_Occlusion);
        SAMPLER(sampler_Occlusion);
        TEXTURE2D(_SurfaceStyleData);
        SAMPLER(sampler_SurfaceStyleData);
        TEXTURE2D(_TintGradients);
        SAMPLER(sampler_TintGradients);

        // Set globally from C# via BlockLighting and BlockSurface so lighting/seed changes never rebuild meshes.
        half4 _BlockySkyColor;
        half4 _BlockyDarkestLightColor;
        float4 _BlockyWorldSeed;

        half PerceptualToActiveSpace(half value)
        {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return value;
            #else
                return value * (value * (value * 0.305306011h + 0.682171111h) + 0.012522878h);
            #endif
        }

        half3 PerceptualToActiveSpaceColor(half3 color)
        {
            #if defined(UNITY_COLORSPACE_GAMMA)
                return color;
            #else
                return color * (color * (color * 0.305306011h + 0.682171111h) + 0.012522878h);
            #endif
        }

        half ApplyFalloffScalar(half level)
        {
            float clamped = saturate((float)level);
            if (clamped <= 0.0001)
            {
                return 0.0h;
            }
            float exponent = 1.0 + 2.0 * saturate((float)_LightFalloff);
            return PerceptualToActiveSpace((half)pow(clamped, exponent));
        }

        half3 ApplyFalloffColor(half3 color)
        {
            half peak = max(color.r, max(color.g, color.b));
            if (peak <= 0.0001h)
            {
                return (half3)0.0h;
            }
            half3 hue = PerceptualToActiveSpaceColor(saturate(color / peak));
            return hue * ApplyFalloffScalar(peak);
        }

        half3 ResolveDarkestLight()
        {
            return _BlockyDarkestLightColor.a > 0.001h
                ? _BlockyDarkestLightColor.rgb
                : max(_DarkestLightColor.rgb, (half3)PerceptualToActiveSpace(saturate(_MinimumLight)));
        }

        float4 ResolveWorldSeed()
        {
            if (_BlockyWorldSeed.w > 0.75)
            {
                return _BlockyWorldSeed;
            }
            if (_RegistryWorldSeed.w > 0.5)
            {
                return _RegistryWorldSeed;
            }
            if (_BlockyWorldSeed.w > 0.25)
            {
                return _BlockyWorldSeed;
            }
            return _RegistryWorldSeed;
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

        float3 FaceNormal(uint faceIndex)
        {
            if (faceIndex == 0u)
            {
                return float3(1.0, 0.0, 0.0);
            }
            if (faceIndex == 1u)
            {
                return float3(-1.0, 0.0, 0.0);
            }
            if (faceIndex == 2u)
            {
                return float3(0.0, 1.0, 0.0);
            }
            if (faceIndex == 3u)
            {
                return float3(0.0, -1.0, 0.0);
            }
            if (faceIndex == 4u)
            {
                return float3(0.0, 0.0, 1.0);
            }
            return float3(0.0, 0.0, -1.0);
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

        float3 ResolveBlockSamplePosition(float3 positionOS, uint faceIndex)
        {
            float3 blockSpacePos = _SectionOrigin.w > 0.5
                ? (_SectionOrigin.xyz + positionOS)
                : TransformObjectToWorld(positionOS);
            // Pull half a block inward along the face normal so floor(blockPos) never flips on integer planes.
            return blockSpacePos - FaceNormal(faceIndex) * 0.5;
        }

        float ComputeCutawayDistance(float3 positionOS, uint faceIndex)
        {
            if (_BlockyCutawayParams.w <= 0.5)
            {
                return 1.0;
            }
            return _BlockyCutawayParams.x - (positionOS.y - FaceNormal(faceIndex).y * 0.001);
        }

        uint HashBlockFace(int3 cell, uint faceIndex, uint seed)
        {
            uint h = (uint)cell.x * 374761393u + (uint)cell.y * 668265263u + (uint)cell.z * 2246822519u;
            h ^= faceIndex * 3266489917u + seed * 1274126177u + 668265263u;
            h = (h ^ (h >> 15u)) * 2246822519u;
            h = (h ^ (h >> 13u)) * 3266489917u;
            h ^= h >> 16u;
            return h;
        }

        float HashNoiseCell2D(int2 cell, uint seed)
        {
            uint h = (uint)cell.x * 374761393u + (uint)cell.y * 668265263u + seed * 2246822519u + 1442695041u;
            h = (h ^ (h >> 15u)) * 2246822519u;
            h = (h ^ (h >> 13u)) * 3266489917u;
            h ^= h >> 16u;
            return (float)(h & 0xFFFFu) * (1.0 / 65535.0);
        }

        float SampleValueNoise2D(float2 coord, uint seed)
        {
            int2 cell = (int2)floor(coord);
            float2 f = frac(coord);
            float2 u = f * f * (3.0 - 2.0 * f);
            float n00 = HashNoiseCell2D(cell, seed);
            float n10 = HashNoiseCell2D(cell + int2(1, 0), seed);
            float n01 = HashNoiseCell2D(cell + int2(0, 1), seed);
            float n11 = HashNoiseCell2D(cell + int2(1, 1), seed);
            return lerp(lerp(n00, n10, u.x), lerp(n01, n11, u.x), u.y);
        }

        void ApplyBlockVariation(
            float2 rawUV,
            float baseLayer,
            float3 blockPos,
            uint faceIndex,
            float4 styleA,
            inout float2 uvDx,
            inout float2 uvDy,
            out float2 sampleUV,
            out float sampleLayer,
            out half jitterScale)
        {
            sampleUV = rawUV;
            sampleLayer = baseLayer;
            jitterScale = 1.0h;

            uint flags = (uint)round(styleA.r * 255.0);
            uint mode = flags & 3u;
            uint hasTexelOffset = (flags >> 2u) & 1u;
            uint variantCount = max(1u, (uint)round(styleA.g * 255.0));
            half brightnessJitter = (half)(styleA.b * 0.25);

            if (mode == 0u && hasTexelOffset == 0u && variantCount <= 1u && brightnessJitter <= 0.0005h)
            {
                return;
            }

            int3 blockCell = (int3)floor(blockPos);
            float4 worldSeed = ResolveWorldSeed();
            uint seedInt = (uint)round(worldSeed.z);
            uint h = HashBlockFace(blockCell, faceIndex, seedInt);

            if (mode != 0u || hasTexelOffset != 0u)
            {
                float2 localUV = frac(rawUV);
                if (mode == 1u)
                {
                    if ((h & 1u) != 0u)
                    {
                        localUV.x = 1.0 - localUV.x;
                        uvDx.x = -uvDx.x;
                        uvDy.x = -uvDy.x;
                    }
                }
                else if (mode >= 2u)
                {
                    uint rot = h & 3u;
                    if (rot == 1u)
                    {
                        localUV = float2(1.0 - localUV.y, localUV.x);
                        uvDx = float2(-uvDx.y, uvDx.x);
                        uvDy = float2(-uvDy.y, uvDy.x);
                    }
                    else if (rot == 2u)
                    {
                        localUV = 1.0 - localUV;
                        uvDx = -uvDx;
                        uvDy = -uvDy;
                    }
                    else if (rot == 3u)
                    {
                        localUV = float2(localUV.y, 1.0 - localUV.x);
                        uvDx = float2(uvDx.y, -uvDx.x);
                        uvDy = float2(uvDy.y, -uvDy.x);
                    }
                    if (mode == 3u && ((h >> 2u) & 1u) != 0u)
                    {
                        localUV.x = 1.0 - localUV.x;
                        uvDx.x = -uvDx.x;
                        uvDy.x = -uvDy.x;
                    }
                }

                if (hasTexelOffset != 0u)
                {
                    float2 texelShift = float2((float)((h >> 4u) & 63u), (float)((h >> 10u) & 63u)) * _Textures_TexelSize.xy;
                    localUV = frac(localUV + texelShift);
                }
                sampleUV = localUV;
            }

            if (variantCount > 1u)
            {
                uint variantOffset = ((h >> 16u) & 255u) % variantCount;
                sampleLayer = baseLayer + (float)variantOffset;
            }

            if (brightnessJitter > 0.0005h)
            {
                half jitterSigned = (half)((h >> 24u) & 255u) * (2.0h / 255.0h) - 1.0h;
                jitterScale = 1.0h + jitterSigned * brightnessJitter;
            }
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
            #pragma multi_compile_local _ _BLOCK_VARIATION_ON
            #pragma multi_compile_local _ _BLOCK_TINT_ON
            #pragma multi_compile_local _ _BLOCK_CUTAWAY_ON

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float3 layersAndFace : TEXCOORD1;
                half3 light : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                #if defined(_BLOCK_VARIATION_ON) || defined(_BLOCK_TINT_ON)
                    float3 blockPos : TEXCOORD4;
                    nointerpolation float4 styleA : TEXCOORD5;
                    nointerpolation float4 styleB : TEXCOORD6;
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    float cutawayDistance : TEXCOORD7;
                #endif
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
                output.layersAndFace = float3(round(input.face.xy * 255.0), (float)faceIndex);

                // Normalized UNorm8 sky level (0..1 across any Landscape.LightLevels) with convex darkness falloff and smooth ambient floor blend.
                half skyLevel = ApplyFalloffScalar((half)input.face.z);
                half3 blockLight = ApplyFalloffColor(input.blockLight.rgb);
                half3 light = max(_BlockySkyColor.rgb * skyLevel, blockLight);
                half3 darkest = ResolveDarkestLight();
                output.light = (darkest + saturate(1.0h - darkest) * light) * FaceShade(faceIndex);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);

                #if defined(_BLOCK_VARIATION_ON) || defined(_BLOCK_TINT_ON)
                    output.blockPos = ResolveBlockSamplePosition(positionOS, faceIndex);
                    uint styleIndex = (uint)round(input.face.w * 255.0);
                    if (styleIndex > 0u)
                    {
                        float styleV = ((float)styleIndex + 0.5) * _SurfaceStyleData_TexelSize.y;
                        output.styleA = SAMPLE_TEXTURE2D_LOD(_SurfaceStyleData, sampler_SurfaceStyleData, float2(0.25, styleV), 0);
                        output.styleB = SAMPLE_TEXTURE2D_LOD(_SurfaceStyleData, sampler_SurfaceStyleData, float2(0.75, styleV), 0);
                    }
                    else
                    {
                        output.styleA = 0.0;
                        output.styleB = 0.0;
                    }
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    output.cutawayDistance = ComputeCutawayDistance(positionOS, faceIndex);
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                #if defined(_BLOCK_VARIATION_ON)
                    // Capture derivatives uniformly before clip/frac/rotation to prevent mipmap border seams on GLES3/WebGL2.
                    float2 uvDx = ddx(input.uv);
                    float2 uvDy = ddy(input.uv);
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    clip(input.cutawayDistance);
                #endif
                #if defined(_BLOCK_VARIATION_ON)
                    float2 sampleUV;
                    float sampleLayer;
                    half jitterScale;
                    ApplyBlockVariation(
                        input.uv,
                        input.layersAndFace.x,
                        input.blockPos,
                        (uint)round(input.layersAndFace.z),
                        input.styleA,
                        uvDx,
                        uvDy,
                        sampleUV,
                        sampleLayer,
                        jitterScale);
                    half4 albedo = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Textures, sampler_Textures, sampleUV, sampleLayer, uvDx, uvDy);
                    albedo.rgb *= jitterScale;
                #else
                    half4 albedo = SAMPLE_TEXTURE2D_ARRAY(_Textures, sampler_Textures, input.uv, input.layersAndFace.x);
                #endif

                #if defined(_ALPHATEST_ON)
                    clip(albedo.a - _Cutoff);
                #endif

                #if defined(_BLOCK_TINT_ON)
                    uint tintFlags = (uint)round(input.styleA.r * 255.0);
                    half tintStrength = (half)input.styleA.a;
                    float tintRow = round(input.styleB.b * 255.0);
                    if (((tintFlags & 16u) != 0u) && tintRow > 0.5 && tintStrength > 0.001h)
                    {
                        float scaleBlocks = max(1.0, round(input.styleB.r * 255.0));
                        float verticalInfluence = input.styleB.g;
                        uint snapToBlocks = (tintFlags >> 3u) & 1u;
                        float3 tintCoord = snapToBlocks != 0u ? (floor(input.blockPos) + 0.5) : input.blockPos;
                        float4 worldSeed = ResolveWorldSeed();
                        uint seedInt = (uint)round(worldSeed.z);
                        float2 sampleXZ = (tintCoord.xz + float2(tintCoord.y * 0.73, tintCoord.y * 1.19) * verticalInfluence) / scaleBlocks + worldSeed.xy;
                        float noiseT = SampleValueNoise2D(sampleXZ, seedInt);
                        float lutU = noiseT * (1.0 - _TintGradients_TexelSize.x) + 0.5 * _TintGradients_TexelSize.x;
                        float lutV = (tintRow + 0.5) * _TintGradients_TexelSize.y;
                        half3 tintColor = SAMPLE_TEXTURE2D_LOD(_TintGradients, sampler_TintGradients, float2(lutU, lutV), 0).rgb;
                        albedo.rgb *= lerp((half3)1.0h, tintColor, tintStrength);
                    }
                #endif

                half occlusion = 1.0h;
                if (input.layersAndFace.y > 0.5)
                {
                    // Inset by half a texel and sample explicit mip 0 to avoid non-uniform branch LOD hazards on GLES3/WebGL2.
                    float2 occlusionUV = input.uv * (1.0 - _Occlusion_TexelSize.xy) + 0.5 * _Occlusion_TexelSize.xy;
                    occlusion = SAMPLE_TEXTURE2D_ARRAY_LOD(_Occlusion, sampler_Occlusion, occlusionUV, input.layersAndFace.y, 0).r;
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
            #pragma multi_compile_local _ _BLOCK_VARIATION_ON
            #pragma multi_compile_local _ _BLOCK_CUTAWAY_ON

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float2 layerAndFace : TEXCOORD1;
                #if defined(_ALPHATEST_ON) && defined(_BLOCK_VARIATION_ON)
                    float3 blockPos : TEXCOORD2;
                    nointerpolation float4 styleA : TEXCOORD3;
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    float cutawayDistance : TEXCOORD4;
                #endif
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
                output.layerAndFace = float2(round(input.face.x * 255.0), (float)faceIndex);
                #if defined(_ALPHATEST_ON) && defined(_BLOCK_VARIATION_ON)
                    output.blockPos = ResolveBlockSamplePosition(positionOS, faceIndex);
                    uint styleIndex = (uint)round(input.face.w * 255.0);
                    if (styleIndex > 0u)
                    {
                        float styleV = ((float)styleIndex + 0.5) * _SurfaceStyleData_TexelSize.y;
                        output.styleA = SAMPLE_TEXTURE2D_LOD(_SurfaceStyleData, sampler_SurfaceStyleData, float2(0.25, styleV), 0);
                    }
                    else
                    {
                        output.styleA = 0.0;
                    }
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    output.cutawayDistance = ComputeCutawayDistance(positionOS, faceIndex);
                #endif
                return output;
            }

            half DepthFrag(DepthVaryings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON) && defined(_BLOCK_VARIATION_ON)
                    float2 uvDx = ddx(input.uv);
                    float2 uvDy = ddy(input.uv);
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    clip(input.cutawayDistance);
                #endif
                #if defined(_ALPHATEST_ON)
                    #if defined(_BLOCK_VARIATION_ON)
                        float2 sampleUV;
                        float sampleLayer;
                        half jitterScale;
                        ApplyBlockVariation(
                            input.uv,
                            input.layerAndFace.x,
                            input.blockPos,
                            (uint)round(input.layerAndFace.y),
                            input.styleA,
                            uvDx,
                            uvDy,
                            sampleUV,
                            sampleLayer,
                            jitterScale);
                        clip(SAMPLE_TEXTURE2D_ARRAY_GRAD(_Textures, sampler_Textures, sampleUV, sampleLayer, uvDx, uvDy).a - _Cutoff);
                    #else
                        clip(SAMPLE_TEXTURE2D_ARRAY(_Textures, sampler_Textures, input.uv, input.layerAndFace.x).a - _Cutoff);
                    #endif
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
            #pragma multi_compile_local _ _BLOCK_VARIATION_ON
            #pragma multi_compile_local _ _BLOCK_TINT_ON
            #pragma multi_compile_local _ _BLOCK_CUTAWAY_ON
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_Textures);
            UNITY_DECLARE_TEX2DARRAY(_Occlusion);
            sampler2D _SurfaceStyleData;
            sampler2D _TintGradients;

            half _OcclusionStrength;
            half _DirectionalShading;
            half _MinimumLight;
            half4 _DarkestLightColor;
            half _LightFalloff;
            half _Cutoff;
            float4 _Textures_TexelSize;
            float4 _Occlusion_TexelSize;
            float4 _SurfaceStyleData_TexelSize;
            float4 _TintGradients_TexelSize;
            float4 _RegistryWorldSeed;
            float4 _SectionOrigin;
            float4 _BlockyCutawayParams;

            // Set globally from C# via BlockLighting and BlockSurface so lighting/seed changes never rebuild meshes.
            half4 _BlockySkyColor;
            half4 _BlockyDarkestLightColor;
            float4 _BlockyWorldSeed;

            half PerceptualToActiveSpace(half value)
            {
                #if defined(UNITY_COLORSPACE_GAMMA)
                    return value;
                #else
                    return value * (value * (value * 0.305306011h + 0.682171111h) + 0.012522878h);
                #endif
            }

            half3 PerceptualToActiveSpaceColor(half3 color)
            {
                #if defined(UNITY_COLORSPACE_GAMMA)
                    return color;
                #else
                    return color * (color * (color * 0.305306011h + 0.682171111h) + 0.012522878h);
                #endif
            }

            half ApplyFalloffScalar(half level)
            {
                float clamped = saturate((float)level);
                if (clamped <= 0.0001)
                {
                    return 0.0h;
                }
                float exponent = 1.0 + 2.0 * saturate((float)_LightFalloff);
                return PerceptualToActiveSpace((half)pow(clamped, exponent));
            }

            half3 ApplyFalloffColor(half3 color)
            {
                half peak = max(color.r, max(color.g, color.b));
                if (peak <= 0.0001h)
                {
                    return (half3)0.0h;
                }
                half3 hue = PerceptualToActiveSpaceColor(saturate(color / peak));
                return hue * ApplyFalloffScalar(peak);
            }

            half3 ResolveDarkestLight()
            {
                return _BlockyDarkestLightColor.a > 0.001h
                    ? _BlockyDarkestLightColor.rgb
                    : max(_DarkestLightColor.rgb, (half3)PerceptualToActiveSpace(saturate(_MinimumLight)));
            }

            float4 ResolveWorldSeed()
            {
                if (_BlockyWorldSeed.w > 0.75)
                {
                    return _BlockyWorldSeed;
                }
                if (_RegistryWorldSeed.w > 0.5)
                {
                    return _RegistryWorldSeed;
                }
                if (_BlockyWorldSeed.w > 0.25)
                {
                    return _BlockyWorldSeed;
                }
                return _RegistryWorldSeed;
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
                nointerpolation float3 layersAndFace : TEXCOORD1;
                half3 light : TEXCOORD2;
                UNITY_FOG_COORDS(3)
                #if defined(_BLOCK_VARIATION_ON) || defined(_BLOCK_TINT_ON)
                    float3 blockPos : TEXCOORD4;
                    nointerpolation float4 styleA : TEXCOORD5;
                    nointerpolation float4 styleB : TEXCOORD6;
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    float cutawayDistance : TEXCOORD7;
                #endif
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

            float3 FaceNormal(uint faceIndex)
            {
                if (faceIndex == 0u)
                {
                    return float3(1.0, 0.0, 0.0);
                }
                if (faceIndex == 1u)
                {
                    return float3(-1.0, 0.0, 0.0);
                }
                if (faceIndex == 2u)
                {
                    return float3(0.0, 1.0, 0.0);
                }
                if (faceIndex == 3u)
                {
                    return float3(0.0, -1.0, 0.0);
                }
                if (faceIndex == 4u)
                {
                    return float3(0.0, 0.0, 1.0);
                }
                return float3(0.0, 0.0, -1.0);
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

            uint HashBlockFace(int3 cell, uint faceIndex, uint seed)
            {
                uint h = (uint)cell.x * 374761393u + (uint)cell.y * 668265263u + (uint)cell.z * 2246822519u;
                h ^= faceIndex * 3266489917u + seed * 1274126177u + 668265263u;
                h = (h ^ (h >> 15u)) * 2246822519u;
                h = (h ^ (h >> 13u)) * 3266489917u;
                h ^= h >> 16u;
                return h;
            }

            float HashNoiseCell2D(int2 cell, uint seed)
            {
                uint h = (uint)cell.x * 374761393u + (uint)cell.y * 668265263u + seed * 2246822519u + 1442695041u;
                h = (h ^ (h >> 15u)) * 2246822519u;
                h = (h ^ (h >> 13u)) * 3266489917u;
                h ^= h >> 16u;
                return (float)(h & 0xFFFFu) * (1.0 / 65535.0);
            }

            float SampleValueNoise2D(float2 coord, uint seed)
            {
                int2 cell = (int2)floor(coord);
                float2 f = frac(coord);
                float2 u = f * f * (3.0 - 2.0 * f);
                float n00 = HashNoiseCell2D(cell, seed);
                float n10 = HashNoiseCell2D(cell + int2(1, 0), seed);
                float n01 = HashNoiseCell2D(cell + int2(0, 1), seed);
                float n11 = HashNoiseCell2D(cell + int2(1, 1), seed);
                return lerp(lerp(n00, n10, u.x), lerp(n01, n11, u.x), u.y);
            }

            void ApplyBlockVariation(
                float2 rawUV,
                float baseLayer,
                float3 blockPos,
                uint faceIndex,
                float4 styleA,
                inout float2 uvDx,
                inout float2 uvDy,
                out float2 sampleUV,
                out float sampleLayer,
                out half jitterScale)
            {
                sampleUV = rawUV;
                sampleLayer = baseLayer;
                jitterScale = 1.0h;

                uint flags = (uint)round(styleA.r * 255.0);
                uint mode = flags & 3u;
                uint hasTexelOffset = (flags >> 2u) & 1u;
                uint variantCount = max(1u, (uint)round(styleA.g * 255.0));
                half brightnessJitter = (half)(styleA.b * 0.25);

                if (mode == 0u && hasTexelOffset == 0u && variantCount <= 1u && brightnessJitter <= 0.0005h)
                {
                    return;
                }

                int3 blockCell = (int3)floor(blockPos);
                float4 worldSeed = ResolveWorldSeed();
                uint seedInt = (uint)round(worldSeed.z);
                uint h = HashBlockFace(blockCell, faceIndex, seedInt);

                if (mode != 0u || hasTexelOffset != 0u)
                {
                    float2 localUV = frac(rawUV);
                    if (mode == 1u)
                    {
                        if ((h & 1u) != 0u)
                        {
                            localUV.x = 1.0 - localUV.x;
                            uvDx.x = -uvDx.x;
                            uvDy.x = -uvDy.x;
                        }
                    }
                    else if (mode >= 2u)
                    {
                        uint rot = h & 3u;
                        if (rot == 1u)
                        {
                            localUV = float2(1.0 - localUV.y, localUV.x);
                            uvDx = float2(-uvDx.y, uvDx.x);
                            uvDy = float2(-uvDy.y, uvDy.x);
                        }
                        else if (rot == 2u)
                        {
                            localUV = 1.0 - localUV;
                            uvDx = -uvDx;
                            uvDy = -uvDy;
                        }
                        else if (rot == 3u)
                        {
                            localUV = float2(localUV.y, 1.0 - localUV.x);
                            uvDx = float2(uvDx.y, -uvDx.x);
                            uvDy = float2(uvDy.y, -uvDy.x);
                        }
                        if (mode == 3u && ((h >> 2u) & 1u) != 0u)
                        {
                            localUV.x = 1.0 - localUV.x;
                            uvDx.x = -uvDx.x;
                            uvDy.x = -uvDy.x;
                        }
                    }

                    if (hasTexelOffset != 0u)
                    {
                        float2 texelShift = float2((float)((h >> 4u) & 63u), (float)((h >> 10u) & 63u)) * _Textures_TexelSize.xy;
                        localUV = frac(localUV + texelShift);
                    }
                    sampleUV = localUV;
                }

                if (variantCount > 1u)
                {
                    uint variantOffset = ((h >> 16u) & 255u) % variantCount;
                    sampleLayer = baseLayer + (float)variantOffset;
                }

                if (brightnessJitter > 0.0005h)
                {
                    half jitterSigned = (half)((h >> 24u) & 255u) * (2.0h / 255.0h) - 1.0h;
                    jitterScale = 1.0h + jitterSigned * brightnessJitter;
                }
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
                output.layersAndFace = float3(round(input.face.xy * 255.0), (float)faceIndex);

                // Normalized UNorm8 sky level (0..1 across any Landscape.LightLevels) with convex darkness falloff and smooth ambient floor blend.
                half skyLevel = ApplyFalloffScalar((half)input.face.z);
                half3 blockLight = ApplyFalloffColor(input.blockLight.rgb);
                half3 light = max(_BlockySkyColor.rgb * skyLevel, blockLight);
                half3 darkest = ResolveDarkestLight();
                output.light = (darkest + saturate(1.0h - darkest) * light) * FaceShade(faceIndex);
                UNITY_TRANSFER_FOG(output, output.positionCS);

                #if defined(_BLOCK_VARIATION_ON) || defined(_BLOCK_TINT_ON)
                    float3 blockSpacePos = _SectionOrigin.w > 0.5
                        ? (_SectionOrigin.xyz + positionOS)
                        : mul(unity_ObjectToWorld, float4(positionOS, 1.0)).xyz;
                    output.blockPos = blockSpacePos - FaceNormal(faceIndex) * 0.5;
                    uint styleIndex = (uint)round(input.face.w * 255.0);
                    if (styleIndex > 0u)
                    {
                        float styleV = ((float)styleIndex + 0.5) * _SurfaceStyleData_TexelSize.y;
                        output.styleA = tex2Dlod(_SurfaceStyleData, float4(0.25, styleV, 0.0, 0.0));
                        output.styleB = tex2Dlod(_SurfaceStyleData, float4(0.75, styleV, 0.0, 0.0));
                    }
                    else
                    {
                        output.styleA = 0.0;
                        output.styleB = 0.0;
                    }
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    output.cutawayDistance = _BlockyCutawayParams.w > 0.5
                        ? (_BlockyCutawayParams.x - (positionOS.y - FaceNormal(faceIndex).y * 0.001))
                        : 1.0;
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                #if defined(_BLOCK_VARIATION_ON)
                    float2 uvDx = ddx(input.uv);
                    float2 uvDy = ddy(input.uv);
                #endif
                #if defined(_BLOCK_CUTAWAY_ON)
                    clip(input.cutawayDistance);
                #endif
                #if defined(_BLOCK_VARIATION_ON)
                    float2 sampleUV;
                    float sampleLayer;
                    half jitterScale;
                    ApplyBlockVariation(
                        input.uv,
                        input.layersAndFace.x,
                        input.blockPos,
                        (uint)round(input.layersAndFace.z),
                        input.styleA,
                        uvDx,
                        uvDy,
                        sampleUV,
                        sampleLayer,
                        jitterScale);
                    half4 albedo = _Textures.SampleGrad(sampler_Textures, float3(sampleUV, sampleLayer), uvDx, uvDy);
                    albedo.rgb *= jitterScale;
                #else
                    half4 albedo = UNITY_SAMPLE_TEX2DARRAY(_Textures, float3(input.uv, input.layersAndFace.x));
                #endif

                #if defined(_ALPHATEST_ON)
                    clip(albedo.a - _Cutoff);
                #endif

                #if defined(_BLOCK_TINT_ON)
                    uint tintFlags = (uint)round(input.styleA.r * 255.0);
                    half tintStrength = (half)input.styleA.a;
                    float tintRow = round(input.styleB.b * 255.0);
                    if (((tintFlags & 16u) != 0u) && tintRow > 0.5 && tintStrength > 0.001h)
                    {
                        float scaleBlocks = max(1.0, round(input.styleB.r * 255.0));
                        float verticalInfluence = input.styleB.g;
                        uint snapToBlocks = (tintFlags >> 3u) & 1u;
                        float3 tintCoord = snapToBlocks != 0u ? (floor(input.blockPos) + 0.5) : input.blockPos;
                        float4 worldSeed = ResolveWorldSeed();
                        uint seedInt = (uint)round(worldSeed.z);
                        float2 sampleXZ = (tintCoord.xz + float2(tintCoord.y * 0.73, tintCoord.y * 1.19) * verticalInfluence) / scaleBlocks + worldSeed.xy;
                        float noiseT = SampleValueNoise2D(sampleXZ, seedInt);
                        float lutU = noiseT * (1.0 - _TintGradients_TexelSize.x) + 0.5 * _TintGradients_TexelSize.x;
                        float lutV = (tintRow + 0.5) * _TintGradients_TexelSize.y;
                        half3 tintColor = tex2Dlod(_TintGradients, float4(lutU, lutV, 0.0, 0.0)).rgb;
                        albedo.rgb *= lerp((half3)1.0h, tintColor, tintStrength);
                    }
                #endif

                half occlusion = 1.0h;
                if (input.layersAndFace.y > 0.5)
                {
                    // Inset by half a texel and sample explicit mip 0 to avoid non-uniform branch LOD hazards on GLES3/WebGL2.
                    float2 occlusionUV = input.uv * (1.0 - _Occlusion_TexelSize.xy) + 0.5 * _Occlusion_TexelSize.xy;
                    occlusion = UNITY_SAMPLE_TEX2DARRAY_LOD(_Occlusion, float3(occlusionUV, input.layersAndFace.y), 0).r;
                }

                half4 finalColor = half4(albedo.rgb * input.light * lerp(1.0h, occlusion, _OcclusionStrength), albedo.a);
                UNITY_APPLY_FOG(input.fogCoord, finalColor);
                return finalColor;
            }
            ENDCG
        }
    }
}
