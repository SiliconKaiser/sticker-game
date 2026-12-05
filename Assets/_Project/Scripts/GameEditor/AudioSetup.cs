using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace StickerGame.GameEditor
{
    /// <summary>
    /// The audio assets' setup: music files stream instead of loading whole, and the mixer (Master → Music, Effects)
    /// that the volume settings drive.
    /// </summary>
    public static class AudioSetup
    {
        public const string MixerPath = "Assets/_Project/Resources/Audio/Mixer.mixer";

        /// <summary>
        /// Creates the mixer: groups Music and Effects under Master, their volumes exposed as MusicVolume and
        /// EffectsVolume (what <c>StickerGame.Game.Mixer</c> sets). Unity has no public API for building a mixer, so
        /// this uses the editor's own (internal) one, the same calls its Audio Mixer window makes; it fails loudly if
        /// those change. Run once: <c>scripts/editor.sh batch -executeMethod StickerGame.GameEditor.AudioSetup.CreateMixer -quit</c>.
        /// </summary>
        [MenuItem("Tools/Sticker Game/Create Audio Mixer")]
        public static void CreateMixer()
        {
            if (AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath) != null)
                throw new InvalidOperationException($"{MixerPath} already exists; delete it first to rebuild it.");

            Assembly editor = typeof(Editor).Assembly;
            Type controllerType = Find(editor, "AudioMixerController");
            Type groupType = Find(editor, "AudioMixerGroupController");
            Type groupPathType = Find(editor, "AudioGroupParameterPath");

            object mixer = Call(controllerType, null, "CreateMixerControllerAtPath", MixerPath);
            object master = controllerType.GetProperty("masterGroup", Any)?.GetValue(mixer)
                            ?? throw new MissingMemberException(controllerType.Name, "masterGroup");
            foreach (string name in new[] { "Music", "Effects" })
            {
                object group = Call(controllerType, mixer, "CreateNewGroup", name, false);
                Call(controllerType, mixer, "AddChildToParent", group, master);
                var volume = (GUID)Call(groupType, group, "GetGUIDForVolume");
                object path = Activator.CreateInstance(groupPathType, Any, null, new[] { group, (object)volume }, null);
                Call(controllerType, mixer, "AddExposedParameter", path);
                Rename(controllerType, mixer, volume, name + "Volume");
            }
            EditorUtility.SetDirty((UnityEngine.Object)mixer);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Sticker Game] Created {MixerPath}: Master → Music, Effects; exposed MusicVolume, EffectsVolume.");
        }

        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        static Type Find(Assembly assembly, string name) =>
            assembly.GetTypes().FirstOrDefault(t => t.Name == name)
            ?? throw new TypeLoadException($"No editor type {name} (Unity's internal mixer API changed).");

        static object Call(Type type, object target, string method, params object[] args)
        {
            MethodInfo info = type.GetMethods(Any).FirstOrDefault(m => m.Name == method && m.GetParameters().Length == args.Length)
                              ?? throw new MissingMethodException(type.Name, method);
            return info.Invoke(target, args);
        }

        /// <summary>Exposed parameters start as "MyExposedParam"; give the one for a GUID its name.</summary>
        static void Rename(Type controllerType, object mixer, GUID guid, string name)
        {
            PropertyInfo property = controllerType.GetProperty("exposedParameters", Any)
                                    ?? throw new MissingMemberException(controllerType.Name, "exposedParameters");
            var parameters = (Array)property.GetValue(mixer);
            for (int i = 0; i < parameters.Length; i++)
            {
                object parameter = parameters.GetValue(i);
                Type type = parameter.GetType();
                FieldInfo guidField = type.GetField("guid", Any) ?? throw new MissingFieldException(type.Name, "guid");
                if (!guidField.GetValue(parameter).Equals(guid))
                    continue;
                FieldInfo nameField = type.GetField("name", Any) ?? throw new MissingFieldException(type.Name, "name");
                nameField.SetValue(parameter, name);
                parameters.SetValue(parameter, i);
                property.SetValue(mixer, parameters);
                return;
            }
            throw new InvalidOperationException($"No exposed parameter for {name}.");
        }
    }

    /// <summary>
    /// Music (anything under Resources/Music): desktop builds stream it from disk instead of loading it whole (a track is
    /// ten minutes long). Web builds can't stream, so the default (which they use) keeps it compressed in memory and
    /// lets the browser play it, Unity's advice for web music. (The importer refuses a "Web"/"WebGL" override from
    /// script, so the web gets the default and desktop the override.)
    /// </summary>
    public sealed class MusicImport : AssetPostprocessor
    {
        public override uint GetVersion() => 5;

        void OnPreprocessAudio()
        {
            if (!assetPath.Contains("/Resources/Music/"))
                return;
            var importer = (AudioImporter)assetImporter;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.7f;
            importer.defaultSampleSettings = settings;
            importer.loadInBackground = true;

            AudioImporterSampleSettings desktop = settings;
            desktop.loadType = AudioClipLoadType.Streaming;
            if (!importer.SetOverrideSampleSettings("Standalone", desktop))
                throw new InvalidOperationException($"Couldn't set the desktop audio settings for {assetPath}.");
        }
    }

    /// <summary>
    /// Sound effects (Resources/Audio) load their data with the game, decompressed, instead of on first play: loading
    /// a sound the first time it plays made the game hitch then (the first snap, the first pickup).
    /// </summary>
    public sealed class SoundImport : AssetPostprocessor
    {
        public override uint GetVersion() => 1;

        void OnPreprocessAudio()
        {
            if (!assetPath.Contains("/Resources/Audio/"))
                return;
            var importer = (AudioImporter)assetImporter;
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.loadInBackground = false;
        }
    }
}
