Shader "reromanlee/BlockyMesher/Item"
{
    Properties
    {
        [MainTexture] _MainTex ("Item Texture", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint Color", Color) = (1, 1, 1, 1)
        _BlockLightColor ("Block Light Color", Color) = (0, 0, 0, 1)
        _SkyLightLevel ("Sky Light Level", Range(0, 1)) = 1
        _DirectionalShading ("Directional Face Shading", Range(0, 1)) = 0.5
        _MinimumLight ("Minimum Light", Range(0, 1)) = 0.05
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
            half _DirectionalShading;
            half _MinimumLight;
            #ifndef UNITY_INSTANCING_ENABLED
                half4 _BaseColor;
                half4 _BlockLightColor;
                half _SkyLightLevel;
            #endif
        CBUFFER_END

        #ifdef UNITY_INSTANCING_ENABLED
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BaseColor)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BlockLightColor)
                UNITY_DEFINE_INSTANCED_PROP(half, _SkyLightLevel)
            UNITY_INSTANCING_BUFFER_END(Props)
        #endif

        TEXTURE2D(_MainTex);
        SAMPLER(sampler_MainTex);

        // Shared global lighting set by BlockLighting; read directly for zero cross-branch coupling.
        half4 _BlockySkyColor;
        half4 _BlockyDarkestLightColor;

        half ComputeFaceShade(float3 normalOS)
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
            return lerp(1.0h, shade, _DirectionalShading);
        }
        ENDHLSL

        Pass
        {
            Name "BlockyItemForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 light : TEXCOORD1;
                half4 tint : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);

                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;

                #ifdef UNITY_INSTANCING_ENABLED
                    half4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _BaseColor);
                    half4 blockLight = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockLightColor);
                    half skyLevel = UNITY_ACCESS_INSTANCED_PROP(Props, _SkyLightLevel);
                #else
                    half4 tint = _BaseColor;
                    half4 blockLight = _BlockLightColor;
                    half skyLevel = _SkyLightLevel;
                #endif

                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 floorColor = _BlockyDarkestLightColor.a > 0.001h ? _BlockyDarkestLightColor.rgb : (half3)_MinimumLight;
                half3 light = max(skyColor * skyLevel, blockLight.rgb);
                output.light = max(light, floorColor) * ComputeFaceShade(input.normalOS);
                output.tint = tint;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half3 color = albedo.rgb * input.tint.rgb * input.light;
                return half4(MixFog(color, input.fogFactor), 1.0h);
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

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
            };

            DepthVaryings DepthVert(Attributes input)
            {
                DepthVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformObjectToHClip(input.positionOS);
                return output;
            }

            half DepthFrag(DepthVaryings input) : SV_Target
            {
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
            Name "BlockyItemForward"
            ZWrite On

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            half _DirectionalShading;
            half _MinimumLight;
            half4 _BlockySkyColor;
            half4 _BlockyDarkestLightColor;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BaseColor)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BlockLightColor)
                UNITY_DEFINE_INSTANCED_PROP(half, _SkyLightLevel)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 light : TEXCOORD1;
                half4 tint : TEXCOORD2;
                UNITY_FOG_COORDS(3)
            };

            half ComputeFaceShade(float3 normalOS)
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
                return lerp(1.0h, shade, _DirectionalShading);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_OUTPUT(Varyings, output);

                output.positionCS = UnityObjectToClipPos(input.positionOS);
                output.uv = input.uv;

                half4 tint = UNITY_ACCESS_INSTANCED_PROP(Props, _BaseColor);
                half4 blockLight = UNITY_ACCESS_INSTANCED_PROP(Props, _BlockLightColor);
                half skyLevel = UNITY_ACCESS_INSTANCED_PROP(Props, _SkyLightLevel);

                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 floorColor = _BlockyDarkestLightColor.a > 0.001h ? _BlockyDarkestLightColor.rgb : (half3)_MinimumLight;
                half3 light = max(skyColor * skyLevel, blockLight.rgb);
                output.light = max(light, floorColor) * ComputeFaceShade(input.normalOS);
                output.tint = tint;
                UNITY_TRANSFER_FOG(output, output.positionCS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 albedo = tex2D(_MainTex, input.uv);
                half4 finalColor = half4(albedo.rgb * input.tint.rgb * input.light, 1.0h);
                UNITY_APPLY_FOG(input.fogCoord, finalColor);
                return finalColor;
            }
            ENDCG
        }
    }
}
