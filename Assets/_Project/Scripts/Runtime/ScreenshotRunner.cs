using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProjectTools
{
    /// <summary>
    /// Takes screenshots of the composited frame (UI included) when the player is started by scripts/screenshot.sh,
    /// then quits. Does nothing unless the player was started with -screenshot-out.
    /// Arguments: -screenshot-out DIR, -screenshot-frames 30,120 (frame numbers), -screenshot-scene PATH (optional).
    /// </summary>
    public sealed class ScreenshotRunner : MonoBehaviour
    {
        string _outDir;
        int[] _frames;
        int _next;
        int _startFrame;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            string outDir = Argument("-screenshot-out");
            if (outDir == null)
                return;

            int[] frames = (Argument("-screenshot-frames") ?? "60")
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(int.Parse)
                .OrderBy(f => f)
                .ToArray();
            if (frames.Length == 0 || frames[0] < 1)
                throw new ArgumentException("-screenshot-frames needs positive frame numbers, e.g. 30,120");

            // Xvfb has no window manager, so the window never gets focus; a player without focus pauses.
            Application.runInBackground = true;
            Directory.CreateDirectory(outDir);
            Debug.Log($"[ScreenshotRunner] Capturing frames {string.Join(",", frames)} into {outDir}");
            var host = new GameObject(nameof(ScreenshotRunner));
            DontDestroyOnLoad(host);
            var runner = host.AddComponent<ScreenshotRunner>();
            runner._outDir = outDir;
            runner._frames = frames;

            string scene = Argument("-screenshot-scene");
            if (scene != null)
                SceneManager.LoadScene(scene);

            Application.logMessageReceived += (message, stack, type) =>
            {
                if (type == LogType.Exception)
                {
                    Debug.LogError("[ScreenshotRunner] Exception while capturing; quitting with code 1.");
                    Application.Quit(1);
                }
            };
        }

        void Start() => _startFrame = Time.frameCount;

        void LateUpdate()
        {
            int frame = Time.frameCount - _startFrame;
            if (_next < _frames.Length && frame >= _frames[_next])
            {
                string path = Path.Combine(_outDir, $"frame-{_frames[_next]:D5}.png");
                ScreenCapture.CaptureScreenshot(path);
                Debug.Log($"[ScreenshotRunner] {path} ({Screen.width}x{Screen.height})");
                _next++;
            }
            else if (_next == _frames.Length && frame > _frames[^1] + 2)
            {
                // CaptureScreenshot writes at the end of the frame; give the last one a couple of frames.
                Application.Quit(0);
            }
        }

        static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
