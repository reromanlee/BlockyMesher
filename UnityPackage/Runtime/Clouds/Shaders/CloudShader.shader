Shader "reromanlee/BlockyMesher/Clouds"
{
    Properties
    {
        [MainColor] _CloudColor ("Cloud Color", Color) = (1, 1, 1, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.8
        _DirectionalShading ("Directional Face Shading", Range(0, 1)) = 1
        _MinimumLight ("Minimum Light", Range(0, 1)) = 0.12
        _CloudFadeParams ("Fade Params (CenterX, CenterZ, Start, End)", Vector) = (0, 0, 200, 288)
    }

    SubShader
    {
        PackageRequirements
        {
            "com.unity.render-pipelines.universal": "14.0.0"
        }

        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _CloudColor;
            half _Opacity;
            half _DirectionalShading;
            half _MinimumLight;
            float4 _CloudFadeParams;
        CBUFFER_END

        // Shared global lighting set by BlockLighting; read directly for zero cross-branch coupling.
        half4 _BlockySkyColor;
        half4 _BlockyDarkestLightColor;

        half ComputeHorizonFade(float2 worldXZ)
        {
            float distXZ = length(worldXZ - _CloudFadeParams.xy);
            float fadeRange = max(_CloudFadeParams.w - _CloudFadeParams.z, 0.001);
            float t = saturate((distXZ - _CloudFadeParams.z) / fadeRange);
            return (half)(1.0 - (t * t * (3.0 - 2.0 * t)));
        }
        ENDHLSL

        Pass
        {
            Name "CloudDepthPrepass"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 worldXZ : TEXCOORD0;
            };

            DepthVaryings DepthVert(Attributes input)
            {
                DepthVaryings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.worldXZ = positionWS.xz;
                return output;
            }

            half4 DepthFrag(DepthVaryings input) : SV_Target
            {
                half fade = ComputeHorizonFade(input.worldXZ);
                clip(fade - 0.005h);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "CloudForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 litColor : TEXCOORD0;
                float2 worldXZ : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.worldXZ = positionWS.xz;

                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 floorColor = _BlockyDarkestLightColor.a > 0.001h ? _BlockyDarkestLightColor.rgb : (half3)_MinimumLight;
                half3 light = max(skyColor, floorColor);
                half faceShade = lerp(1.0h, input.color.r, _DirectionalShading);
                output.litColor = _CloudColor.rgb * light * faceShade;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half fade = ComputeHorizonFade(input.worldXZ);
                half alpha = saturate(_Opacity * fade);
                clip(alpha - 0.002h);
                return half4(input.litColor, alpha);
            }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CloudDepthPrepass"
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "UnityCG.cginc"

            float4 _CloudFadeParams;

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 worldXZ : TEXCOORD0;
            };

            half ComputeHorizonFade(float2 worldXZ)
            {
                float distXZ = length(worldXZ - _CloudFadeParams.xy);
                float fadeRange = max(_CloudFadeParams.w - _CloudFadeParams.z, 0.001);
                float t = saturate((distXZ - _CloudFadeParams.z) / fadeRange);
                return (half)(1.0 - (t * t * (3.0 - 2.0 * t)));
            }

            DepthVaryings DepthVert(Attributes input)
            {
                DepthVaryings output;
                float3 positionWS = mul(unity_ObjectToWorld, float4(input.positionOS, 1.0)).xyz;
                output.positionCS = UnityWorldToClipPos(positionWS);
                output.worldXZ = positionWS.xz;
                return output;
            }

            fixed4 DepthFrag(DepthVaryings input) : SV_Target
            {
                half fade = ComputeHorizonFade(input.worldXZ);
                clip(fade - 0.005h);
                return 0;
            }
            ENDCG
        }

        Pass
        {
            Name "CloudForward"
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            half4 _CloudColor;
            half _Opacity;
            half _DirectionalShading;
            half _MinimumLight;
            float4 _CloudFadeParams;
            half4 _BlockySkyColor;
            half4 _BlockyDarkestLightColor;

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3 litColor : TEXCOORD0;
                float2 worldXZ : TEXCOORD1;
            };

            half ComputeHorizonFade(float2 worldXZ)
            {
                float distXZ = length(worldXZ - _CloudFadeParams.xy);
                float fadeRange = max(_CloudFadeParams.w - _CloudFadeParams.z, 0.001);
                float t = saturate((distXZ - _CloudFadeParams.z) / fadeRange);
                return (half)(1.0 - (t * t * (3.0 - 2.0 * t)));
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = mul(unity_ObjectToWorld, float4(input.positionOS, 1.0)).xyz;
                output.positionCS = UnityWorldToClipPos(positionWS);
                output.worldXZ = positionWS.xz;

                half3 skyColor = _BlockySkyColor.a > 0.001h ? _BlockySkyColor.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 floorColor = _BlockyDarkestLightColor.a > 0.001h ? _BlockyDarkestLightColor.rgb : (half3)_MinimumLight;
                half3 light = max(skyColor, floorColor);
                half faceShade = lerp(1.0h, input.color.r, _DirectionalShading);
                output.litColor = _CloudColor.rgb * light * faceShade;
                return output;
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                half fade = ComputeHorizonFade(input.worldXZ);
                half alpha = saturate(_Opacity * fade);
                clip(alpha - 0.002h);
                return fixed4(input.litColor, alpha);
            }
            ENDCG
        }
    }
}
