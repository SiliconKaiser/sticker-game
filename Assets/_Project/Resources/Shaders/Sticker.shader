// Stickers and the room. Lit by URP's PBR lighting, with:
// - alpha cutout (piece shapes), a plain backing color on the back face,
// - a fake room reflection for glossy stickers (no reflection probes needed),
// - a view-dependent rainbow for holographic stickers, and a glow for effects,
// - a reveal: only the part within _Reveal metres of a centre is drawn (ragged by noise), with a golden, glinting
//   front; used when a finished section appears seamless,
// - a highlight: the front tinted toward _Highlight.rgb by _Highlight.a (e.g. red for a sticker in the way),
// - a held mode (_Held = 1): lit by a fixed light in view space instead of the room's lights, with the reflection and
//   foil worked out in view space too, so walking round the room doesn't change a held sticker; tilting it does.
Shader "StickerGame/Sticker"
{
    Properties
    {
        _BaseMap ("Base", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0.2
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Gloss ("Gloss coat", Range(0, 1)) = 0
        _Holo ("Holographic", Range(0, 1)) = 0
        _Glow ("Glow", Range(0, 2)) = 0
        _Highlight ("Highlight (rgb, strength in a)", Color) = (1, 0.2, 0.15, 0)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        _BackColor ("Back color", Color) = (0.93, 0.92, 0.89, 1)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
        _Reveal ("Reveal front (m)", Float) = 1000
        _RevealCenter ("Reveal centre (uv) and metres per uv", Vector) = (0.5, 0.5, 1, 1)
        _Held ("Held (fixed view-space light)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _BackColor;
            half _Smoothness;
            half _Metallic;
            half _Gloss;
            half _Holo;
            half _Glow;
            half4 _Highlight;
            half _Cutoff;
            half _Cull;
            float _Reveal;
            float4 _RevealCenter;
            half _Held;
        CBUFFER_END

        float RevealHash(float2 p)
        {
            return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
        }

        float RevealNoise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(RevealHash(i), RevealHash(i + float2(1, 0)), f.x),
                        lerp(RevealHash(i + float2(0, 1)), RevealHash(i + float2(1, 1)), f.x), f.y);
        }

        // Metres from the reveal centre, ragged by noise (up to 0.12 m): the front reaches a point at this _Reveal.
        float RevealAt(float2 uv)
        {
            float2 m = (uv - _RevealCenter.xy) * _RevealCenter.zw;
            return length(m) + RevealNoise(m * 9.0) * 0.12;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half3 Rainbow(half hue)
            {
                return saturate(abs(frac(hue + half3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
            }

            half4 Frag(Varyings input, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                half4 texel = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                clip(texel.a - _Cutoff);
                float behindFront = _Reveal - RevealAt(input.uv);
                clip(behindFront);
                half front = saturate(1.0 - behindFront / 0.1);
                float2 metres = (input.uv - _RevealCenter.xy) * _RevealCenter.zw;
                half glint = step(0.97, RevealHash(floor(metres * 150.0))) * saturate(1.0 - behindFront / 0.35);

                float3 normal = normalize(input.normalWS) * (frontFace ? 1.0 : -1.0);
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                bool held = _Held > 0.5;
                // Held: the same maths in view space (x right, y up), so only the sticker's pose relative to the eye counts.
                float3 n = held ? TransformWorldToViewDir(normal, true) : normal;
                float3 p = held ? TransformWorldToView(input.positionWS) : input.positionWS;
                float3 v = held ? float3(0, 0, 1) : view; // the held camera is orthographic: it looks straight along -z
                half facing = saturate(dot(n, v));

                half holo = frontFace ? _Holo : 0;
                half gloss = frontFace ? _Gloss : 0;
                half3 albedo = frontFace ? texel.rgb : _BackColor.rgb;
                albedo = lerp(albedo, _Highlight.rgb, _Highlight.a);

                // Holographic foil: hue shifts with the viewing angle and across the surface.
                half3 rainbow = Rainbow(facing * 2.2 + dot(p, float3(0.9, 0.7, 1.1)));
                half sheen = holo * (0.15 + 0.85 * pow(1.0 - facing, 1.5));
                albedo = lerp(albedo, albedo * (0.6 + 0.6 * rainbow), sheen * 0.5);

                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.normalWS = normal;
                lighting.viewDirectionWS = view;
                lighting.shadowCoord = float4(0, 0, 0, 0);
                lighting.bakedGI = SampleSH(normal);
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                // A fake room to reflect: warm floor below, bright ceiling above.
                float3 reflected = reflect(-v, n);
                half3 room = lerp(half3(0.32, 0.24, 0.17), half3(1.0, 0.97, 0.92), saturate(reflected.y * 0.6 + 0.5));
                half fresnel = 0.05 + 0.95 * pow(1.0 - facing, 5.0);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = frontFace ? _Metallic : 0;
                surface.smoothness = frontFace ? _Smoothness : 0.15;
                surface.occlusion = 1;
                surface.alpha = 1;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = room * fresnel * gloss * 0.35
                                   + rainbow * sheen * 0.22
                                   + (albedo * 0.85 + 0.15) * _Glow
                                   + half3(1.0, 0.8, 0.35) * (front * front * 2.5)
                                   + glint * 2.5
                                   + _Highlight.rgb * (_Highlight.a * 0.6);

                half4 color;
                if (held)
                {
                    // A soft key light from above left, toward the viewer, plus fill; a gentle highlight for smooth finishes.
                    half3 key = normalize(half3(-0.45, 0.6, 0.65));
                    half diffuse = 0.5 + 0.6 * saturate(dot(n, key));
                    half3 halfway = normalize(key + v);
                    half specular = pow(saturate(dot(n, halfway)), exp2(9.0 * surface.smoothness + 1.0)) * surface.smoothness * 0.3;
                    color = half4(surface.albedo * diffuse + specular + surface.emission, 1);
                }
                else
                    color = UniversalFragmentPBR(lighting, surface);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a - _Cutoff);
                clip(_Reveal - RevealAt(input.uv));
                return 0;
            }
            ENDHLSL
        }
    }
}
