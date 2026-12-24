using UnityEditor;
using UnityEngine;

namespace EG.EditorTools
{
    /// T72: how the game's sound files import, set on every import. The music (Resources/Audio/Music, made by
    /// ArtSource/audio/make_music.py) streams from disk as Vorbis at its own 44.1 kHz: decoded into memory on load, the
    /// nine tracks would take some 150 MB. Unity encodes each file again; at its best Vorbis quality the 14 minutes take
    /// 10.8 MB in the build, about 103 kbit/s (at 0.5: 7 MB, 66 kbit/s, too low for the orchestral boss). AC-S5: the sound
    /// adds at most 60 MB to the package. The effects (Resources/Audio/Sfx, T73: ArtSource/audio/make_sfx.py) are short and
    /// played often: decoded into memory on load (21 mono sounds, under 1.5 MB), Vorbis in the build.
    public sealed class AudioImport : AssetPostprocessor
    {
        const string Music = "Assets/_Project/Resources/Audio/Music/", Effects = "Assets/_Project/Resources/Audio/Sfx/";
        public const float MusicQuality = 1f;

        public override uint GetVersion() => 3;   // raised when the settings change: the files import again

        void OnPreprocessAudio()
        {
            var music = assetPath.StartsWith(Music);
            if (!music && !assetPath.StartsWith(Effects)) return;
            var importer = (AudioImporter)assetImporter;
            var s = importer.defaultSampleSettings;
            (s.loadType, s.compressionFormat, s.quality, s.sampleRateSetting) =
                (music ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad, AudioCompressionFormat.Vorbis, MusicQuality,
                 AudioSampleRateSetting.PreserveSampleRate);
            importer.defaultSampleSettings = s;
            importer.forceToMono = false;
        }
    }
}
