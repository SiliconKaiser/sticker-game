using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace StickerGame.Game
{
    /// <summary>
    /// The title screen's softened room: a global volume over the baked colour grade that blurs the whole view a little
    /// (a Gaussian depth of field from the camera out) and takes some colour out. Set(amount) blends it: 1 full, 0 none.
    /// </summary>
    public sealed class IntroLook
    {
        readonly GameObject _object;
        readonly Volume _volume;

        public IntroLook(float desaturation, float blurFrom, float blurTo, float blurRadius)
        {
            Volume grade = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsSortMode.None).SingleOrDefault(v => v.isGlobal)
                           ?? throw new InvalidOperationException("No global colour grade volume in the scene (rebake the room).");
            if (!grade.sharedProfile.TryGet(out ColorAdjustments gradeAdjust) || !gradeAdjust.saturation.overrideState)
                throw new InvalidOperationException("The colour grade has no saturation to start from.");

            _object = new GameObject("Intro look");
            _volume = _object.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = grade.priority + 1f;
            VolumeProfile profile = _volume.profile; // a fresh instance of its own
            var adjust = profile.Add<ColorAdjustments>();
            adjust.saturation.Override(gradeAdjust.saturation.value - desaturation);
            var blur = profile.Add<DepthOfField>();
            blur.mode.Override(DepthOfFieldMode.Gaussian);
            blur.gaussianStart.Override(blurFrom);
            blur.gaussianEnd.Override(blurTo);
            blur.gaussianMaxRadius.Override(blurRadius);
            blur.highQualitySampling.Override(true);
        }

        /// <summary>
        /// Blends the look in by amount (0–1), as the volume's weight: saturation moves linearly toward the grade's, and
        /// the blur's reach slides out toward the defaults, beyond the room.
        /// </summary>
        public void Set(float amount) => _volume.weight = amount;

        public void Destroy() => UnityEngine.Object.Destroy(_object);
    }
}
