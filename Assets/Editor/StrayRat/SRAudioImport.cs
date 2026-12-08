// @role 导入 Resources/StrayRat/Audio 里的音效时自动设好：两条长的（背景音乐、下水道环境声）边播边解码，不整段解压进内存；短的一次性音效和脚步循环解压后常驻，播起来没有延迟。
// @calls (无)

using UnityEditor;
using UnityEngine;

namespace StrayRat.EditorTools
{
    public sealed class SRAudioImport : AssetPostprocessor
    {
        private const string Folder = "Assets/Resources/StrayRat/Audio/";

        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder)) return;

            var importer = (AudioImporter)assetImporter;
            AudioImporterSampleSettings s = importer.defaultSampleSettings;
            bool longClip = assetPath.EndsWith("MenuMusic.ogg") || assetPath.EndsWith("SewerAmbience.ogg");
            s.loadType = longClip ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = longClip ? 0.6f : 0.8f;
            importer.defaultSampleSettings = s;
            importer.loadInBackground = longClip;
        }
    }
}
