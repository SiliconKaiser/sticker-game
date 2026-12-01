using System;
using UnityEngine;

namespace ProjectTools
{
    /// <summary>
    /// The build number from Resources/BuildNumber.txt, bumped on every commit by the pre-commit hook
    /// (scripts/pre-commit-build-number.sh).
    /// </summary>
    public static class BuildInfo
    {
        const string BuildNumberResource = "BuildNumber";

        public static string LoadBuildNumber()
        {
            var asset = Resources.Load<TextAsset>(BuildNumberResource);
            if (asset == null)
                throw new InvalidOperationException($"Missing Resources/{BuildNumberResource}.txt");

            string buildNumber = asset.text.Trim();
            if (buildNumber.Length == 0)
                throw new InvalidOperationException($"Resources/{BuildNumberResource}.txt is empty.");
            return buildNumber;
        }
    }
}
