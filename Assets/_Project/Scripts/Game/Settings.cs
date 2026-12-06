using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// The player's settings (pause menu → Settings), kept between sessions in PlayerPrefs (the browser's storage on
    /// the web). Changes apply at once; <see cref="Save"/> writes them.
    /// </summary>
    public sealed class Settings
    {
        public const float MinFieldOfView = 50f, MaxFieldOfView = 100f;
        public const float MinSensitivity = 0.25f, MaxSensitivity = 3f;

        /// <summary>The camera's vertical field of view, in degrees.</summary>
        public float FieldOfView = 70f;
        /// <summary>0 (silent) to 1 (full).</summary>
        public float MusicVolume = 0.6f;
        public float EffectsVolume = 0.8f;
        /// <summary>Multiplies how far the view turns per pixel of mouse movement.</summary>
        public float MouseSensitivity = 1f;
        public bool MouseInvertY;
        /// <summary>Multiplies the right stick's turn rate.</summary>
        public float PadSensitivity = 1f;
        public bool PadInvertY;

        const string Prefix = "settings.";

        public static Settings Load()
        {
            var s = new Settings();
            s.FieldOfView = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "fov", s.FieldOfView), MinFieldOfView, MaxFieldOfView);
            s.MusicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "music", s.MusicVolume));
            s.EffectsVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(Prefix + "effects", s.EffectsVolume));
            s.MouseSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "mouse", s.MouseSensitivity), MinSensitivity, MaxSensitivity);
            s.MouseInvertY = PlayerPrefs.GetInt(Prefix + "mouseInvertY", 0) != 0;
            s.PadSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "pad", s.PadSensitivity), MinSensitivity, MaxSensitivity);
            s.PadInvertY = PlayerPrefs.GetInt(Prefix + "padInvertY", 0) != 0;
            return s;
        }

        public void Save()
        {
            PlayerPrefs.SetFloat(Prefix + "fov", FieldOfView);
            PlayerPrefs.SetFloat(Prefix + "music", MusicVolume);
            PlayerPrefs.SetFloat(Prefix + "effects", EffectsVolume);
            PlayerPrefs.SetFloat(Prefix + "mouse", MouseSensitivity);
            PlayerPrefs.SetInt(Prefix + "mouseInvertY", MouseInvertY ? 1 : 0);
            PlayerPrefs.SetFloat(Prefix + "pad", PadSensitivity);
            PlayerPrefs.SetInt(Prefix + "padInvertY", PadInvertY ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
}
