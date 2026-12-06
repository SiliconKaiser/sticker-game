using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace StickerGame.Game
{
    /// <summary>
    /// Sound effects, from Resources/Audio (picked from the Imphenzia Universal Sound FX library; see notes/audio.md).
    /// A name with numbered variants ("pickup-1", "pickup-2") plays one at random. Each play is nudged a little in pitch
    /// so repeats don't sound mechanical. Everything plays through the mixer's Effects group.
    /// </summary>
    public sealed class Sfx
    {
        readonly AudioSource _source;
        readonly AudioMixerGroup _group;
        readonly Dictionary<string, AudioClip[]> _clips = new Dictionary<string, AudioClip[]>();

        public Sfx(GameObject listener, AudioMixerGroup group)
        {
            _group = group;
            _source = listener.AddComponent<AudioSource>();
            _source.outputAudioMixerGroup = group;
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            foreach (AudioClip clip in Resources.LoadAll<AudioClip>("Audio"))
            {
                string name = clip.name;
                int dash = name.LastIndexOf('-');
                if (dash > 0 && int.TryParse(name.Substring(dash + 1), out _))
                    name = name.Substring(0, dash);
                _clips[name] = _clips.TryGetValue(name, out AudioClip[] some) ? Append(some, clip) : new[] { clip };
            }
            if (_clips.Count == 0)
                throw new InvalidOperationException("No sounds in Resources/Audio.");
        }

        static AudioClip[] Append(AudioClip[] clips, AudioClip clip)
        {
            var more = new AudioClip[clips.Length + 1];
            clips.CopyTo(more, 0);
            more[clips.Length] = clip;
            return more;
        }

        AudioClip Pick(string name)
        {
            if (!_clips.TryGetValue(name, out AudioClip[] clips))
                throw new ArgumentException($"No sound Resources/Audio/{name}.");
            return clips[UnityEngine.Random.Range(0, clips.Length)];
        }

        /// <summary>Plays a sound in the player's head (not placed in the room).</summary>
        /// <param name="pitchJitter">How far the pitch may stray either way: game sounds vary a little so repeats sound
        /// natural; the menu passes 0.</param>
        public void Play(string name, float volume = 1f, float pitchJitter = 0.042f) =>
            PlayPitched(name, volume, 1f + UnityEngine.Random.Range(-pitchJitter, pitchJitter));

        /// <summary>Plays a sound in the player's head at an exact pitch (1 = as recorded).</summary>
        public void PlayPitched(string name, float volume, float pitch)
        {
            _source.pitch = pitch;
            _source.PlayOneShot(Pick(name), volume);
        }

        /// <summary>Plays a sound from a point in the room.</summary>
        public void PlayAt(string name, Vector3 point, float volume = 1f)
        {
            var go = new GameObject($"Sound {name}");
            go.transform.position = point;
            var source = go.AddComponent<AudioSource>();
            source.outputAudioMixerGroup = _group;
            source.clip = Pick(name);
            source.volume = volume;
            source.pitch = 1f + UnityEngine.Random.Range(-0.08f, 0.08f);
            source.spatialBlend = 1f;
            source.minDistance = 0.6f;
            source.maxDistance = 12f;
            source.Play();
            UnityEngine.Object.Destroy(go, source.clip.length / source.pitch + 0.1f);
        }
    }
}
