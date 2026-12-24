using Orbital.View;
using UnityEditor;
using UnityEngine;

namespace Orbital.Editor
{
    /// <summary>
    /// Sets up files dropped into the music folder: streamed from disk, because Unity's default unpacks whole songs
    /// into memory when the game starts. Only on first import, so settings changed in the Inspector stay.
    /// </summary>
    public sealed class MusicImporter : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            if (!assetPath.Contains("/Resources/" + MusicPlayer.Folder + "/") || !assetImporter.importSettingsMissing) return;
            var importer = (AudioImporter)assetImporter;
            var settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.Streaming;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.7f;
            importer.defaultSampleSettings = settings;
        }
    }
}
