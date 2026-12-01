using UnityEngine;

namespace ProjectTools
{
    /// <summary>
    /// Draws "Build N" in the top-right corner of every scene, so you can tell at a glance which build a device runs.
    /// Starts by itself. Replace it with a label in the game's own UI once there is one.
    /// </summary>
    public sealed class BuildLabel : MonoBehaviour
    {
        string _text;
        GUIStyle _style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var host = new GameObject(nameof(BuildLabel));
            DontDestroyOnLoad(host);
            host.AddComponent<BuildLabel>();
        }

        void Awake() => _text = "Build " + BuildInfo.LoadBuildNumber();

        void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.UpperRight,
                fontSize = Mathf.Max(12, Screen.height / 50)
            };
            GUI.Label(new Rect(0, 4, Screen.width - 8, _style.fontSize * 2), _text, _style);
        }
    }
}
