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
        static Shader _piece;
        static Shader _borderGlow;

        static Shader StickerShader => _sticker ??= Load("Shaders/Sticker");
        static Shader GhostShader => _ghost ??= Load("Shaders/Ghost");
        static Shader SparkleShader => _sparkle ??= Load("Shaders/Sparkle");
        static Shader PieceShader => _piece ??= Load("Shaders/Piece");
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

        /// <summary>A wooden piece: the mural on its front, wood (its grain continuing along the strip) on its edges.</summary>
        public static Material Piece(Texture2D texture, float woodOffsetMetres)
        {
            var material = new Material(PieceShader);
            material.SetTexture("_BaseMap", texture);
            material.SetFloat("_Smoothness", StickerSmoothness);
            material.SetFloat("_WoodOffset", woodOffsetMetres);
            return material;
        }

        /// <summary>A flat picture with the pieces' finish (a finished section's seamless overlay): matte, a slight sheen.</summary>
        public static Material Sticker(Texture2D texture)
        {
            var material = new Material(StickerShader);
            material.SetTexture("_BaseMap", texture);
            material.SetFloat("_Smoothness", StickerSmoothness);
            return material;
        }

        const float StickerSmoothness = 0.3f;

        /// <summary>Additive particles.</summary>
        public static Material Sparkle(Texture2D texture)
        {
            var material = new Material(SparkleShader);
            material.SetTexture("_BaseMap", texture);
            return material;
        }

        /// <summary>Additive glow from a texture's alpha (a snap's shared border); colour and strength in _Color.</summary>
        public static Material BorderGlow() => new Material(BorderGlowShader);

        /// <summary>The steps a ghost piece is drawn in, in order (see Ghost.shader).</summary>
        public enum GhostStep { Depth, Colour, XRay }

        public static Material Ghost(Texture2D texture, GhostStep step)
        {
            var material = new Material(GhostShader);
            material.SetTexture("_BaseMap", texture);
            material.renderQueue = (int)RenderQueue.Transparent + 10 + (int)step;
            material.SetFloat("_ZWrite", step == GhostStep.Depth ? 1f : 0f);
            material.SetFloat("_ColorMask", step == GhostStep.Depth ? 0f : 15f);
            material.SetFloat("_ZTest", (float)(step == GhostStep.XRay ? CompareFunction.Greater : CompareFunction.LessEqual));
            material.SetFloat("_Fade", step == GhostStep.XRay ? 0.35f : 1f);
            return material;
        }
    }
}
