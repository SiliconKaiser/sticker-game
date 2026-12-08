using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using StickerGame.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace StickerGame.Game
{
    /// <summary>
    /// Builds the room and the stickers, turns input into core actions and renders the results: the held item, the
    /// placement ghost, effects and the HUD. Lives on the "Game" object in Assets/Scenes/Room.unity.
    /// </summary>
    public sealed class GameController : MonoBehaviour
    {
        /// <summary>The game's name, as the intro and the menu show it.</summary>
        public const string Title = "Quiet Restoration";
        /// <summary>Fixed, so the mural is cut the same way every session; the scatter changes each time.</summary>
        const ulong LevelSeed = 20261201;
        const float InspectDegreesPerPixel = 0.3f;
        const float LookDegreesPerPixel = 0.09f;
        /// <summary>Turn rate at full right-stick deflection. The stick is curved (StickCurve), so most of its travel aims finely.</summary>
        const float StickDegreesPerSecond = 105f;
        /// <summary>The share of the turn rate that grows linearly with the stick; the rest grows with StickPower.</summary>
        const float StickLinearShare = 0.05f;
        const float StickPower = 5f;
        const float InspectStickDegreesPerSecond = 180f;
        /// <summary>
        /// The held stack, in the hand's space (PlayerRig.Hand: at the eyes, turning with the body, not tilting with the
        /// view; metres, x right, y up, z ahead). Items are held at their true size, as seen by the held items' camera
        /// (its field of view fixed, PlayerRig.HeldFieldOfView, so the stack looks the same at any field of view). The selected one is on top, facing
        /// the eyes and tipped back (top away), so its bottom edge shows, held at StackAnchor by its centroid's height
        /// (every item's centre at the same height, whatever its size or turn) and its turned outline's box's left edge
        /// (turning it moves it only sideways); StackAnchor is a share of the half view toward the right and up, when
        /// looking straight ahead, so the top item fills the right third of the screen; a wide or tall one runs off the
        /// screen's right or top and bottom edges
        /// (looking down shows the rest). The items below fan out behind it, each a step further right, lower and back,
        /// and turned a little more, so a slice of each one's picture shows. The whole stack swings down round the eyes by
        /// StackFollow of the view's pitch (up when looking up), so looking all the way down still shows about half the
        /// top item.
        /// </summary>
        const float HoldDistance = 0.7f;
        static readonly Vector2 StackAnchor = new Vector2(0.3f, -0.2f);
        const float StackTilt = 30f;
        /// <summary>From one item to the next one below it, in the top item's plane (x, y) and behind it (z, more than a piece's thickness).</summary>
        static readonly Vector3 FanStep = new Vector3(0.08f, -0.06f, 0.1f);
        const float FanTurn = -5f;
        const float StackFollow = 0.4f;
        /// <summary>Inspecting: the item's centre this far ahead, so its farthest point reaches this share of the half view.</summary>
        const float InspectFill = 0.6f;
        const float MinInspectDistance = 0.12f;
        /// <summary>After Resume, a click (or A) is ignored this long, and until it's let go: it was the click on Resume.</summary>
        const float ResumeClickGrace = 0.25f;
        /// <summary>A dropped item starts this far out along the view (closer if something's right in front).</summary>
        const float DropDistance = 0.5f;
        /// <summary>A throw leaves at this speed along the view, plus a lift (TossLift) that makes it arc when thrown level.</summary>
        const float TossSpeed = 2.4f, TossLift = 1.2f;
        /// <summary>Looking down, the lift fades out by this angle below level (degrees): the throw goes where the player looks.</summary>
        const float TossLiftFadeAngle = 45f;
        /// <summary>The most a thrown item spins as it leaves the hand (rad/s).</summary>
        const float TossSpin = 1.2f;
        /// <summary>
        /// The title screen: the view holds still, turns (from the left, a little higher) to the start view, holds again,
        /// then Play shows. Times in seconds from the start; turn in degrees.
        /// </summary>
        const float PanStart = 1f, PanLength = 9f;
        const float PlayAppearsAt = PanStart + PanLength + 1f;
        const float IntroYaw = -30f, IntroPitch = -6f;
        /// <summary>
        /// Behind the title the room is a little blurred and desaturated (saturation points below the colour grade's);
        /// both fade out linearly over IntroFadeOut seconds once play begins.
        /// </summary>
        const float IntroDesaturation = 35f, IntroBlurFrom = 0f, IntroBlurTo = 1.2f, IntroBlurRadius = 0.8f;
        const float IntroFadeOut = 1f;

        enum TargetKind
        {
            None,
            Wall,
            Loose,
            Other
        }

        struct Target
        {
            public TargetKind Kind;
            public int Wall;
            /// <summary>For a wall: the point under the crosshair, in wall mm.</summary>
            public Int2 AimMm;
            /// <summary>For a wall: from the player's body to the aimed point, across the floor. Otherwise along the aim.</summary>
            public int DistanceMm;
            /// <summary>The loose group, or the group stuck on the aimed wall cell; -1 if none.</summary>
            public int Group;
            public Vector3 Point;
            public Vector3 Normal;
        }

        GameConfig _config;
        Level _level;
        PieceArt[] _art;
        Session _session;
        Room _room;
        StickerViews _views;
        PlayerRig _player;
        Ghost _ghost;
        GlowEffects _glow;
        ParticleSystem _sparkles;
        MuralArt[] _murals;
        Controls _controls;
        float _cell;
        bool _ready;
        bool _scripted;

        Target _target;
        PlacementPreview _preview;
        ReticleKind _reticle = ReticleKind.Idle;
        float _reticleSince;
        /// <summary>Pieces pulsing: in the way of the ghost's spot (red), or the ones a snap sits against (green).</summary>
        readonly HashSet<int> _highlighted = new HashSet<int>();
        Sfx _sfx;
        Mixer _mixer;
        Settings _settings;
        PauseMenu _menu;
        /// <summary>Finished sections' seamless pictures (taken down again by a reset).</summary>
        readonly List<SectionReveal> _reveals = new List<SectionReveal>();
        bool _resetRequested;
        float _resumedAt = float.NegativeInfinity;
        bool _resumeClickHeld;
        ulong _scatterSeed;
        /// <summary>Playing with a controller: the game runs without locking the mouse.</summary>
        bool _padPlaying;
        /// <summary>The controller was the last device used (not the mouse or keyboard): on-screen hints name its buttons.</summary>
        bool _usingPad;
        /// <summary>Rotations of a held piece so far; the rotate hint shows until there have been RotateHintUntil.</summary>
        int _rotations;
        const int RotateHintUntil = 3;
        float _rotateHintAlpha;
        /// <summary>Switches between held items so far; with two or more held, the cycle hint shows until there have been CycleHintUntil.</summary>
        int _cycles;
        const int CycleHintUntil = 2;
        float _cycleHintAlpha;
        /// <summary>When play last asked for the mouse; the browser may take a moment to capture it.</summary>
        float _lockRequestedAt = float.NegativeInfinity;
        /// <summary>Seconds into the intro; negative when it isn't showing.</summary>
        float _introTime = -1f;
        float _introYaw, _introPitch;
        GUIStyle _introTitle, _introPlay, _introArrow;
        IntroLook _introLook;
        /// <summary>How much of the intro look is left as play begins (1 → 0 over IntroFadeOut); 0 once gone.</summary>
        float _introLookFade;
        float _handFlashUntil;
        bool _showDebug;
        float _fpsWindow, _fps, _worstFrameMs, _worstInWindow;
        int _fpsFrames;
        bool _inspecting;
        float _inspectBlend;
        float _inspectYaw, _inspectPitch;
        readonly List<(string Text, float Until)> _toasts = new List<(string, float)>();
        GUIStyle _label, _centered, _big, _small;

        IEnumerator Start()
        {
            // Let the loading message draw before the (blocking) build.
            yield return null;
            yield return null;
            Build();
            _ready = true;
            string scenario = Argument("-scenario");
            if (scenario == null)
                StartIntro();
            if (scenario != null)
            {
                _scripted = true;
                Time.captureDeltaTime = 1f / 30f; // screenshot frame numbers map to game time

                Scenarios.Run(scenario, this);
            }
            // On the web, the page's loading screen stays up until now: the first frame of the title screen is drawn.
            yield return null;
#if UNITY_WEBGL && !UNITY_EDITOR
            LoadingDone();
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <summary>Takes the web page's loading screen down (Plugins/WebGL/Loading.jslib).</summary>
        [DllImport("__Internal")]
        static extern void LoadingDone();
#endif

        void OnDestroy()
        {
            _controls?.Dispose();
            LandingWatcher.Landed -= OnLanded;
        }

        Texture2D _pointerTexture;
        bool _pointerShown;

        /// <summary>
        /// The game's own mouse pointer (a gold dot in a ring; tools/promo/cursor.py), drawn by the game where the mouse
        /// is (browsers ignored Unity's hardware cursor); the system pointer stays hidden.
        /// </summary>
        void SetCursor()
        {
            TextAsset png = Resources.Load<TextAsset>("Cursors/cursor")
                            ?? throw new InvalidOperationException("Missing Resources/Cursors/cursor.bytes.");
            _pointerTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!_pointerTexture.LoadImage(png.bytes))
                throw new InvalidOperationException("Resources/Cursors/cursor.bytes isn't a PNG.");
            Cursor.visible = false;
        }

        /// <summary>Frames after the pointer is shown before its position is trusted (unlocking moves the mouse once).</summary>
        const int PointerSettleFrames = 2;
        int _pointerSettledFrame;
        Vector2 _pointerSettledAt;
        bool _pointerMoved;

        /// <summary>
        /// Shows or hides the game's pointer. Right after the mouse is released its reported position is stale (and jumps
        /// once), so the pointer only appears once the player actually moves the mouse.
        /// </summary>
        void ShowPointer(bool shown)
        {
            if (shown && !_pointerShown)
            {
                _pointerMoved = false;
                _pointerSettledFrame = Time.frameCount + PointerSettleFrames;
            }
            _pointerShown = shown;
            Cursor.visible = false;
        }

        void TrackPointer()
        {
            if (!_pointerShown || _pointerMoved || Mouse.current == null)
                return;
            Vector2 at = Mouse.current.position.ReadValue();
            if (Time.frameCount <= _pointerSettledFrame)
                _pointerSettledAt = at;
            else if (at != _pointerSettledAt)
                _pointerMoved = true;
        }

        void DrawPointer(float scale)
        {
            if (!_pointerShown || !_pointerMoved || Event.current.type != EventType.Repaint)
                return;
            float size = _pointerTexture.width * Mathf.Max(1f, scale * 0.8f);
            Vector2 at = Event.current.mousePosition;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), _pointerTexture);
        }

        void OnLanded(Vector3 point, float speed) => _sfx.PlayAt("land", point, Mathf.Clamp01(speed / 3f));

        // ------------------------------------------------------------------ build

        void Build()
        {
            float started = Time.realtimeSinceStartup;
            _config = new GameConfig();
            _cell = _config.CellMm / 1000f;
            Level level = _level = Levels.MuralRoom(art =>
            {
                var cells = Resources.Load<TextAsset>(art + "-cells");
                if (cells == null)
                    throw new InvalidOperationException($"Missing Resources/{art}-cells.bytes.");
                return cells.bytes;
            });
            WallSpec[] walls = level.Walls;
            _murals = walls.Select(w => new MuralArt(w)).ToArray();

            if (GameObject.Find(Room.LookName) == null)
                throw new InvalidOperationException($"The scene has no \"{Room.LookName}\": run Tools → Sticker Game → Build & Bake Room.");
            _room = Room.Build(walls, _cell);
            _player = PlayerRig.Create(_room.PlayerStart, _room.PlayerStartYaw);
            string seedArgument = Argument("-seed");
            ulong scatterSeed = seedArgument != null ? ulong.Parse(seedArgument) : (ulong)DateTime.Now.Ticks;
            _scatterSeed = scatterSeed;
            _session = Session.Create(_config, level, _room.Areas, LevelSeed, scatterSeed,
                _room.ScatterAreas.Select(a => a.WeightCm2).ToArray());
            float loaded = Time.realtimeSinceStartup;

            var art = _art = new PieceArt[_session.Pieces.Count];
            FrameArt frame = FrameArt.Load();
            // The strip turns a corner between walls: their frames meet in mitres there (not at its two ends).
            foreach (Piece piece in _session.Pieces)
                art[piece.Id] = PieceArt.Build(piece, _murals[piece.HomeWall], _cell, frame,
                    level.StripStart(piece.HomeWall) * _cell, piece.HomeWall > 0, piece.HomeWall < walls.Length - 1);

            _views = new StickerViews(_session, _level, _room, art, _cell, _player.Controller);
            foreach (Group group in _session.Groups.Where(g => g.State == GroupState.Correct).ToList())
                _views.PoseOnWall(group.Id);
            Scatter();

            _ghost = new Ghost(_murals);
            _glow = gameObject.AddComponent<GlowEffects>();
            _sparkles = Sparkles.Create();
            _controls = new Controls();
            _mixer = new Mixer(_player.Camera.gameObject);
            _sfx = new Sfx(_player.Camera.gameObject, _mixer.Effects);
            _settings = Settings.Load();
            _menu = new PauseMenu(_controls, _settings, Resume, () => _resetRequested = true, ApplySettings,
                (name, volume) => _sfx.Play(name, volume, 0f));
            ApplySettings();
            SetCursor();
            StartCoroutine(WarmUpShaders());
            LandingWatcher.Landed += OnLanded;
            _session.DrainEvents();
            Debug.Log($"[Sticker Game] {_session.Pieces.Count} pieces; loaded in {loaded - started:F2} s, " +
                      $"art and views in {Time.realtimeSinceStartup - loaded:F2} s; scatter seed {scatterSeed}.");
        }

        /// <summary>
        /// Draws one tiny quad with each effect material for a few frames, hidden under the intro (or the menu), so their
        /// shaders are compiled now: in the browser a shader compiles the first time something uses it, which made the
        /// first snap's glow (and the first ghost, the first finished section) hitch.
        /// </summary>
        IEnumerator WarmUpShaders()
        {
            var texture = new Texture2D(4, 4);
            var root = new GameObject("Shader warm-up").transform;
            root.SetParent(_player.Camera.transform, false);
            Material glow = Materials.BorderGlow();
            glow.SetTexture("_BaseMap", texture);
            Material[] materials =
            {
                Materials.Ghost(texture, Materials.GhostStep.Depth), Materials.Ghost(texture, Materials.GhostStep.Colour),
                Materials.Ghost(texture, Materials.GhostStep.XRay), glow, Materials.Sparkle(texture),
                Materials.Sticker(texture), Materials.Piece(texture, 0f)
            };
            Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            for (int i = 0; i < materials.Length; i++)
            {
                var go = new GameObject($"Warm-up {i}");
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(0.002f * i, 0f, 0.3f);
                go.transform.localScale = Vector3.one * 0.001f;
                go.AddComponent<MeshFilter>().sharedMesh = quad;
                go.AddComponent<MeshRenderer>().sharedMaterial = materials[i];
            }
            root.GetChild(materials.Length - 1).gameObject.layer = PlayerRig.HeldLayer; // the held items' camera too
            for (int frame = 0; frame < 3; frame++)
                yield return null;
            Destroy(root.gameObject);
            foreach (Material material in materials)
                Destroy(material);
            Destroy(texture);
        }

        /// <summary>
        /// Lays the loose pieces where the core scattered them, on the furniture or floor below each spot (above any
        /// piece already there), then lets physics settle them all before play starts: piles slide and tip into place.
        /// </summary>
        void Scatter()
        {
            Physics.SyncTransforms();
            foreach (ScatterSpot spot in _session.Scatter)
            {
                ScatterArea area = _room.ScatterAreas[spot.Surface];
                float x = Mathf.Lerp(area.Min.x, area.Max.x, spot.UPermille / 1000f);
                float z = Mathf.Lerp(area.Min.y, area.Max.y, spot.VPermille / 1000f);
                _views.LayLoose(spot.Group, x, z, SurfaceBelow(new Vector3(x, Room.Height - 0.2f, z)), spot.YawDegrees);
            }
            float started = Time.realtimeSinceStartup;
            _views.Settle(SettleSeconds);
            Debug.Log($"[Sticker Game] Scatter settled in {Time.realtimeSinceStartup - started:F2} s.");
        }

        /// <summary>The most simulated time the scatter gets to come to rest before play.</summary>
        const float SettleSeconds = 5f;
        /// <summary>A loose piece this far outside the room (through the floor or a wall) is brought back.</summary>
        const float RescueMargin = 0.3f;
        float _nextRescueCheck;

        /// <summary>The height of the room or furniture surface below a point, ignoring stickers.</summary>
        static float SurfaceBelow(Vector3 from)
        {
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, Room.Height, ~0, QueryTriggerInteraction.Ignore);
            float best = 0f, bestDistance = float.MaxValue;
            foreach (RaycastHit hit in hits)
                if (!(hit.collider is CharacterController) && !hit.collider.TryGetComponent(out PieceView _) &&
                    hit.distance < bestDistance)
                {
                    bestDistance = hit.distance;
                    best = hit.point.y;
                }
            return best;
        }

        // ------------------------------------------------------------------ frame

        void Update()
        {
            if (!_ready)
                return;

            CountFrame();
            _views.FreezeResting();
            TrackPointer();
            TrackInputDevice();
            FadeIntroLook();
            if (_introTime >= 0f)
            {
                UpdateIntro();
                return;
            }
            if (Debug.isDebugBuild && _controls.Debug.WasPressedThisFrame()) // development builds and the Editor only
                _showDebug = !_showDebug;
            if (_resetRequested)
            {
                _resetRequested = false;
                ResetRoom();
            }
            if (!UpdatePlayState())
            {
                _ghost.Hide();
                HighlightSnap(new PlacementPreview(PlacementKind.None));
                UpdateHand();
                return;
            }

            HandleHandKeys();
            bool holding = _session.SelectedSlot >= 0;
            _inspecting = holding && (_scriptedInspect || _controls.Inspect.IsPressed());
            // A free mouse just moving over the page (while playing with a controller) doesn't turn the view.
            bool mouseLocked = Cursor.lockState == CursorLockMode.Locked;
            Vector2 mouse = _scripted || !mouseLocked ? Vector2.zero : _controls.Look.ReadValue<Vector2>();
            mouse *= _settings.MouseSensitivity;
            if (_settings.MouseInvertY)
                mouse.y = -mouse.y;
            Vector2 stick = _scripted ? Vector2.zero : _controls.LookStick.ReadValue<Vector2>();
            stick = StickCurve(stick) * (Time.deltaTime * _settings.PadSensitivity);
            if (_settings.PadInvertY)
                stick.y = -stick.y;
            if (_inspecting)
            {
                Vector2 tilt = mouse * InspectDegreesPerPixel + stick * InspectStickDegreesPerSecond;
                _inspectYaw = Mathf.Clamp(_inspectYaw - tilt.x, -75f, 75f);
                _inspectPitch = Mathf.Clamp(_inspectPitch + tilt.y, -75f, 75f);
            }
            else if (!_scripted)
            {
                _player.Turn(mouse * LookDegreesPerPixel + stick * StickDegreesPerSecond);
                _player.Move(_controls.Move.ReadValue<Vector2>(), Time.deltaTime);
            }

            if (Time.time >= _nextRescueCheck)
            {
                _nextRescueCheck = Time.time + 0.5f;
                int rescued = _views.Rescue(RescueMargin);
                if (rescued > 0)
                    Debug.LogWarning($"[Sticker Game] {rescued} loose piece(s) left the room and were brought back.");
            }

            Refresh();
            // The click (or A) that pressed Resume mustn't also act in the game.
            bool click = _controls.Click.WasPressedThisFrame() && !_resumeClickHeld &&
                         Time.unscaledTime - _resumedAt > ResumeClickGrace;
            if (_resumeClickHeld && !_controls.Click.IsPressed())
                _resumeClickHeld = false;
            if (!_inspecting && click)
                Click();
            if (!_inspecting && _controls.Drop.WasPressedThisFrame())
                Drop();
            ProcessEvents();
            UpdateHand();
        }

        /// <summary>Re-reads the aim, the placement preview, the ghost and the prompt.</summary>
        void Refresh()
        {
            _target = Aim();
            bool holding = _session.SelectedSlot >= 0;
            _preview = holding && !_inspecting && _target.Kind == TargetKind.Wall
                ? _session.PreviewPlacement(_target.Wall, _target.AimMm, _target.DistanceMm)
                : new PlacementPreview(PlacementKind.None);
            if (_preview.HasPose)
                _ghost.Show(_preview, _session, _views, _room, _cell);
            else
                _ghost.Hide();
            HighlightSnap(_preview);
            ReticleKind reticle = ChooseReticle();
            if (reticle != _reticle)
            {
                if (reticle == ReticleKind.Snap && !_scripted)
                    _sfx.Play("snap", 0.35f);
                _reticle = reticle;
                _reticleSince = Time.time;
            }
        }

        /// <summary>
        /// For a blocked snap, makes the stickers in the way pulse: amber for misplaced ones (placing knocks them off,
        /// when only those are in the way), red for correctly placed ones (they never move, so nothing happens). Clears
        /// the pieces that no longer pulse.
        /// </summary>
        void HighlightSnap(PlacementPreview preview)
        {
            // A slow pulse (strength 0.12-0.42), noticeable without strobing.
            float alpha = 0.12f + 0.3f * Blink.Wave;
            var colors = new Dictionary<int, Color>();
            if (preview.HasPose)
                foreach (int groupId in preview.Blockers)
                {
                    Group blocker = _session.GetGroup(groupId);
                    Color color = blocker.State == GroupState.Correct ? LockedBlocker : LooseBlocker;
                    color.a = alpha;
                    foreach (int pieceId in blocker.Pieces)
                        colors[pieceId] = color;
                }
            foreach (int pieceId in _highlighted)
                if (!colors.ContainsKey(pieceId))
                    _views.Piece(pieceId).Material.SetColor(HighlightId, Color.clear);
            _highlighted.Clear();
            foreach (KeyValuePair<int, Color> entry in colors)
            {
                _views.Piece(entry.Key).Material.SetColor(HighlightId, entry.Value);
                _highlighted.Add(entry.Key);
            }
        }

        static readonly int HighlightId = Shader.PropertyToID("_Highlight");
        static readonly Color LooseBlocker = new Color(1f, 0.62f, 0.18f);
        static readonly Color LockedBlocker = new Color(0.95f, 0.22f, 0.16f);

        /// <summary>
        /// The pause menu and capturing the mouse. Escape or Start (or losing the mouse, e.g. to another window) opens
        /// the menu; it resumes the game (with a controller: the mouse stays free). A click while playing with a
        /// controller captures the mouse too. Returns whether the game is being played this frame.
        /// </summary>
        bool UpdatePlayState()
        {
            if (_scripted)
                return !_menu.IsOpen;
            if (_menu.IsOpen)
            {
                _menu.Update();
                return false; // also in the frame it closes, so the press that resumed doesn't count in the game
            }
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            // The browser takes a moment to capture the mouse after a click, so give it a second before calling it lost.
            bool lockLost = !_padPlaying && !locked && Time.unscaledTime - _lockRequestedAt > 1f;
            if (_controls.Pause.WasPressedThisFrame() || lockLost)
            {
                OpenMenu(silent: false);
                return false;
            }
            if (_padPlaying && !locked && _controls.Click.WasPressedThisFrame() && _controls.Click.activeControl?.device is Mouse)
            {
                CaptureMouse();
                return false; // that click doesn't also count as a game click
            }
            return true;
        }

        void OpenMenu(bool silent)
        {
            _menu.Open();
            Cursor.lockState = CursorLockMode.Confined; // kept in the window (not possible in a browser)
            ShowPointer(true);
            _padPlaying = false;
            Time.timeScale = 0f;
            _mixer.PauseMusic();
            if (!silent)
                _sfx.Play("pause", 0.5f, 0f);
        }

        /// <summary>Closes the menu and plays on (pad: with a controller, leaving the mouse free).</summary>
        void Resume(bool pad)
        {
            _menu.Close();
            Time.timeScale = 1f;
            if (pad)
            {
                _padPlaying = true;
                ShowPointer(false);
            }
            else
                CaptureMouse();
            _usingPad = pad;
            _sfx.Play("resume", 0.5f, 0f);
            _resumedAt = Time.unscaledTime;
            _resumeClickHeld = true;
            _mixer.PlayMusic();
        }

        void CaptureMouse()
        {
            Cursor.lockState = CursorLockMode.Locked;
            ShowPointer(false);
            _padPlaying = false;
            _lockRequestedAt = Time.unscaledTime;
        }

        void ApplySettings()
        {
            _player.SetFieldOfView(_settings.FieldOfView);
            _mixer.SetVolumes(_settings.MusicVolume, _settings.EffectsVolume);
        }

        // ------------------------------------------------------------------ title

        /// <summary>
        /// The title screen before play: the room fades in from black while the view drifts slowly round to the start
        /// view, the title (in Italianno) fades in, then a Play button shows in the bottom-right corner and
        /// everything stays until it's pressed. It can't be skipped. The room behind is softened (IntroLook) until then.
        /// </summary>
        void StartIntro()
        {
            _introTime = 0f;
            _introYaw = _player.Yaw;
            _introPitch = _player.Pitch;
            Cursor.lockState = CursorLockMode.None;
            ShowPointer(false);
            _introLook = new IntroLook(IntroDesaturation, IntroBlurFrom, IntroBlurTo, IntroBlurRadius);
            _introLook.Set(1f);
            UpdateIntroView();
        }

        bool PlayShowing => _introTime >= PlayAppearsAt;

        void UpdateIntro()
        {
            _introTime += Time.deltaTime;
            UpdateIntroView();
            if (_scripted)
                return;
            ShowPointer(PlayShowing);
            Cursor.lockState = PlayShowing ? CursorLockMode.Confined : CursorLockMode.None;
            if (!PlayShowing)
                return;
            bool pad = Gamepad.current != null && PadTouched(Gamepad.current);
            // The mouse presses Play in OnGUI (it needs the button's rect); keys and buttons press it here.
            if (_controls.Submit.WasPressedThisFrame() || _controls.Pause.WasPressedThisFrame() && pad)
                BeginPlay(pad);
        }

        void BeginPlay(bool pad)
        {
            _introTime = -1f;
            _player.SetLook(_introYaw, _introPitch);
            _introLookFade = 1f;
            Resume(pad);
        }

        void FadeIntroLook()
        {
            if (_introLookFade <= 0f)
                return;
            _introLookFade = Mathf.Max(0f, _introLookFade - Time.unscaledDeltaTime / IntroFadeOut);
            _introLook.Set(_introLookFade);
            if (_introLookFade > 0f)
                return;
            _introLook.Destroy();
            _introLook = null;
        }

        void UpdateIntroView()
        {
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((_introTime - PanStart) / PanLength));
            _player.SetLook(_introYaw + IntroYaw * (1f - t), _introPitch + IntroPitch * (1f - t));
        }

        /// <summary>Fades between a and b seconds into the intro (0 before, 1 after).</summary>
        float IntroRamp(float a, float b) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, _introTime));

        void DrawIntro(float scale)
        {
            if (_introTitle == null || _introTitle.fontSize != Mathf.RoundToInt(120f * scale))
            {
                Font font = Resources.Load<Font>("Fonts/Italianno-Regular")
                            ?? throw new InvalidOperationException("Missing Resources/Fonts/Italianno-Regular.ttf.");
                _introTitle = new GUIStyle(GUI.skin.label)
                {
                    font = font, fontSize = Mathf.RoundToInt(120f * scale), alignment = TextAnchor.MiddleCenter,
                    wordWrap = false, clipping = TextClipping.Overflow
                };
                _introTitle.normal.textColor = Color.white;
                _introPlay = new GUIStyle(_introTitle) { fontSize = Mathf.RoundToInt(50f * scale) };
                _introArrow = new GUIStyle(_introTitle) { font = Fonts.Regular, fontSize = Mathf.RoundToInt(36f * scale) };
            }
            // Black lifts over the first two seconds; then the room dims a little behind the title, and stays so.
            float black = 1f - IntroRamp(0.2f, 2.4f);
            float veil = Mathf.Max(black, 0.3f * IntroRamp(PanStart + PanLength - 1.5f, PlayAppearsAt));
            GUI.color = new Color(0f, 0f, 0f, veil);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);

            float title = IntroRamp(1.0f, 2.8f);
            float line = IntroRamp(2.0f, 3.6f);
            float middle = Screen.height * 0.42f;
            var titleRect = new Rect(0, middle - 80f * scale, Screen.width, 140f * scale);
            ShadowedIntro(titleRect, Title, _introTitle, new Color(1f, 0.97f, 0.9f, title), scale);
            float lineWidth = 240f * scale * line;
            GUI.color = new Color(1f, 0.85f, 0.55f, 0.8f * line);
            GUI.DrawTexture(new Rect((Screen.width - lineWidth) / 2f, middle + 52f * scale, lineWidth, Mathf.Max(1f, 1.5f * scale)),
                Texture2D.whiteTexture);

            float play = IntroRamp(PlayAppearsAt, PlayAppearsAt + 1f);
            if (play <= 0f)
            {
                GUI.color = Color.white;
                return;
            }
            float margin = 48f * scale;
            var playRect = new Rect(Screen.width - margin - 200f * scale, Screen.height - margin - 90f * scale, 200f * scale, 90f * scale);
            bool hover = !_scripted && playRect.Contains(Event.current.mousePosition);
            // A soft shadow pooled in the corner so the word reads over any part of the room; the word itself stays
            // still, between two small arrows that nudge outward and back together.
            Vector2 centre = playRect.center;
            GUI.color = new Color(0f, 0f, 0f, 0.8f * play);
            GUI.DrawTexture(Centred(centre, 640f * scale, 380f * scale), SoftSpot);
            GUI.DrawTexture(Centred(centre, 360f * scale, 200f * scale), SoftSpot);
            float bright = hover ? 1f : 0.9f;
            ShadowedIntro(playRect, "Play", _introPlay, new Color(bright, bright * 0.95f, bright * 0.86f, play), scale);
            float nudge = 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * Mathf.PI); // 0 → 1 → 0 every 2 s, eased
            float wordHalf = _introPlay.CalcSize(new GUIContent("Play")).x / 2f;
            float offset = wordHalf + (12f + 5f * nudge) * scale;
            var arrowColor = new Color(0.85f, 0.71f, 0.42f, play * (1f - 0.45f * nudge));
            var arrowSize = new Vector2(30f * scale, playRect.height);
            float arrowY = playRect.y - 2f * scale; // level with the script's x-height
            ShadowedIntro(new Rect(centre.x - offset - arrowSize.x / 2f, arrowY, arrowSize.x, arrowSize.y), "\u2039", _introArrow,
                arrowColor, scale);
            ShadowedIntro(new Rect(centre.x + offset - arrowSize.x / 2f, arrowY, arrowSize.x, arrowSize.y), "\u203A", _introArrow,
                arrowColor, scale);
            GUI.color = Color.white;
            if (PlayShowing && Event.current.type == EventType.MouseDown && Event.current.button == 0 && hover)
            {
                Event.current.Use();
                BeginPlay(false);
            }
        }

        static Rect Centred(Vector2 centre, float width, float height) =>
            new Rect(centre.x - width / 2f, centre.y - height / 2f, width, height);

        Texture2D _softSpot;

        /// <summary>A round spot, solid in the middle and fading smoothly to nothing at the edge (tinted with GUI.color).</summary>
        Texture2D SoftSpot
        {
            get
            {
                if (_softSpot != null)
                    return _softSpot;
                const int size = 128;
                _softSpot = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float t = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * t * t * (3f - 2f * t)));
                }
                _softSpot.SetPixels32(pixels);
                _softSpot.Apply();
                return _softSpot;
            }
        }

        static void ShadowedIntro(Rect rect, string text, GUIStyle style, Color color, float scale)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.35f * color.a);
            GUI.Label(new Rect(rect.x + 2f * scale, rect.y + 2f * scale, rect.width, rect.height), text, style);
            GUI.color = color;
            GUI.Label(rect, text, style);
        }

        static bool PadTouched(Gamepad pad)
        {
            if (pad.leftStick.ReadValue().sqrMagnitude > 0.25f || pad.rightStick.ReadValue().sqrMagnitude > 0.25f)
                return true;
            foreach (InputControl control in pad.allControls)
                if (control is ButtonControl button && button.wasPressedThisFrame)
                    return true;
            return false;
        }

        /// <summary>
        /// Puts every piece back where it started: the same session again (same seeds, so the same scatter and
        /// anchors), with fresh sticker objects; finished sections' pictures come down. The player stays put.
        /// </summary>
        void ResetRoom()
        {
            HighlightSnap(new PlacementPreview(PlacementKind.None));
            _ghost.Hide();
            _ghost.Forget();
            foreach (SectionReveal reveal in _reveals)
                reveal.Remove();
            _reveals.Clear();
            _glow.Clear();
            _sparkles.Clear();
            _views.Destroy();

            _session = Session.Create(_config, _level, _room.Areas, LevelSeed, _scatterSeed,
                _room.ScatterAreas.Select(a => a.WeightCm2).ToArray());
            _views = new StickerViews(_session, _level, _room, _art, _cell, _player.Controller);
            foreach (Group group in _session.Groups.Where(g => g.State == GroupState.Correct).ToList())
                _views.PoseOnWall(group.Id);
            Scatter();
            _session.DrainEvents();
            _preview = new PlacementPreview(PlacementKind.None);
            _target = new Target { Kind = TargetKind.None, Group = -1 };
            _inspecting = false;
            _toasts.Clear();
            Toast("Every piece is back where it started.");
            _sfx.Play("toss", 0.7f);
        }

        void HandleHandKeys()
        {
            bool holding = _session.SelectedSlot >= 0;
            int before = _session.SelectedSlot;
            if (_controls.RotateLeft.WasPressedThisFrame())
                _session.Rotate(1);
            if (_controls.RotateRight.WasPressedThisFrame())
                _session.Rotate(-1);
            if (holding && (_controls.RotateLeft.WasPressedThisFrame() || _controls.RotateRight.WasPressedThisFrame()))
            {
                _sfx.Play("rotate", 0.5f);
                _rotations++;
            }
            if (_controls.CyclePrevious.WasPressedThisFrame())
                _session.Cycle(-1);
            if (_controls.CycleNext.WasPressedThisFrame())
                _session.Cycle(1);
            float scroll = _controls.Scroll.ReadValue<float>();
            if (Mathf.Abs(scroll) > 0.01f)
                _session.Cycle(scroll > 0 ? -1 : 1);
            if (_session.SelectedSlot != before)
            {
                _sfx.Play("cycle", 0.6f);
                _cycles++;
            }
        }

        Target Aim()
        {
            Transform eye = _player.Camera.transform;
            RaycastHit[] hits = Physics.RaycastAll(eye.position, eye.forward, 5f, ~0, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == _player.Controller)
                    continue;
                if (hit.collider.TryGetComponent(out PieceView piece))
                {
                    Group group = _session.GroupOfPiece(piece.PieceId);
                    // On a wall, its side counts too: the ray meets the picture's plane beside it, but this is the
                    // piece being pointed at.
                    if (group.IsOnWall)
                        return WallTarget(group.Wall, OnPicture(group.Wall, eye, hit.point), hit.normal, group.Id);
                    if (group.State != GroupState.Loose)
                        continue;
                    if (!piece.Art.Covers(piece.transform.InverseTransformPoint(hit.point)))
                        continue;
                    return new Target
                    {
                        Kind = TargetKind.Loose, Group = group.Id, Point = hit.point, Normal = hit.normal,
                        DistanceMm = Mathf.RoundToInt(hit.distance * 1000f)
                    };
                }
                if (hit.collider.isTrigger)
                    continue;
                if (hit.collider.TryGetComponent(out WallSurface wall))
                    return WallTarget(wall.Wall, OnPicture(wall.Wall, eye, hit.point), hit.normal);
                if (hit.collider.TryGetComponent(out PastWallEdge _) && NearestWall(hit.point, out int near, out Vector3 onWall))
                    return WallTarget(near, onWall, -_room.WallFrames[near].forward);
                return new Target
                {
                    Kind = TargetKind.Other,
                    Group = -1, Point = hit.point, Normal = hit.normal,
                    DistanceMm = Mathf.RoundToInt(hit.distance * 1000f)
                };
            }
            return new Target { Kind = TargetKind.None, Group = -1 };
        }

        /// <summary>
        /// Where the eye's ray meets a wall's picture plane (the pieces' fronts, PieceArt.Thickness in front of the wall),
        /// so aiming at the bare wall or at a piece's edge picks the spot on the picture that is seen there.
        /// </summary>
        Vector3 OnPicture(int wall, Transform eye, Vector3 hit)
        {
            Transform frame = _room.WallFrames[wall];
            var plane = new Plane(frame.forward, frame.position);
            return plane.Raycast(new Ray(eye.position, eye.forward), out float distance) ? eye.position + eye.forward * distance : hit;
        }

        /// <summary>
        /// The wall a point (on the ceiling, skirting, door or window) is close to, and the point moved onto that wall's
        /// plane: aiming there means aiming just past the wall's stickable area.
        /// </summary>
        bool NearestWall(Vector3 point, out int wall, out Vector3 onWall)
        {
            const float near = 0.4f;
            wall = -1;
            onWall = point;
            float best = near;
            for (int w = 0; w < _room.WallFrames.Length; w++)
            {
                Vector3 local = _room.WallFrames[w].InverseTransformPoint(point);
                float width = _session.Walls[w].Width * _cell;
                if (Mathf.Abs(local.z) >= best || local.x < -near || local.x > width + near)
                    continue;
                best = Mathf.Abs(local.z);
                wall = w;
                onWall = _room.WallFrames[w].TransformPoint(local.x, local.y, 0f);
            }
            return wall >= 0;
        }

        /// <summary>A spot on a wall's picture plane; its group is <paramref name="hitGroup"/> (a sticker hit, e.g. on its side) or the one there.</summary>
        Target WallTarget(int wall, Vector3 point, Vector3 normal, int hitGroup = -1)
        {
            Vector3 local = _room.WallFrames[wall].InverseTransformPoint(point);
            var aim = new Int2(Mathf.RoundToInt(local.x * 1000f), Mathf.RoundToInt(local.y * 1000f));
            int piece = _session.PieceAt(wall, aim);
            // Reach is measured across the floor, so the top and bottom of the wall count as close as eye level.
            Vector3 across = point - _player.transform.position;
            across.y = 0f;
            return new Target
            {
                Kind = TargetKind.Wall, Wall = wall, AimMm = aim, Point = point, Normal = normal,
                DistanceMm = Mathf.RoundToInt(across.magnitude * 1000f),
                Group = hitGroup >= 0 ? hitGroup : piece >= 0 ? _session.GroupOfPiece(piece).Id : -1
            };
        }

        /// <summary>
        /// What the crosshair shows: what a click would do here (the same checks as Click), or why it can't. Replaces
        /// text prompts; the ghost shows where a held sticker would go.
        /// </summary>
        ReticleKind ChooseReticle()
        {
            if (_inspecting)
                return ReticleKind.Hidden;
            bool holding = _session.SelectedSlot >= 0;
            switch (_target.Kind)
            {
                case TargetKind.Wall:
                    if (holding && _preview.CanPlace)
                        return _preview.Kind == PlacementKind.Misplaced ? ReticleKind.Place : ReticleKind.Snap;
                    // Where it can't go, a click on a misplaced sticker peels it (often the one in the way).
                    if (_target.Group >= 0 && _session.GetGroup(_target.Group).State == GroupState.Misplaced)
                    {
                        if (_target.DistanceMm > _config.ReachMm)
                            return ReticleKind.Idle;
                        return _session.HandFull ? ReticleKind.HandFull : ReticleKind.Grab;
                    }
                    if (!holding)
                        return ReticleKind.Idle;
                    switch (_preview.Kind)
                    {
                        case PlacementKind.Blocked:
                        case PlacementKind.Invalid:
                            return ReticleKind.Blocked;
                        default:
                            return ReticleKind.Idle;
                    }
                case TargetKind.Loose:
                    if (_target.DistanceMm > _config.PickupReachMm)
                        return ReticleKind.Idle;
                    return _session.HandFull ? ReticleKind.HandFull : ReticleKind.Grab;
                default:
                    return ReticleKind.Idle;
            }
        }

        void Click()
        {
            switch (_target.Kind)
            {
                case TargetKind.Wall:
                    if (_preview.CanPlace)
                    {
                        _session.Place(_target.Wall, _target.AimMm, _target.DistanceMm);
                        return;
                    }
                    if (_target.Group >= 0 && _target.DistanceMm <= _config.ReachMm &&
                        _session.GetGroup(_target.Group).State == GroupState.Misplaced)
                    {
                        if (_session.HandFull)
                            HandsFull();
                        else
                            _session.Peel(_target.Group);
                        return;
                    }
                    if (_preview.HasPose || _preview.Kind == PlacementKind.OutOfReach)
                        _sfx.Play("nope", 0.6f);
                    return;
                case TargetKind.Loose:
                    if (_target.DistanceMm > _config.PickupReachMm)
                        return;
                    // With full hands nothing is dropped to make room: only Drop lets one go.
                    if (_session.HandFull)
                        HandsFull();
                    else
                        _session.PickUp(_target.Group, SeenRotation(_target.Group));
                    return;
            }
        }

        /// <summary>
        /// The quarter turn a loose group shows on screen: the direction its art's up points in the view, snapped to the
        /// nearest 90°. In the hand, rotation r shows the art turned r quarter turns counter-clockwise, so picking it up
        /// with this keeps it the way it lay.
        /// </summary>
        int SeenRotation(int groupId)
        {
            Vector3 up = _player.Camera.transform.InverseTransformDirection(_views.Get(groupId).Transform.up);
            if (up.x * up.x + up.y * up.y < 1e-4f) // its up points straight along the view
                return _session.GetGroup(groupId).Rotation;
            float counterClockwise = Mathf.Atan2(-up.x, up.y) * Mathf.Rad2Deg;
            return (Mathf.RoundToInt(counterClockwise / 90f) % 4 + 4) % 4;
        }

        /// <summary>A click that needs a free hand: a soft "no" and the held stack flashes.</summary>
        void HandsFull()
        {
            _sfx.Play("nope", 0.6f);
            _handFlashUntil = Time.time + 0.6f;
        }

        /// <summary>Drops the selected item: it falls from the hand, a little forward.</summary>
        void Drop()
        {
            if (_session.SelectedSlot < 0)
                return;
            Transform eye = _player.Camera.transform;
            int group = _session.Release();
            // It leaves from the middle of the view, not from the stack, and goes where the player looks: the throw
            // reads better that way. Thrown pieces never touch the player's body, so looking down it starts below the
            // eye and flies at the spot under the crosshair.
            float clear = DropDistance;
            // Something in the way (a wall, the table) brings the start closer; the player's own body doesn't (a ray
            // looking down passes through it).
            foreach (RaycastHit hit in Physics.RaycastAll(eye.position, eye.forward, DropDistance + 0.15f,
                         ~(1 << PlayerRig.HeldLayer), QueryTriggerInteraction.Ignore))
                if (hit.collider != _player.Controller)
                    clear = Mathf.Min(clear, Mathf.Max(hit.distance - 0.15f, 0.12f));
            Vector3 start = eye.position + eye.forward * clear;
            Quaternion facing = eye.rotation * Quaternion.Euler(0f, 0f, 90f * _session.GetGroup(group).Rotation);
            float below = Mathf.Asin(Mathf.Clamp(-eye.forward.y, -1f, 1f)) * Mathf.Rad2Deg; // degrees below level
            float lift = TossLift * Mathf.Clamp01(1f - below / TossLiftFadeAngle);
            // A slight random spin (up to TossSpin rad/s about any axis), so no two throws fly quite alike.
            _views.Toss(group, start, facing, eye.forward * TossSpeed + Vector3.up * lift + _player.Velocity,
                UnityEngine.Random.insideUnitSphere * TossSpin);
            _sfx.Play("toss", 0.7f);
        }

        void ProcessEvents()
        {
            foreach (GameEvent e in _session.DrainEvents())
            {
                switch (e.Kind)
                {
                    case GameEventKind.PickedUp:
                        _views.Hold(e.Group, _player.Hand);
                        Sound("pickup", 0.8f);
                        break;
                    case GameEventKind.Peeled:
                        _views.Hold(e.Group, _player.Hand);
                        Sound("peel", 0.7f);
                        break;
                    case GameEventKind.KnockedOff:
                        _views.KnockOff(e.Group, -_room.WallFrames[e.Wall].forward);
                        Sound("peel", 0.5f);
                        break;
                    case GameEventKind.PlacedMisplaced:
                        _views.PoseOnWall(e.Group);
                        Sound("stick", 0.9f);
                        break;
                    case GameEventKind.Joined:
                        Sound("correct", 0.7f);
                        _views.Merge(e.Group, e.Merged);
                        foreach (PieceView piece in _views.Get(e.Group).Pieces)
                            _glow.Add(piece.Material, 0f, 0.4f, 0.35f);
                        break;
                    case GameEventKind.PlacedCorrect:
                        Sound("correct", 0.7f);
                        _views.PoseOnWall(e.Group);
                        foreach (PieceView piece in _views.Get(e.Group).Pieces)
                            _glow.Add(piece.Material, 0f, 0.6f, 0.9f);
                        break;
                    case GameEventKind.SectionCompleted:
                        CelebrateSection(e.Section);
                        Toast($"{_session.Sections[e.Section].Name} is complete!");
                        Sound("section", 0.8f);
                        break;
                    case GameEventKind.AllCompleted:
                        Toast("The whole room is tidy. Well done!");
                        Sound("complete", 0.9f);
                        break;
                }
            }
        }

        /// <summary>
        /// The finished section sweeps into one seamless picture with sparkles (SectionReveal); then the pieces under
        /// it are hidden and it glows once.
        /// </summary>
        void CelebrateSection(int section)
        {
            _reveals.Add(SectionReveal.Begin(section, _session, _murals, _room, _cell, _sparkles, materials =>
            {
                foreach (Material material in materials)
                    _glow.Add(material, 0f, 1.4f, 0.45f);
            }));
        }

        void Toast(string text) => _toasts.Add((text, Time.time + 5f));

        /// <summary>Plays a game sound, except in scripted setups (they place hundreds of pieces at once).</summary>
        void Sound(string name, float volume)
        {
            if (!_scripted)
                _sfx.Play(name, volume);
        }

        /// <summary>
        /// Poses the held items as the stack (see HoldDistance), or the selected one up close while inspecting. Cycling
        /// moves them round the stack. The selected one stays there while its ghost shows on the wall. A click that
        /// needed a free hand flashes them amber.
        /// </summary>
        void UpdateHand()
        {
            int selected = _session.SelectedSlot;
            IReadOnlyList<int> hand = _session.Hand;
            _inspectBlend = Mathf.MoveTowards(_inspectBlend, _inspecting ? 1f : 0f, Time.deltaTime * 5f);
            if (!_inspecting)
            {
                _inspectYaw = Mathf.MoveTowards(_inspectYaw, 0f, Time.deltaTime * 200f);
                _inspectPitch = Mathf.MoveTowards(_inspectPitch, 0f, Time.deltaTime * 200f);
            }
            float flash = Mathf.Clamp01((_handFlashUntil - Time.time) / 0.6f) * (0.5f + 0.5f * Mathf.Sin(Time.time * 30f));
            var flashColor = new Color(1f, 0.6f, 0.15f, 0.6f * flash);
            float step = Mathf.Clamp01(Time.deltaTime * 10f);

            Camera eye = _player.Camera;
            Transform handSpace = _player.Hand;
            float halfHeight = Mathf.Tan(PlayerRig.HeldFieldOfView * 0.5f * Mathf.Deg2Rad);
            var corner = new Vector3(StackAnchor.x * halfHeight * eye.aspect, StackAnchor.y * halfHeight, 1f) * HoldDistance;
            Quaternion follow = Quaternion.Euler(StackFollow * _player.Pitch, 0f, 0f);
            corner = follow * corner;
            Quaternion facing = Quaternion.LookRotation(corner) * Quaternion.Euler(StackTilt, 0f, 0f);
            for (int k = 0; k < hand.Count; k++)
            {
                int id = hand[(selected + k) % hand.Count];
                Group group = _session.GetGroup(id);
                GroupView view = _views.Get(id);
                view.Root.SetActive(true);
                _views.Highlight(id, flashColor);

                // Its centroid (the pivot it turns about) level with the anchor and its turned outline's box's left
                // edge at it, so every item's centre is at the same height and turning one only moves it sideways.
                Quaternion pose = facing * Quaternion.Euler(0f, 0f, FanTurn * k);
                Rect face = _views.TurnedFace(id, group.Rotation);
                Vector3 hang = corner + facing * Vector3.Scale(FanStep, new Vector3(k, k, k));
                Vector3 position = hang - pose * new Vector3(face.xMin, 0f, 0f);
                if (k == 0 && _inspectBlend > 0f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, _inspectBlend);
                    float distance = Mathf.Max(MinInspectDistance, Radius(group) / (InspectFill * halfHeight));
                    Vector3 close = handSpace.InverseTransformPoint(eye.transform.TransformPoint(0f, 0f, distance));
                    Quaternion turned = Quaternion.Inverse(handSpace.rotation) * eye.transform.rotation *
                                        Quaternion.Euler(_inspectPitch, _inspectYaw, 0f);
                    position = Vector3.Lerp(position, close, t);
                    pose = Quaternion.Slerp(pose, turned, t);
                }
                Transform root = view.Transform;
                root.localPosition = Vector3.Lerp(root.localPosition, position, step);
                root.localRotation = Quaternion.Slerp(root.localRotation, pose * Quaternion.Euler(0f, 0f, 90f * group.Rotation), step);
                root.localScale = Vector3.Lerp(root.localScale, Vector3.one, step);
            }
        }

        /// <summary>How far the group reaches from its centroid (the pivot it's held by), across its face: its boxes' corners, frame included.</summary>
        float Radius(Group group)
        {
            Vector2 c = new Vector2(group.Centroid.X + 0.5f, group.Centroid.Y + 0.5f) * _cell;
            float most = 0f;
            foreach (int pieceId in group.Pieces)
            foreach (Bounds box in _views.Piece(pieceId).Art.Boxes)
            foreach (Vector2 corner in new[] { (Vector2)box.min, new Vector2(box.min.x, box.max.y), new Vector2(box.max.x, box.min.y), (Vector2)box.max })
                most = Mathf.Max(most, (corner - c).sqrMagnitude);
            return Mathf.Sqrt(most);
        }

        // ------------------------------------------------------------------ HUD

        void OnGUI()
        {
            EnsureStyles();
            if (!_ready)
                return;

            float scale = Mathf.Max(1f, Screen.height / 720f);
            if (_introTime >= 0f)
            {
                DrawIntro(scale);
                DrawPointer(scale);
                return;
            }
            bool paused = _menu.IsOpen;
            if (!paused)
                Reticle.Draw(_reticle, new Vector2(Screen.width / 2f, Screen.height / 2f), scale, Time.time, Time.time - _reticleSince);
            DrawProgress(scale);
            DrawHints(scale, paused);

            float y = 60 * scale;
            foreach ((string text, float until) in _toasts.Where(t => t.Until > Time.time))
            {
                Shadowed(new Rect(0, y, Screen.width, 40 * scale), text, _big);
                y += 44 * scale;
            }
            _toasts.RemoveAll(t => t.Until <= Time.time);

            _menu.Draw(scale);
            DrawPointer(scale);
            if (_showDebug)
                DrawDebug(scale);
        }

        /// <summary>
        /// Whether the controller or the mouse and keyboard was used last. A tilted stick or a pressed button means the
        /// controller; a key, a mouse button, the scroll wheel or a real mouse move (not a pixel's jitter) means the
        /// mouse and keyboard.
        /// </summary>
        void TrackInputDevice()
        {
            if (_scripted)
                return;
            if (Gamepad.current != null && PadTouched(Gamepad.current))
                _usingPad = true;
            else if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame ||
                     Mouse.current != null && (Mouse.current.leftButton.wasPressedThisFrame ||
                                               Mouse.current.rightButton.wasPressedThisFrame ||
                                               Mouse.current.scroll.ReadValue().sqrMagnitude > 0.01f ||
                                               Mouse.current.delta.ReadValue().sqrMagnitude > 9f))
                _usingPad = false;
        }

        /// <summary>
        /// Under the crosshair, fading in and out, naming the keys or the controller's buttons (whichever was used
        /// last): "Press Q or E to rotate" while a piece is held, until the player has rotated a few times, and below
        /// it "Press Z or X to switch pieces" once two or more items are held, until the player has switched a few
        /// times.
        /// </summary>
        void DrawHints(float scale, bool paused)
        {
            bool playing = !paused && !_inspecting;
            bool rotate = playing && _session.SelectedSlot >= 0 && _rotations < RotateHintUntil;
            bool cycle = playing && _session.Hand.Count >= 2 && _cycles < CycleHintUntil;
            if (Event.current.type == EventType.Repaint)
            {
                _rotateHintAlpha = Mathf.MoveTowards(_rotateHintAlpha, rotate ? 1f : 0f, Time.unscaledDeltaTime * 3f);
                _cycleHintAlpha = Mathf.MoveTowards(_cycleHintAlpha, cycle ? 1f : 0f, Time.unscaledDeltaTime * 3f);
            }
            float y = Screen.height * 0.72f;
            DrawHint(y, scale, _rotateHintAlpha, HintLine("Rotate", "to rotate"));
            DrawHint(y + 48f * scale * _rotateHintAlpha, scale, _cycleHintAlpha, HintLine("Cycle pieces", "to switch pieces"));
        }

        void DrawHint(float y, float scale, float alpha, List<string> line)
        {
            if (alpha <= 0f)
                return;
            Color color = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, alpha);
            Prompts.Draw(new Rect(0, y, Screen.width, 44 * scale), line, _big, _big.fontSize * 2.1f, centred: true, shadow: true);
            GUI.color = color;
        }

        /// <summary>
        /// "Press [Q] or [E] to rotate": an action's keys on the device used last (its first binding in
        /// <see cref="Controls.Map"/>), as icons.
        /// </summary>
        List<string> HintLine(string action, string what)
        {
            (string _, string[][] keyboard, string[][] pad) = Controls.Map.First(m => m.Action == action);
            var line = new List<string> { "Press " };
            line.AddRange(Prompts.Join((_usingPad ? pad : keyboard)[0].Select(key => new[] { key }), " or "));
            line.Add(" " + what);
            return line;
        }

        void EnsureStyles()
        {
            if (_label != null)
                return;
            int size = Mathf.Max(13, Screen.height / 48);
            _label = Fonts.Use(new GUIStyle(GUI.skin.label) { fontSize = size, wordWrap = false });
            _small = Fonts.Use(new GUIStyle(_label) { fontSize = Mathf.Max(11, size * 4 / 5) });
            _centered = Fonts.Use(new GUIStyle(_label) { alignment = TextAnchor.UpperCenter });
            _big = Fonts.Use(new GUIStyle(_label) { fontSize = size * 3 / 2, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold });
        }

        static void Shadowed(Rect rect, string text, GUIStyle style)
        {
            Color color = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.7f);
            GUI.Label(new Rect(rect.x + 1, rect.y + 1, rect.width, rect.height), text, style);
            GUI.color = color;
            GUI.Label(rect, text, style);
        }

        /// <summary>How many pieces aren't in their own spot yet.</summary>
        int PiecesLeft()
        {
            int correct = 0;
            for (int s = 0; s < _session.Sections.Count; s++)
                correct += _session.CorrectCount(s);
            return _session.Pieces.Count - correct;
        }

        void DrawProgress(float scale)
        {
            int left = PiecesLeft();
            string text = left == 0 ? "All done!" : left == 1 ? "1 piece left" : $"{left} pieces left";
            Shadowed(new Rect(16 * scale, 10 * scale, 400 * scale, 34 * scale), text,
                new GUIStyle(_big) { alignment = TextAnchor.MiddleLeft });
        }

        void CountFrame()
        {
            float dt = Time.unscaledDeltaTime;
            _fpsFrames++;
            _fpsWindow += dt;
            _worstInWindow = Mathf.Max(_worstInWindow, dt * 1000f);
            if (_fpsWindow < 0.5f)
                return;
            _fps = _fpsFrames / _fpsWindow;
            _worstFrameMs = _worstInWindow;
            _fpsFrames = 0;
            _fpsWindow = 0f;
            _worstInWindow = 0f;
        }

        string _buildNumber;

        /// <summary>The backtick (or Back) overlay: performance, the session and what the player is aiming at.</summary>
        void DrawDebug(float scale)
        {
            _buildNumber ??= Resources.Load<TextAsset>("BuildNumber")?.text.Trim() ?? "?";
            int correct = 0, misplaced = 0, loose = 0, held = 0, groups = 0;
            foreach (Group group in _session.Groups)
            {
                groups++;
                switch (group.State)
                {
                    case GroupState.Correct: correct += group.Pieces.Count; break;
                    case GroupState.Misplaced: misplaced += group.Pieces.Count; break;
                    case GroupState.Loose: loose += group.Pieces.Count; break;
                    case GroupState.Held: held += group.Pieces.Count; break;
                }
            }
            int moving = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None).Count(b => !b.isKinematic);
            Vector3 at = _player.transform.position;
            var lines = new List<string>
            {
                $"Build {_buildNumber}   Unity {Application.unityVersion}   {Application.platform}",
                $"{_fps:F0} fps   {1000f / Mathf.Max(1f, _fps):F1} ms   worst {_worstFrameMs:F1} ms",
                $"{Screen.width}x{Screen.height}   {SystemInfo.graphicsDeviceName}",
                $"Managed memory {GC.GetTotalMemory(false) / (1024 * 1024)} MB   time {Time.realtimeSinceStartup:F0} s",
                $"Scatter seed {_scatterSeed}   level seed {LevelSeed}",
                $"Pieces {_session.Pieces.Count}: correct {correct}, misplaced {misplaced}, loose {loose}, held {held}   groups {groups}",
                $"Physics bodies moving: {moving}",
                $"Player ({at.x:F2}, {at.y:F2}, {at.z:F2})  yaw {_player.Yaw:F0}°  pitch {_player.Pitch:F0}°",
                $"Aim: {_target.Kind}" + (_target.Kind == TargetKind.Wall ? $" wall {_target.Wall} at {_target.AimMm} mm" : "") +
                $"  {_target.DistanceMm} mm  group {_target.Group}",
                $"Preview: {_preview.Kind}" + (_preview.HasPose ? $"  rot {_preview.Rotation}  offset {_preview.Offset}" : "") +
                (_preview.Blockers.Length > 0 ? $"  blockers {string.Join(",", _preview.Blockers)}" : "") +
                (_preview.JoinGroups.Length > 0 ? $"  joins {string.Join(",", _preview.JoinGroups)}" : ""),
                $"Reticle: {_reticle}   hand {string.Join(",", _session.Hand)} (slot {_session.SelectedSlot})"
            };
            float lineHeight = 18 * scale, width = 640 * scale;
            var rect = new Rect(Screen.width - width - 10 * scale, 40 * scale, width, lines.Count * lineHeight + 12 * scale);
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            for (int i = 0; i < lines.Count; i++)
                GUI.Label(new Rect(rect.x + 8 * scale, rect.y + 6 * scale + i * lineHeight, width, lineHeight), lines[i], _small);
        }

        // ------------------------------------------------------------------ scripted setups (screenshots)

        /// <summary>
        /// Shapes the stick (already through the Input System's dead zone: tilt below 0.125 reads 0, above 0.925 reads
        /// 1, linear between) into a share of the full turn rate: a·r + (1 − a)·r⁵ along the stick's direction. Half
        /// tilt (r ≈ 0.47) turns at 4.5% of full speed, three quarters (r ≈ 0.78) at 31%.
        /// </summary>
        static Vector2 StickCurve(Vector2 stick)
        {
            float r = Mathf.Min(1f, stick.magnitude);
            return stick * (StickLinearShare + (1f - StickLinearShare) * Mathf.Pow(r, StickPower - 1f));
        }

        static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        /// <summary>Scripted setups for scripts/screenshot.sh (-- -scenario name). They act through the core only.</summary>
        static class Scenarios
        {
            public static void Run(string name, GameController game)
            {
                switch (name)
                {
                    case "start":
                        break;
                    case "hint":
                        AimHeldAtOwnSpot(game, wall: 2, offset: Vector2.zero);
                        break;
                    case "hint-edge": // the same with a piece along the band's top edge: its ghost shows its frame
                        AimHeldAtOwnSpot(game, wall: 2, offset: new Vector2(0f, -0.25f), height: 1f);
                        break;
                    case "near":
                        AimHeldAtOwnSpot(game, wall: 3, offset: new Vector2(0.35f, 0.1f));
                        break;
                    case "blocked":
                        Blocked(game);
                        break;
                    case "join":
                        Join(game);
                        break;
                    case "inspect":
                        Inspect(game);
                        break;
                    case "hand":
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.5f, 0.8f)), rotation: 1);
                        Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 0);
                        Hold(game, LoosePieceNear(game, 2, new Vector2(0.3f, 0.5f)), rotation: 0);
                        Hold(game, LoosePieceNear(game, 3, new Vector2(0.6f, 0.4f)), rotation: 2);
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.2f, 0.3f)), rotation: 0);
                        game._session.SelectSlot(1);
                        game._player.SetPose(new Vector3(3.2f, 0f, 2.0f), 0f, 0f);
                        break;
                    case "hand-long": // the most stretched loose piece alone in the hand, lying, then (-turned) upright
                    case "hand-long-turned":
                    {
                        Session session = game._session;
                        Piece longest = session.Pieces.Where(p => session.GroupOfPiece(p.Id).State == GroupState.Loose)
                            .OrderByDescending(p => (p.Max.X - p.Min.X + 1f) / (p.Max.Y - p.Min.Y + 1f)).First();
                        Hold(game, longest, rotation: name == "hand-long" ? 0 : 1);
                        game._player.SetPose(new Vector3(3.2f, 0f, 2.0f), 0f, 0f);
                        break;
                    }
                    case "hand-down": // the hand, looking as far down as the view goes: about half the top item still shows
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.5f, 0.8f)), rotation: 1);
                        Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 0);
                        Hold(game, LoosePieceNear(game, 2, new Vector2(0.3f, 0.5f)), rotation: 0);
                        Hold(game, LoosePieceNear(game, 3, new Vector2(0.6f, 0.4f)), rotation: 2);
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.2f, 0.3f)), rotation: 0);
                        game._session.SelectSlot(1);
                        game._player.SetPose(new Vector3(3.2f, 0f, 2.0f), 0f, 80f);
                        break;
                    case "hand-pad": // the hand, with the controller as the last device used
                        Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 1);
                        game._player.SetPose(new Vector3(3.2f, 0f, 2.0f), 0f, 0f);
                        game._usingPad = true;
                        break;
                    case "floor-corner-0": // looking down into a bottom corner of the room: 0 south-west, 1 north-west,
                    case "floor-corner-1": // 2 north-east, 3 south-east
                    case "floor-corner-2":
                    case "floor-corner-3":
                    {
                        int k = name[name.Length - 1] - '0';
                        float x = k == 2 || k == 3 ? game._room.Width : 0f, z = k == 1 || k == 2 ? game._room.Depth : 0f;
                        var corner = new Vector3(x, 0f, z);
                        var middle = new Vector3(game._room.Width / 2, 0f, game._room.Depth / 2);
                        game._player.SetPose(corner + (middle - corner).normalized * 1.3f, 0f, 0f);
                        game._player.LookAt(corner + Vector3.up * 0.15f);
                        break;
                    }
                    case "under-table": // a piece stood by a table leg falls against it; another drops under the table
                        game.StartCoroutine(UnderTheTable(game));
                        break;
                    case "progress":
                        Progress(game);
                        break;
                    case "seams": // the same, up close where most placed pieces meet: the cuts between them show
                    {
                        Progress(game);
                        Session session = game._session;
                        Piece most = session.Pieces.Where(p => session.GroupOfPiece(p.Id).State == GroupState.Correct &&
                                                                !session.IsSectionComplete(p.Section))
                            .OrderByDescending(p => p.Neighbors.Count(n => session.GroupOfPiece(n).State == GroupState.Correct))
                            .First();
                        Face(game, most.HomeWall, new Vector2(most.Centroid.X + 0.5f, most.Centroid.Y + 0.5f), 0.7f);
                        break;
                    }
                    case "complete":
                        Complete(game);
                        break;
                    case "complete-all": // every other section done first, then the last one: the end of the game
                        PlaceConnected(game, p => p.Section != 6);
                        game._toasts.Clear();
                        Complete(game);
                        break;
                    case "drop-down": // a piece thrown while looking almost straight down, as the player's right click does
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.5f, 0.5f)), rotation: 0);
                        game._player.SetPose(new Vector3(game._room.Width / 2f - 1.2f, 0f, 1.2f), 0f, 75f);
                        game.Drop();
                        break;
                    case "cycle-hint": // two pieces held: the rotate and switch hints, keys (or -pad: the controller's)
                    case "cycle-hint-pad":
                        AimHeldAtOwnSpot(game, wall: 2, offset: new Vector2(0.3f, 0.2f));
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.5f, 0.5f)), rotation: 0);
                        game._usingPad = name.EndsWith("-pad");
                        break;
                    case "stick":
                        game.StartCoroutine(StickAfterCarrying(game));
                        break;
                    case "offband":
                        OffTheBand(game, wide: false);
                        break;
                    case "offband-wide":
                        OffTheBand(game, wide: true);
                        break;
                    case "pickup":
                        game.StartCoroutine(PickUpFromTheFloor(game));
                        break;
                    case "pickup-frame": // the same, aiming at an edge piece's frame
                        game.StartCoroutine(PickUpFromTheFloor(game, byFrame: true));
                        break;
                    case "corner":
                        FinishedCorner(game);
                        break;
                    case "pinned":
                        PinnedToTheTop(game);
                        break;
                    case "toss":
                        game.StartCoroutine(TossOntoTheFloor(game));
                        break;
                    case "blocked-join":
                        BlockedJoin(game);
                        break;
                    case "curl":
                        Curled(game);
                        break;
                    case "window":
                        game._player.SetPose(new Vector3(game._room.Width / 2, 0f, 1.2f), 0f, 0f);
                        game._player.LookAt(new Vector3(game._room.Width / 2, 2.4f, game._room.Depth));
                        break;
                    case "room-a": // the Blender preview's views (tools/props/room_preview.py)
                        game._player.SetPose(new Vector3(0.45f, 0f, 0.45f), 0f, 0f);
                        game._player.LookAt(new Vector3(4.2f, 1.6f, 4.9f));
                        break;
                    case "room-b":
                        game._player.SetPose(new Vector3(0.5f, 0f, 4.4f), 0f, 0f);
                        game._player.LookAt(new Vector3(5.4f, 1.1f, 0.8f));
                        break;
                    case "paused":
                        game._menu.Open();
                        break;
                    case "settings":
                        game._menu.ShowTab(PauseMenu.Tab.Controls);
                        break;
                    case "settings-audio":
                        game._menu.ShowTab(PauseMenu.Tab.Audio);
                        break;
                    case "settings-graphics":
                        game._menu.ShowTab(PauseMenu.Tab.Graphics);
                        break;
                    case "intro":
                        game.StartIntro();
                        break;
                    case "hand-wall":
                        // Five held, nose to a wall: the stack must stay whole, drawn over the wall.
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.5f, 0.8f)), rotation: 1);
                        Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 0);
                        Hold(game, LoosePieceNear(game, 2, new Vector2(0.3f, 0.5f)), rotation: 0);
                        Hold(game, LoosePieceNear(game, 3, new Vector2(0.6f, 0.4f)), rotation: 2);
                        Hold(game, LoosePieceNear(game, 1, new Vector2(0.2f, 0.3f)), rotation: 0);
                        Face(game, wall: 2, new Vector2(40f, 30f), 0.3f);
                        break;
                    case "down":
                        game._player.SetPose(new Vector3(3.2f, 0f, 2.0f), 0f, 0f);
                        game._player.Turn(new Vector2(0f, -200f)); // as far down as the view goes
                        break;
                    case "reset-confirm":
                        game._menu.Open(PauseMenu.Page.ConfirmReset);
                        break;
                    case "reset":
                        game.StartCoroutine(ResetAfterPlaying(game));
                        break;
                    case "debug":
                        AimHeldAtOwnSpot(game, wall: 2, offset: Vector2.zero);
                        game._showDebug = true;
                        break;
                    case "trim": // the north-west corner close up: its rail, the band's frame, placed pieces' edges
                        Progress(game);
                        game._player.SetPose(new Vector3(0.9f, 0f, game._room.Depth - 1.1f), 0f, 0f);
                        game._player.LookAt(new Vector3(0f, 1.0f, game._room.Depth));
                        break;
                    case "side":
                        LookAtSide(game);
                        break;
                    case "door":
                        game._player.SetPose(new Vector3(game._room.Width - 1.6f, 0f, 1.3f), 0f, 0f);
                        game._player.LookAt(new Vector3(game._room.Width - 0.5f, 1.1f, 0f));
                        break;
                    case "floor":
                        game._player.SetPose(new Vector3(3.0f, 0f, 1.2f), 0f, 0f);
                        game._player.LookAt(new Vector3(2.6f, 0f, 2.0f));
                        break;
                    default:
                        throw new ArgumentException($"Unknown scenario {name}.");
                }
                game.ProcessEvents();
                game.Refresh();
            }

            static Piece LoosePieceNear(GameController game, int wall, Vector2 muralFraction, bool connected = false)
            {
                WallSpec spec = game._session.Walls[wall];
                var point = new Int2((int)(spec.Width * muralFraction.x), (int)(spec.Height * muralFraction.y));
                return game._session.Pieces
                    .Where(p => p.HomeWall == wall && game._session.GroupOfPiece(p.Id).State == GroupState.Loose &&
                                (!connected || Connected(game, p)))
                    .OrderBy(p => p.Centroid.DistanceSquared(point)).First();
            }

            /// <summary>Whether the piece's own spot counts yet (it touches a correct piece).</summary>
            static bool Connected(GameController game, Piece piece) =>
                game._session.TouchesCorrect(game._session.GroupOfPiece(piece.Id));

            /// <summary>
            /// Puts the chosen loose pieces in their own spots, growing out from the correct ones; each reachable piece
            /// goes in with the given chance per pass.
            /// </summary>
            static void PlaceConnected(GameController game, Func<Piece, bool> which, float chance = 1f, int passes = 1000)
            {
                Session session = game._session;
                var rng = new System.Random(5);
                for (int pass = 0; pass < passes; pass++)
                {
                    bool placed = false;
                    foreach (Piece piece in session.Pieces.Where(p => which(p) &&
                                 session.GroupOfPiece(p.Id).State == GroupState.Loose).ToList())
                    {
                        if (!Connected(game, piece) || rng.NextDouble() > chance)
                            continue;
                        Hold(game, piece, rotation: 0);
                        if (!session.Place(piece.HomeWall, session.CenterMm(piece.Centroid), 1000))
                            throw new InvalidOperationException($"Piece {piece.Id} didn't go into its spot.");
                        game.ProcessEvents();
                        placed = true;
                    }
                    if (!placed && chance >= 1f)
                        return;
                }
            }

            static void Hold(GameController game, Piece piece, int rotation)
            {
                Session session = game._session;
                Group group = session.GroupOfPiece(piece.Id);
                if (!session.PickUp(group.Id, rotation))
                    throw new InvalidOperationException($"Could not pick up piece {piece.Id}.");
                game.ProcessEvents();
            }

            /// <summary>Stands in front of a wall, looking at a point (in cells), about a meter away.</summary>
            static void Face(GameController game, int wall, Vector2 cell, float distance)
            {
                Transform frame = game._room.WallFrames[wall];
                Vector3 point = frame.TransformPoint(cell.x * game._cell, cell.y * game._cell, 0f);
                Vector3 stand = point - frame.forward * distance;
                stand.y = 0f;
                game._player.SetPose(stand, 0f, 0f);
                game._player.LookAt(point);
            }

            static void AimHeldAtOwnSpot(GameController game, int wall, Vector2 offset, float height = 0.7f)
            {
                Piece piece = LoosePieceNear(game, wall, new Vector2(0.5f, height), connected: true);
                Hold(game, piece, rotation: 0);
                Face(game, wall, new Vector2(piece.Centroid.X + 0.5f, piece.Centroid.Y + 0.5f) + offset / game._cell, 1.0f);
            }

            /// <summary>
            /// Carries a piece around for a while (so physics steps while it's in the hand), then sticks it on another
            /// wall with a real click, as a player would.
            /// </summary>
            static IEnumerator StickAfterCarrying(GameController game)
            {
                Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 0);
                Face(game, 1, new Vector2(80f, 30f), 1.2f);
                for (int i = 0; i < 30; i++)
                    yield return null;
                Face(game, 3, new Vector2(30f, 35f), 1.0f);
                yield return null;
                yield return null;
                if (!game._preview.CanPlace)
                    throw new InvalidOperationException($"Can't stick it there: {game._preview.Kind}.");
                game.Click();
            }

            /// <summary>
            /// Misplaced stickers on the north wall's free wall above the band and below it; holding one
            /// more, aimed below the band (or, wide, standing back to see the whole wall).
            /// </summary>
            static void OffTheBand(GameController game, bool wide)
            {
                Session session = game._session;
                WallArea area = session.Areas[2];
                var spots = new[]
                {
                    new Int2(130, area.Height + 10), new Int2(165, area.Height + 22), new Int2(205, area.Height + 8),
                    new Int2(128, -20), new Int2(170, -12), new Int2(60, -28) // the last one just above the skirting
                };
                IEnumerator<Piece> loose = TestablePieces(game, 0).Where(p => p.Max.Y - p.Min.Y < 16).GetEnumerator();
                foreach (Int2 spot in spots)
                {
                    loose.MoveNext();
                    Hold(game, loose.Current, rotation: spot.X % 4);
                    bool stuck = session.Place(2, session.CenterMm(spot), 1000);
                    Debug.Log($"[Sticker Game] off-band spot {spot}: {(stuck ? "stuck" : "doesn't fit")}");
                    if (!stuck)
                        session.Release();
                    game.ProcessEvents();
                }
                loose.MoveNext();
                Hold(game, loose.Current, rotation: 0);
                if (wide)
                {
                    game._player.SetPose(new Vector3(2.4f, 0f, 1.2f), 0f, 0f);
                    game._player.LookAt(game._room.CellToWorld(2, new Vector2(150f, 30f)));
                }
                else
                    Face(game, 2, new Vector2(215f, -16f), 1.2f);
            }

            /// <summary>The jungle river and gorilla grove finished: they meet in the north-west corner.</summary>
            static void FinishedCorner(GameController game)
            {
                PlaceConnected(game, p => p.Section == 4 || p.Section == 5);
                Vector3 corner = new Vector3(0f, Room.MuralBottom + 0.6f, game._room.Depth);
                game._player.SetPose(new Vector3(1.6f, 0f, game._room.Depth - 1.6f), 0f, 0f);
                game._player.LookAt(corner);
            }

            /// <summary>Holding a piece close to the east wall, looking up past its top at the ceiling.</summary>
            static void PinnedToTheTop(GameController game)
            {
                Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 0);
                Room room = game._room;
                game._player.SetPose(new Vector3(room.Width - 1.0f, 0f, room.Depth / 2 + 1.2f), 0f, 0f);
                game._player.LookAt(new Vector3(room.Width - 0.12f, Room.Height, room.Depth / 2 + 1.2f));
            }

            /// <summary>Tosses a few pieces onto the floor and looks down at where they settle.</summary>
            static IEnumerator TossOntoTheFloor(GameController game)
            {
                Session session = game._session;
                game._player.SetPose(new Vector3(game._room.Width - 1.0f, 0f, 0.8f), 0f, 0f);
                game._player.LookAt(new Vector3(game._room.Width - 1.0f, 0.6f, 2.2f));
                for (int i = 0; i < 4; i++)
                {
                    Hold(game, session.Pieces.First(p => session.GroupOfPiece(p.Id).State == GroupState.Loose &&
                                                         p.Cells.Length > 60), rotation: i);
                    yield return null;
                    game.Drop();
                    for (int f = 0; f < 6; f++)
                        yield return null;
                }
                for (int f = 0; f < 90; f++)
                    yield return null;
                game._player.LookAt(new Vector3(game._room.Width - 1.0f, 0f, 2.0f));
            }

            /// <summary>Looks at a loose piece on the floor and clicks it, as a player would.</summary>
            static IEnumerator PickUpFromTheFloor(GameController game, bool byFrame = false)
            {
                Session session = game._session;
                Vector3 stand = new Vector3(3.2f, 0f, 1.4f);
                game._player.SetPose(stand, 0f, 0f);
                var candidates = session.Groups.Where(g => g.State == GroupState.Loose &&
                                                           (!byFrame || session.Pieces[g.Pieces[0]].FrameCells.Length > 0))
                    .Select(g => (Group: g, At: game._views.Get(g.Id).Transform.position))
                    .Where(c => c.At.y < 0.05f && (c.At - stand).magnitude > 0.8f)
                    .OrderBy(c => (c.At - stand).magnitude).Select(c => c.Group).ToList();
                Group group = candidates[0];
                game._player.LookAt(game._views.Get(group.Id).Transform.position);
                for (int i = 0; i < 20; i++)
                    yield return null;
                if (byFrame)
                {
                    // The nearest edge piece whose frame is in sight (not under another piece) and in reach.
                    group = candidates.FirstOrDefault(g =>
                    {
                        PieceView framed = game._views.Piece(g.Pieces[0]);
                        // From 1.2 m away, on the side toward the room's middle (open floor).
                        Vector3 at = framed.transform.position;
                        Vector3 middle = new Vector3(game._room.Width / 2f, 0f, game._room.Depth / 2f);
                        Vector3 toward = new Vector3(middle.x - at.x, 0f, middle.z - at.z).normalized;
                        game._player.SetPose(new Vector3(at.x, 0f, at.z) + toward * 1.2f, 0f, 0f);
                        Physics.SyncTransforms();
                        game._player.LookAt(framed.transform.TransformPoint(framed.Art.FrameBoxes.First().center));
                        game.Refresh();
                        return game._target.Kind == TargetKind.Loose && game._target.Group == g.Id &&
                               game._target.DistanceMm <= session.Config.PickupReachMm;
                    }) ?? throw new InvalidOperationException("No edge piece's frame in sight and in reach.");
                    for (int i = 0; i < 5; i++)
                        yield return null;
                }
                game.Refresh();
                if (game._target.Kind != TargetKind.Loose)
                    throw new InvalidOperationException($"Not aiming at a loose piece: {game._target.Kind}.");
                int id = game._target.Group, before = session.GetGroup(id).Rotation;
                float ScreenAngle()
                {
                    Vector3 up = game._player.Camera.transform.InverseTransformDirection(game._views.Get(id).Transform.up);
                    return Mathf.Atan2(-up.x, up.y) * Mathf.Rad2Deg;
                }
                float lay = ScreenAngle();
                if (byFrame)
                    Debug.Log($"[Sticker Game] aiming at the frame of group {id}");
                game.Click();
                if (session.GetGroup(id).State != GroupState.Held)
                    throw new InvalidOperationException($"Clicking group {id} didn't pick it up.");
                for (int i = 0; i < 40; i++)
                    yield return null;
                Debug.Log($"[Sticker Game] picked up group {id}: lay at rotation {before}, art up at {lay:F0}° on " +
                          $"screen; held at rotation {session.GetGroup(id).Rotation}, art up at {ScreenAngle():F0}°");
            }

            static IEnumerator UnderTheTable(GameController game)
            {
                Session session = game._session;
                PropSpot table = game._room.Props.Single(p => p.Model == "table");
                Vector3 c = table.Base;
                float front = c.z - table.Size.z / 2, left = c.x - table.Size.x / 2;
                List<Piece> loose = session.Pieces.Where(p => session.GroupOfPiece(p.Id).State == GroupState.Loose)
                    .OrderByDescending(p => p.Max.X - p.Min.X).Take(2).ToList();
                // A clear floor round the table, so nothing else is in the way.
                foreach (Group g in session.Groups.Where(g => g.State == GroupState.Loose && !loose.Any(p => g.Pieces.Contains(p.Id))))
                {
                    Vector3 at = game._views.Get(g.Id).Transform.position;
                    if (Mathf.Abs(at.x - c.x) < 1.6f && Mathf.Abs(at.z - c.z) < 1.4f)
                        game._views.Get(g.Id).Root.SetActive(false);
                }
                // Stood on its long edge just in front of the table's front left leg, tipping onto it.
                Hold(game, loose[0], rotation: 0);
                int standing = session.Release();
                game._views.Toss(standing, new Vector3(left + 0.25f, 0.22f, front - 0.1f),
                    Quaternion.Euler(20f, 0f, 0f), new Vector3(0f, 0f, 0.3f), Vector3.zero);
                // Dropped from just under the table top: it lands under the table (on the stretcher, or by it).
                Hold(game, loose[1], rotation: 0);
                int sliding = session.Release();
                game._views.Toss(sliding, new Vector3(c.x + 0.2f, 0.5f, c.z - 0.05f), Quaternion.Euler(70f, 0f, 0f),
                    Vector3.zero, Vector3.zero);
                game._player.SetPose(new Vector3(left + 0.6f, 0f, front - 1.6f), 0f, 0f);
                game._player.LookAt(new Vector3(left + 0.5f, 0.2f, c.z));
                for (int i = 0; i < 90; i++)
                    yield return null;
                Debug.Log($"[Sticker Game] by the leg: group {standing} at {game._views.Get(standing).Transform.position}, " +
                          $"under: group {sliding} at {game._views.Get(sliding).Transform.position}");
            }

            static IEnumerable<Piece> TestablePieces(GameController game, int wall) =>
                game._session.Pieces.Where(p => p.HomeWall == wall &&
                                                game._session.GroupOfPiece(p.Id).State == GroupState.Loose);

            static void Blocked(GameController game)
            {
                Session session = game._session;
                Piece target = LoosePieceNear(game, 0, new Vector2(0.4f, 0.7f), connected: true);
                Piece blocker = LoosePieceNear(game, 2, new Vector2(0.5f, 0.5f));
                Hold(game, blocker, rotation: 1);
                // Stuck over part of the target's spot, as near its centre as it fits.
                Int2 aim = target.Cells.OrderBy(c => c.DistanceSquared(target.Centroid + new Int2(3, -2)))
                    .Select(c => session.CenterMm(c) + new Int2(7, -4))
                    .First(a => session.PreviewPlacement(0, a, 1000).Kind == PlacementKind.Misplaced);
                if (!session.Place(0, aim, 1000))
                    throw new InvalidOperationException("The blocker didn't fit.");
                game.ProcessEvents();
                Hold(game, target, rotation: 0);
                Face(game, 0, new Vector2(target.Centroid.X + 0.5f, target.Centroid.Y + 0.5f), 1.1f);
            }

            static void Join(GameController game)
            {
                Session session = game._session;
                Piece a = LoosePieceNear(game, 1, new Vector2(0.2f, 0.75f));
                Piece b = session.Pieces[a.Neighbors.First(n => session.GroupOfPiece(n).State == GroupState.Loose)];
                WallSpec wall = session.Walls[1];
                Hold(game, a, rotation: 0);
                Int2 shift = Spots(wall).Select(spot => spot - a.Centroid).First(s =>
                    s.DistanceSquared(Int2.Zero) > 400 &&
                    session.PreviewPlacement(1, session.CenterMm(a.Centroid + s), 1000).Kind == PlacementKind.Misplaced &&
                    b.Cells.All(c => wall.IsMural(c + s) && session.PieceAt(1, session.CenterMm(c + s)) < 0));
                session.Place(1, session.CenterMm(a.Centroid + shift), 1000);
                game.ProcessEvents();
                Hold(game, b, rotation: 0);
                Hold(game, LoosePieceNear(game, 0, new Vector2(0.5f, 0.5f)), rotation: 2);
                Hold(game, LoosePieceNear(game, 2, new Vector2(0.5f, 0.5f)), rotation: 1);
                session.SelectSlot(0);
                Int2 aim = b.Centroid + shift;
                Face(game, 1, new Vector2(aim.X + 0.5f, aim.Y + 0.5f), 0.9f);
            }

            /// <summary>
            /// Holding a piece whose spot next to a misplaced neighbour is partly covered by another sticker: the ghost
            /// snaps there in red and the sticker in the way glows red.
            /// </summary>
            static void BlockedJoin(GameController game)
            {
                Session session = game._session;
                WallSpec wall = session.Walls[1];
                foreach (Piece a in TestablePieces(game, 1).Where(p => p.Centroid.X > 40 && p.Centroid.X < wall.Width - 40).ToList())
                {
                    Piece b = a.Neighbors.Select(n => session.Pieces[n]).FirstOrDefault(n => session.GroupOfPiece(n.Id).State == GroupState.Loose);
                    if (b == null || session.GroupOfPiece(a.Id).State != GroupState.Loose)
                        continue;
                    Hold(game, a, rotation: 0);
                    Int2 shift = Spots(wall).Select(spot => spot - a.Centroid).FirstOrDefault(sh =>
                        sh.DistanceSquared(Int2.Zero) > 400 &&
                        session.PreviewPlacement(1, session.CenterMm(a.Centroid + sh), 1000).Kind == PlacementKind.Misplaced &&
                        b.Cells.All(c => wall.IsMural(c + sh) && session.PieceAt(1, session.CenterMm(c + sh)) < 0));
                    if (shift == Int2.Zero || !session.Place(1, session.CenterMm(a.Centroid + shift), 1000))
                    {
                        session.Release();
                        game.ProcessEvents();
                        continue;
                    }
                    game.ProcessEvents();
                    // Something turned so it can't join, stuck over part of b's spot.
                    foreach (Piece c in TestablePieces(game, 3).Take(60).ToList())
                    {
                        Hold(game, c, rotation: 1);
                        foreach (Int2 cell in b.Cells.Skip(b.Cells.Length / 2))
                            if (session.Place(1, session.CenterMm(cell + shift) + new Int2(30, 0), 1000))
                            {
                                game.ProcessEvents();
                                Hold(game, b, rotation: 0);
                                Int2 aim = b.Centroid + shift;
                                Face(game, 1, new Vector2(aim.X + 0.5f, aim.Y + 0.5f), 0.9f);
                                return;
                            }
                        session.Release();
                        game.ProcessEvents();
                    }
                }
                throw new InvalidOperationException("No blocked join set up.");
            }

            /// <summary>Misplaced stickers and a misplaced pair on the west wall, seen at a slant so their curl shows.</summary>
            static void Curled(GameController game)
            {
                Session session = game._session;
                WallSpec wall = session.Walls[1];
                Piece a = TestablePieces(game, 1).First(p => p.Neighbors.Any(n => session.GroupOfPiece(n).State == GroupState.Loose));
                Piece b = session.Pieces[a.Neighbors.First(n => session.GroupOfPiece(n).State == GroupState.Loose)];
                Hold(game, a, rotation: 0);
                var at = new Int2(120, 30);
                Int2 shift = at - a.Centroid;
                session.Place(1, session.CenterMm(a.Centroid + shift), 1000);
                game.ProcessEvents();
                Hold(game, b, rotation: 0);
                session.Place(1, session.CenterMm(b.Centroid + shift), 1000);
                game.ProcessEvents();
                var spots = new[] { new Int2(150, 45), new Int2(175, 22), new Int2(95, 48), new Int2(200, 40), new Int2(80, 18) };
                IEnumerator<Piece> loose = TestablePieces(game, 2).Where(p => p.Cells.Length > 25).GetEnumerator();
                foreach (Int2 spot in spots)
                {
                    loose.MoveNext();
                    Hold(game, loose.Current, rotation: spot.X % 4);
                    if (!session.Place(1, session.CenterMm(spot), 1000))
                        session.Release();
                    game.ProcessEvents();
                }
                Transform frame = game._room.WallFrames[1];
                Vector3 look = frame.TransformPoint(150 * game._cell, 35 * game._cell, 0f);
                Vector3 stand = frame.TransformPoint(70 * game._cell, 0f, -0.55f);
                stand.y = 0f;
                game._player.SetPose(stand, 0f, 0f);
                game._player.LookAt(look);
            }

            static void Inspect(GameController game)
            {
                Hold(game, LoosePieceNear(game, 2, new Vector2(0.3f, 0.6f)), rotation: 0);
                game._player.SetPose(new Vector3(2.0f, 0f, 2.5f), -90f, 10f);
                game._scriptedInspect = true;
                game._inspectYaw = 28f;
                game._inspectPitch = -18f;
            }

            /// <summary>Most of the room done: shows correct pieces, a misplaced group and loose leftovers.</summary>
            /// <summary>A misplaced piece on the west wall, seen from far along the wall: the crosshair on its exposed side.</summary>
            static void LookAtSide(GameController game)
            {
                Session session = game._session;
                Piece piece = LoosePieceNear(game, 1, new Vector2(0.5f, 0.5f));
                Hold(game, piece, rotation: 0);
                Int2 spot = Spots(session.Walls[1]).First(c =>
                    session.PreviewPlacement(1, session.CenterMm(c), 1000).Kind == PlacementKind.Misplaced);
                session.Place(1, session.CenterMm(spot), 1000);
                game.ProcessEvents();
                // Its outermost box toward the middle of the wall (in the wall's frame), halfway into its thickness.
                Transform frame = game._room.WallFrames[1];
                PieceView view = game._views.Piece(piece.Id);
                Physics.SyncTransforms();
                Bounds[] boxes = view.Colliders.Select(c =>
                {
                    Vector3 a = frame.InverseTransformPoint(c.bounds.min), b = frame.InverseTransformPoint(c.bounds.max);
                    return new Bounds((a + b) / 2f, new Vector3(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), Mathf.Abs(b.z - a.z)));
                }).ToArray();
                float middle = session.Walls[1].Width * game._cell / 2f;
                bool fromRight = boxes[0].center.x < middle;
                Bounds side = fromRight ? boxes.OrderBy(b => -b.max.x).First() : boxes.OrderBy(b => b.min.x).First();
                var target = new Vector3(fromRight ? side.max.x : side.min.x, side.center.y, PieceArt.Thickness / 2f);
                Vector3 eye = frame.TransformPoint(target.x + (fromRight ? 1f : -1f), target.y, -0.3f);
                game._player.SetPose(new Vector3(eye.x, 0f, eye.z), 0f, 0f);
                game._player.LookAt(frame.TransformPoint(target));
            }

            static void Progress(GameController game)
            {
                Session session = game._session;
                PlaceConnected(game, _ => true, chance: 0.3f, passes: 5);
                // A misplaced pair on the north wall.
                Piece a = session.Pieces.First(p => p.HomeWall == 1 && session.GroupOfPiece(p.Id).State == GroupState.Loose &&
                                                    p.Neighbors.Any(n => session.GroupOfPiece(n).State == GroupState.Loose));
                Piece b = session.Pieces[a.Neighbors.First(n => session.GroupOfPiece(n).State == GroupState.Loose)];
                foreach (Int2 spot in Spots(session.Walls[0]))
                {
                    Hold(game, a, rotation: 1);
                    if (session.Place(0, session.CenterMm(spot) + new Int2(9, 3), 1000))
                    {
                        game.ProcessEvents();
                        Group placed = session.GroupOfPiece(a.Id);
                        Hold(game, b, rotation: 1);
                        session.Place(0, session.PosedCenter(b.Centroid, 1, placed.Offset), 1000);
                        game.ProcessEvents();
                        break;
                    }
                    session.Release();
                    game.ProcessEvents();
                    game._views.LayLoose(a.Id, 2f, 1.5f, 0f, 0f);
                }
                game._player.SetPose(new Vector3(5.6f, 0f, 0.7f), -40f, 0f);
                game._player.LookAt(new Vector3(1.5f, 1.0f, 4.6f));
            }

            static IEnumerable<Int2> Spots(WallSpec wall)
            {
                for (int y = wall.Height - 15; y > 15; y -= 6)
                for (int x = 30; x < wall.Width - 30; x += 6)
                    yield return new Int2(x, y);
            }

            static void Complete(GameController game)
            {
                Session session = game._session;
                // The desert market, on the north wall: watch it sweep into one picture.
                const int section = 6;
                PlaceConnected(game, p => p.Section == section);
                List<Piece> market = session.Pieces.Where(p => p.Section == section).ToList();
                Face(game, 2, new Vector2((market.Min(p => p.Min.X) + market.Max(p => p.Max.X)) / 2f, 30f), 2.3f);
            }

            /// <summary>Finishes a section (frame ~100 shows it), then resets the room (frame ~200: all back as at the start).</summary>
            static IEnumerator ResetAfterPlaying(GameController game)
            {
                Complete(game);
                game.ProcessEvents();
                for (int f = 0; f < 130; f++)
                    yield return null;
                game._resetRequested = true;
            }
        }

        bool _scriptedInspect;
    }
}
