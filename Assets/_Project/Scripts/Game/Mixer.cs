using System;
using UnityEngine;
using UnityEngine.Audio;

namespace StickerGame.Game
{
    /// <summary>
    /// The audio mixer (Resources/Audio/Mixer.mixer, made by Tools → Sticker Game → Create Audio Mixer): Master → Music,
    /// Effects. The volume settings drive the groups' exposed volumes (the only mixer property web builds support).
    /// Also plays the music: one long track, looping, paused while the pause menu is open.
    /// </summary>
    public sealed class Mixer
    {
        const string MusicVolume = "MusicVolume";
        const string EffectsVolume = "EffectsVolume";
        const float MutedDb = -80f;

        readonly AudioMixer _mixer;
        readonly AudioSource _music;
        bool _musicStarted;
        public AudioMixerGroup Music { get; }
        public AudioMixerGroup Effects { get; }

        public Mixer(GameObject listener)
        {
            _mixer = Resources.Load<AudioMixer>("Audio/Mixer")
                     ?? throw new InvalidOperationException("Missing Resources/Audio/Mixer.mixer.");
            Music = Group("Music");
            Effects = Group("Effects");

            AudioClip track = Resources.Load<AudioClip>("Music/calm-piano")
                              ?? throw new InvalidOperationException("Missing Resources/Music/calm-piano.mp3.");
            _music = listener.AddComponent<AudioSource>();
            _music.clip = track;
            _music.loop = true;
            _music.playOnAwake = false;
            _music.spatialBlend = 0f;
            _music.outputAudioMixerGroup = Music;
        }

        AudioMixerGroup Group(string name)
        {
            AudioMixerGroup[] groups = _mixer.FindMatchingGroups("Master/" + name);
            if (groups.Length != 1)
                throw new InvalidOperationException($"The mixer has {groups.Length} groups named {name}, not 1.");
            return groups[0];
        }

        /// <summary>Starts the music, or carries on where it was paused.</summary>
        public void PlayMusic()
        {
            if (_music.isPlaying)
                return;
            if (_musicStarted)
                _music.UnPause();
            else
                _music.Play();
            _musicStarted = true;
        }

        public void PauseMusic() => _music.Pause();

        /// <param name="music">0 (silent) to 1 (full), like the sliders.</param>
        public void SetVolumes(float music, float effects)
        {
            Set(MusicVolume, music);
            Set(EffectsVolume, effects);
        }

        void Set(string parameter, float level)
        {
            // Loudness is logarithmic: a slider at half is about 6 dB down, not half the decibels.
            float db = level <= 0.0001f ? MutedDb : Mathf.Max(MutedDb, 20f * Mathf.Log10(level));
            if (!_mixer.SetFloat(parameter, db))
                throw new InvalidOperationException($"The mixer has no exposed parameter {parameter}.");
        }
    }
}
