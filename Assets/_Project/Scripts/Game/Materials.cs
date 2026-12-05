using System;
using StickerGame.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace StickerGame.Game
{
    /// <summary>Creates materials from the project's shaders (kept in Resources so builds include them).</summary>
    public static class Materials
    {
        static Shader _sticker;
        static Shader _ghost;
        static Shader _sparkle;
        static Shader _shadow;
        static Shader _borderGlow;

        static Shader StickerShader => _sticker ??= Load("Shaders/Sticker");
        static Shader GhostShader => _ghost ??= Load("Shaders/Ghost");
        static Shader SparkleShader => _sparkle ??= Load("Shaders/Sparkle");
        static Shader ShadowShader => _shadow ??= Load("Shaders/StickerShadow");
        static Shader BorderGlowShader => _borderGlow ??= Load("Shaders/BorderGlow");

        static Shader Load(string path)
        {
            var shader = Resources.Load<Shader>(path);
            if (shader == null)
                throw new InvalidOperationException($"Missing shader Resources/{path}.");
            return shader;
        }

        /// <summary>An opaque surface for the room and furniture.</summary>
        public static Material Solid(Color color, float smoothness = 0.15f, float glow = 0f)
        {
            var material = new Material(StickerShader);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Glow", glow);
            material.SetFloat("_Cull", (float)CullMode.Back);
            return material;
        }

        public static Material Sticker(Texture2D texture, StickerTexture finish)
        {
            var material = new Material(StickerShader);
            material.SetTexture("_BaseMap", texture);
            switch (finish)
            {
                case StickerTexture.Matte:
                    material.SetFloat("_Smoothness", 0.1f);
                    break;
                case StickerTexture.Glossy:
                    // Smooth enough for a soft sheen, not so smooth that the lights show as sharp spots.
                    material.SetFloat("_Smoothness", 0.62f);
                    material.SetFloat("_Gloss", 0.75f);
                    break;
                case StickerTexture.Holographic:
                    material.SetFloat("_Smoothness", 0.75f);
                    material.SetFloat("_Metallic", 0.25f);
                    material.SetFloat("_Gloss", 0.6f);
                    material.SetFloat("_Holo", 1f);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(finish), finish, null);
            }
            return material;
        }

        /// <summary>A soft dark silhouette of a sticker's texture, for its shadow on the wall.</summary>
        public static Material Shadow(Texture2D texture)
        {
            var material = new Material(ShadowShader);
            material.SetTexture("_BaseMap", texture);
            return material;
        }

        /// <summary>Additive particles.</summary>
        public static Material Sparkle(Texture2D texture)
        {
            var material = new Material(SparkleShader);
            material.SetTexture("_BaseMap", texture);
            return material;
        }

        /// <summary>Additive glow from a texture's alpha (a snap's shared border); colour and strength in _Color.</summary>
        public static Material BorderGlow() => new Material(BorderGlowShader);

        public static Material Ghost(Texture2D texture)
        {
            var material = new Material(GhostShader);
            material.SetTexture("_BaseMap", texture);
            return material;
        }
    }
}
