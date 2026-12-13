Shader "reromanlee/BlockyMesher/Prop"
{
    Properties
    {
        [MainColor] _BaseColor ("Tint Color", Color) = (1, 1, 1, 1)
        _BlockLightColor ("Block Light Color", Color) = (0, 0, 0, 1)
        _SkyLightLevel ("Sky Light Level", Range(0, 1)) = 1
        _DirectionalShading ("Directional Face Shading", Range(0, 1)) = 0.5
        _MinimumLight ("Minimum Light", Range(0, 1)) = 0.05
        [HideInInspector] _BlockyCutawayParams ("Cutaway Parameters", Vector) = (0, 0, 0, 0)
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
            half _MinimumLight;
            #ifndef UNITY_INSTANCING_ENABLED
                half4 _BaseColor;
                half4 _BlockLightColor;
                half _SkyLightLevel;
                half _DirectionalShading;
                float4 _BlockyCutawayParams;
            #endif
        CBUFFER_END

        #ifdef UNITY_INSTANCING_ENABLED
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BaseColor)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BlockLightColor)
                UNITY_DEFINE_INSTANCED_PROP(half, _SkyLightLevel)
                UNITY_DEFINE_INSTANCED_PROP(half, _DirectionalShading)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BlockyCutawayParams)
            UNITY_INSTANCING_BUFFER_END(Props)
        #endif

        // Shared global lighting set by BlockLighting; read directly with zero texture dependencies.
        half4 _BlockySkyColor;
        half4 _BlockyDarkestLightColor;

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

        half ComputeFaceShade(float3 normalOS, half directionalStrength)
        {
            float3 absNormal = abs(normalOS);
            half shade = 0.92h;
            if (absNormal.y > 0.5)
            {
                shade = normalOS.y > 0.0 ? 1.0h : 0.65h;
            }
            else if (absNormal.x > 0.5)
            {
                shade = 0.82h;
            }
            return lerp(1.0h, shade, directionalStrength);
        }

        float ComputePropCutawayDistance(float3 positionOS, float3 normalOS, float4 cutawayParams)
        {
            if (dot(cutawayParams.xyz, cutawayParams.xyz) <= 1e-6)
            {
                return 1.0;
            }
            return cutawayParams.w - dot(cutawayParams.xyz, positionOS - normalOS * 0.001);
        }
        ENDHLSL

        Pass
        {
            Name "BlockyPropForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _BLOCK_CUTAWAY_ON

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 normalOS : NORMAL;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 color : TEXCOORD0;
                half fogFactor : TEXCOORD1;
                #if defined(_BLOCK_CUTAWAY_ON)
                    float cutawayDistance : TEXCOORD2;
                #endif
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);

                output.positionCS = TransformObjectToHClip(input.positionOS);

                #ifdef UNITY_INSTANCING_ENABLED
                    half4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _BaseColor);
                    half4 blockLight = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockLightColor);
                    half skyLevel = UNITY_ACCESS_INSTANCED_PROP(Props, _SkyLightLevel);
                    half directionalStrength = UNITY_ACCESS_INSTANCED_PROP(Props, _DirectionalShading);
                    float4 cutawayParams = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockyCutawayParams);
                #else
                    half4 tint = _BaseColor;
                    half4 blockLight = _BlockLightColor;
                    half skyLevel = _SkyLightLevel;
                    half directionalStrength = _DirectionalShading;
                    float4 cutawayParams = _BlockyCutawayParams;
                #endif

                half3 albedo = PerceptualToActiveSpaceColor(input.color.rgb);
                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 floorColor = _BlockyDarkestLightColor.a > 0.001h
                    ? _BlockyDarkestLightColor.rgb
                    : (half3)PerceptualToActiveSpace(saturate(_MinimumLight));
                half3 light = max(skyColor * saturate(skyLevel), blockLight.rgb);
                half3 shadedLight = max(light, floorColor) * ComputeFaceShade(input.normalOS.xyz, saturate(directionalStrength));

                output.color = albedo * tint.rgb * shadedLight;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                #if defined(_BLOCK_CUTAWAY_ON)
                    output.cutawayDistance = ComputePropCutawayDistance(input.positionOS, input.normalOS.xyz, cutawayParams);
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                #if defined(_BLOCK_CUTAWAY_ON)
                    clip(input.cutawayDistance);
                #endif
                return half4(MixFog(input.color, input.fogFactor), 1.0h);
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
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _BLOCK_CUTAWAY_ON

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                #if defined(_BLOCK_CUTAWAY_ON)
                    float cutawayDistance : TEXCOORD0;
                #endif
            };

            DepthVaryings DepthVert(Attributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS);
                #if defined(_BLOCK_CUTAWAY_ON)
                    #ifdef UNITY_INSTANCING_ENABLED
                        float4 cutawayParams = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockyCutawayParams);
                    #else
                        float4 cutawayParams = _BlockyCutawayParams;
                    #endif
                    output.cutawayDistance = ComputePropCutawayDistance(input.positionOS, input.normalOS.xyz, cutawayParams);
                #endif
                return output;
            }

            half DepthFrag(DepthVaryings input) : SV_Target
            {
                #if defined(_BLOCK_CUTAWAY_ON)
                    clip(input.cutawayDistance);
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
            Name "BlockyPropForward"
            ZWrite On

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _BLOCK_CUTAWAY_ON
            #include "UnityCG.cginc"

            half _MinimumLight;
            half4 _BlockySkyColor;
            half4 _BlockyDarkestLightColor;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BaseColor)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BlockLightColor)
                UNITY_DEFINE_INSTANCED_PROP(half, _SkyLightLevel)
                UNITY_DEFINE_INSTANCED_PROP(half, _DirectionalShading)
                UNITY_DEFINE_INSTANCED_PROP(float4, _BlockyCutawayParams)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 normalOS : NORMAL;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 color : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                #if defined(_BLOCK_CUTAWAY_ON)
                    float cutawayDistance : TEXCOORD2;
                #endif
            };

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

            half ComputeFaceShade(float3 normalOS, half directionalStrength)
            {
                float3 absNormal = abs(normalOS);
                half shade = 0.92h;
                if (absNormal.y > 0.5)
                {
                    shade = normalOS.y > 0.0 ? 1.0h : 0.65h;
                }
                else if (absNormal.x > 0.5)
                {
                    shade = 0.82h;
                }
                return lerp(1.0h, shade, directionalStrength);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Varyings, output);

                output.positionCS = UnityObjectToClipPos(input.positionOS);

                half4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _BaseColor);
                half4 blockLight = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockLightColor);
                half skyLevel = UNITY_ACCESS_INSTANCED_PROP(Props, _SkyLightLevel);
                half directionalStrength = UNITY_ACCESS_INSTANCED_PROP(Props, _DirectionalShading);
                float4 cutawayParams = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockyCutawayParams);

                half3 albedo = PerceptualToActiveSpaceColor(input.color.rgb);
                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 floorColor = _BlockyDarkestLightColor.a > 0.001h
                    ? _BlockyDarkestLightColor.rgb
                    : (half3)PerceptualToActiveSpace(saturate(_MinimumLight));
                half3 light = max(skyColor * saturate(skyLevel), blockLight.rgb);
                half3 shadedLight = max(light, floorColor) * ComputeFaceShade(input.normalOS.xyz, saturate(directionalStrength));

                output.color = albedo * tint.rgb * shadedLight;
                UNITY_TRANSFER_FOG(output, output.positionCS);
                #if defined(_BLOCK_CUTAWAY_ON)
                    output.cutawayDistance = dot(cutawayParams.xyz, cutawayParams.xyz) > 1e-6
                        ? (cutawayParams.w - dot(cutawayParams.xyz, input.positionOS - input.normalOS.xyz * 0.001))
                        : 1.0;
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                #if defined(_BLOCK_CUTAWAY_ON)
                    clip(input.cutawayDistance);
                #endif
                half4 finalColor = half4(input.color, 1.0h);
                UNITY_APPLY_FOG(input.fogCoord, finalColor);
                return finalColor;
            }
            ENDCG
        }
    }
}
