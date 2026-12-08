// The placement preview: the held piece's slab where it would go, see-through and tinted (white = sticks here,
// green = snaps, red = can't go here). Each ghost piece is drawn by three materials of this shader, in this order
// (by their render queues, Materials.Ghost):
// - depth: only the ghost's depth (ZWrite On, no colour), so the colour step shows just its nearest surface, a clean
//   see-through solid instead of its sides and back showing through its front;
// - colour: that surface, the front with the mural tinted; the wood a plain wood colour and the frame its gilt
//   (Piece.shader's _FrameColor, global), both tinted alike and shaded by their facing;
// - x-ray (ZTest Greater): faintly, wherever something (a piece in the way) hides the ghost.
Shader "StickerGame/Ghost"
{
    Properties
    {
        _BaseMap ("Base", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 0.5)
        _TintStrength ("Tint strength", Range(0, 1)) = 0.4
        _Fade ("Alpha scale", Range(0, 1)) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        [Enum(Off, 0, On, 1)] _ZWrite ("ZWrite", Float) = 0
        _ColorMask ("Colour mask", Float) = 15
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Ghost"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            ColorMask [_ColorMask]
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_FrameColor);
            SAMPLER(sampler_FrameColor);
            // About the pieces' wood (Piece.shader), its rings averaged out: sRGB-ish, as the ghost is unlit.
            static const half3 WoodColour = half3(0.72, 0.5, 0.3);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _Tint;
                half _TintStrength;
                half _Fade;
                half _ZTest;
                half _ZWrite;
                half _ColorMask;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 surface : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                float wood : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.wood = input.surface.x;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 color;
                if (input.wood > 0.5)
                {
                    half3 base = input.wood > 1.5
                        ? SAMPLE_TEXTURE2D(_FrameColor, sampler_FrameColor, input.uv).rgb * 1.3
                        : WoodColour;
                    // Facing the eye: brighter; edge-on: darker, so the slab's sides read.
                    half facing = abs(dot(normalize(input.normalWS), GetWorldSpaceNormalizeViewDir(input.positionWS)));
                    color = lerp(base, _Tint.rgb, _TintStrength) * (0.55 + 0.45 * facing);
                }
                else
                    color = lerp(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb, _Tint.rgb, _TintStrength);
                return half4(color, _Tint.a * _Fade);
            }
            ENDHLSL
        }
    }
}
