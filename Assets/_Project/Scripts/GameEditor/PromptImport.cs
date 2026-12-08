using UnityEditor;
using UnityEngine;

namespace StickerGame.GameEditor
{
    /// <summary>
    /// Input icons (Resources/Prompts): drawn on the HUD and in the menu at about a quarter of their size, so they keep
    /// mipmaps (trilinear) and skip compression, which would blur their edges.
    /// </summary>
    public sealed class PromptImport : AssetPostprocessor
    {
        public override uint GetVersion() => 1;

        void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Resources/Prompts/"))
                return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
