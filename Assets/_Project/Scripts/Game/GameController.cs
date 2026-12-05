using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using StickerGame.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StickerGame.Game
{
    /// <summary>
    /// Builds the room and the stickers, turns input into core actions and renders the results: the held item, the
    /// placement ghost, effects and the HUD. Lives on the "Game" object in Assets/Scenes/Room.unity.
    /// </summary>
    public sealed class GameController : MonoBehaviour
    {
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
        static readonly Vector3 HandPosition = new Vector3(0.3f, -0.3f, 0.72f);
        static readonly Quaternion HandRotation = Quaternion.Euler(12f, -14f, 0f);

        enum TargetKind
        {
            None,
            Wall,
            Loose,
            Surface,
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
        string _prompt = "";
        bool _showHelp = true;
        /// <summary>Playing with a controller: the game runs without locking the mouse.</summary>
        bool _padPlaying;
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
            if (scenario != null)
            {
                _scripted = true;
                Time.captureDeltaTime = 1f / 30f; // screenshot frame numbers map to game time

                Scenarios.Run(scenario, this);
            }
        }

        void OnDestroy() => _controls?.Dispose();

        // ------------------------------------------------------------------ build

        void Build()
        {
            float started = Time.realtimeSinceStartup;
            _config = new GameConfig();
            _cell = _config.CellMm / 1000f;
            Level level = Levels.MuralRoom(art =>
            {
                var cells = Resources.Load<TextAsset>(art + "-cells");
                if (cells == null)
                    throw new InvalidOperationException($"Missing Resources/{art}-cells.bytes.");
                return cells.bytes;
            });
            WallSpec[] walls = level.Walls;
            _murals = walls.Select(w => new MuralArt(w)).ToArray();

            _room = Room.Build(walls, _cell);
            _player = PlayerRig.Create(_room.PlayerStart, _room.PlayerStartYaw);
            string seedArgument = Argument("-seed");
            ulong scatterSeed = seedArgument != null ? ulong.Parse(seedArgument) : (ulong)DateTime.Now.Ticks;
            _session = Session.Create(_config, level, _room.Areas, LevelSeed, scatterSeed,
                _room.ScatterAreas.Select(a => a.WeightCm2).ToArray());
            float loaded = Time.realtimeSinceStartup;

            var art = new PieceArt[_session.Pieces.Count];
            foreach (Piece piece in _session.Pieces)
                art[piece.Id] = PieceArt.Build(piece, _murals[piece.HomeWall], _cell);

            _views = new StickerViews(_session, _room, art, _cell, _player.Controller);
            foreach (Group group in _session.Groups.Where(g => g.State == GroupState.Correct).ToList())
                _views.PoseOnWall(group.Id);
            Scatter();

            _ghost = new Ghost();
            _glow = gameObject.AddComponent<GlowEffects>();
            _sparkles = Sparkles.Create();
            _controls = new Controls();
            _session.DrainEvents();
            Debug.Log($"[Sticker Game] {_session.Pieces.Count} pieces; loaded in {loaded - started:F2} s, " +
                      $"art and views in {Time.realtimeSinceStartup - loaded:F2} s; scatter seed {scatterSeed}.");
        }

        /// <summary>
        /// Lays the loose pieces where the core scattered them, on the furniture or floor below each spot. Pieces that
        /// overlap earlier ones sit a sticker's thickness higher, so piles don't flicker.
        /// </summary>
        void Scatter()
        {
            Physics.SyncTransforms();
            var placed = new List<Vector3>();
            foreach (ScatterSpot spot in _session.Scatter)
            {
                ScatterArea area = _room.ScatterAreas[spot.Surface];
                float x = Mathf.Lerp(area.Min.x, area.Max.x, spot.UPermille / 1000f);
                float z = Mathf.Lerp(area.Min.y, area.Max.y, spot.VPermille / 1000f);
                float y = SurfaceBelow(new Vector3(x, Room.Height - 0.2f, z));
                int below = placed.Count(p => Mathf.Abs(p.y - y) < 0.1f && new Vector2(p.x - x, p.z - z).sqrMagnitude < 0.16f);
                const float layer = 2f * StickerViews.HalfThickness + 0.0002f;
                var position = new Vector3(x, y + StickerViews.HalfThickness + 0.0002f + below * layer, z);
                _views.LayFlat(spot.Group, position, spot.YawDegrees);
                placed.Add(new Vector3(x, y, z));
            }
        }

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

            if (_controls.Help.WasPressedThisFrame())
                _showHelp = !_showHelp;
            if (!_scripted && !UpdateCursor())
            {
                _ghost.Hide();
                UpdateHand();
                return;
            }

            HandleHandKeys();
            bool holding = _session.SelectedSlot >= 0;
            _inspecting = holding && (_scriptedInspect || _controls.Inspect.IsPressed());
            // A free mouse just moving over the page (while playing with a controller) doesn't turn the view.
            bool mouseLocked = Cursor.lockState == CursorLockMode.Locked;
            Vector2 mouse = _scripted || !mouseLocked ? Vector2.zero : _controls.Look.ReadValue<Vector2>();
            Vector2 stick = _scripted ? Vector2.zero : _controls.LookStick.ReadValue<Vector2>();
            stick = StickCurve(stick) * Time.deltaTime;
            if (_inspecting)
            {
                Vector2 tilt = mouse * InspectDegreesPerPixel + stick * InspectStickDegreesPerSecond;
                _inspectYaw = Mathf.Clamp(_inspectYaw - tilt.x, -75f, 75f);
                _inspectPitch = Mathf.Clamp(_inspectPitch + tilt.y, -75f, 75f);
            }
            else if (!_scripted)
            {
                _player.Turn(mouse * LookDegreesPerPixel + stick * StickDegreesPerSecond);
                if (_controls.Crouch.WasPressedThisFrame())
                    _player.ToggleCrouch();
                _player.Move(_controls.Move.ReadValue<Vector2>(), Time.deltaTime);
            }

            Refresh();
            if (!_inspecting && _controls.Click.WasPressedThisFrame())
                Click();
            if (!_inspecting && _controls.Toss.WasPressedThisFrame())
                Toss();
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
                _ghost.Show(_preview, _session.GetGroup(_session.SelectedGroup), _views, _room, _cell);
            else
                _ghost.Hide();
            _prompt = Prompt();
        }

        /// <summary>
        /// Starts play on a click (locking the mouse) or a controller button press; Escape or Start pauses. A mouse click
        /// while playing with a controller locks the mouse too. Returns whether the game is being played.
        /// </summary>
        bool UpdateCursor()
        {
            if (_controls.Release.WasPressedThisFrame())
            {
                Cursor.lockState = CursorLockMode.None;
                _padPlaying = false;
            }
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            if (!locked && _controls.Click.WasPressedThisFrame())
            {
                // The click that starts play doesn't also count as a game click.
                if (_controls.Click.activeControl?.device is Gamepad)
                {
                    if (!_padPlaying)
                    {
                        _padPlaying = true;
                        return false;
                    }
                }
                else
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    _padPlaying = false;
                    return false;
                }
            }
            Cursor.visible = !locked && !_padPlaying;
            return locked || _padPlaying;
        }

        void HandleHandKeys()
        {
            if (_controls.RotateLeft.WasPressedThisFrame())
                _session.Rotate(1);
            if (_controls.RotateRight.WasPressedThisFrame())
                _session.Rotate(-1);
            if (_controls.CyclePrevious.WasPressedThisFrame())
                _session.Cycle(-1);
            if (_controls.CycleNext.WasPressedThisFrame())
                _session.Cycle(1);
            float scroll = _controls.Scroll.ReadValue<float>();
            if (Mathf.Abs(scroll) > 0.01f)
                _session.Cycle(scroll > 0 ? -1 : 1);
            for (int i = 0; i < _controls.Slots.Length; i++)
                if (_controls.Slots[i].WasPressedThisFrame())
                    _session.SelectSlot(i);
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
                    if (group.IsOnWall)
                        return WallTarget(group.Wall, hit.point, hit.normal);
                    if (group.State != GroupState.Loose)
                        continue;
                    Vector3 local = piece.transform.InverseTransformPoint(hit.point);
                    if (!piece.Art.IsOpaqueAt(new Vector2(local.x, local.y)))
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
                    return WallTarget(wall.Wall, hit.point, hit.normal);
                if (hit.collider.TryGetComponent(out PastWallEdge _) && NearestWall(hit.point, out int near, out Vector3 onWall))
                    return WallTarget(near, onWall, -_room.WallFrames[near].forward);
                return new Target
                {
                    Kind = hit.collider.TryGetComponent(out SetDownSurface _) && hit.normal.y > 0.7f
                        ? TargetKind.Surface
                        : TargetKind.Other,
                    Group = -1, Point = hit.point, Normal = hit.normal,
                    DistanceMm = Mathf.RoundToInt(hit.distance * 1000f)
                };
            }
            return new Target { Kind = TargetKind.None, Group = -1 };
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

        Target WallTarget(int wall, Vector3 point, Vector3 normal)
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
                Group = piece >= 0 ? _session.GroupOfPiece(piece).Id : -1
            };
        }

        string Prompt()
        {
            bool holding = _session.SelectedSlot >= 0;
            if (_inspecting)
                return "Move the mouse to tilt it";
            switch (_target.Kind)
            {
                case TargetKind.Wall:
                    if (holding)
                    {
                        switch (_preview.Kind)
                        {
                            case PlacementKind.OutOfReach: return _target.DistanceMm < 3000 ? "Get closer to stick it" : "";
                            case PlacementKind.Correct: return "Click: it fits here!";
                            case PlacementKind.Join: return "Click: snap onto the pieces it belongs with";
                            case PlacementKind.Misplaced: return "Click: stick it here";
                            case PlacementKind.Blocked: return "This is its spot, but a sticker is in the way";
                            case PlacementKind.Invalid: return "Doesn't fit here";
                        }
                    }
                    if (_target.Group >= 0)
                    {
                        Group group = _session.GetGroup(_target.Group);
                        if (group.State == GroupState.Correct)
                            return "";
                        if (_target.DistanceMm > _config.ReachMm)
                            return "";
                        return _session.HandFull ? "Hands full" : "Click: peel it off";
                    }
                    return "";
                case TargetKind.Loose:
                    if (_target.DistanceMm > _config.PickupReachMm)
                        return "";
                    if (!_session.HandFull)
                        return "Click: pick up";
                    return holding ? "Hands full. Click: set it down here" : "";
                case TargetKind.Surface:
                    return holding && _target.DistanceMm <= _config.PickupReachMm ? "Click: set it down" : "";
                default:
                    return "";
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
                        _session.GetGroup(_target.Group).State == GroupState.Misplaced && !_session.HandFull)
                        _session.Peel(_target.Group);
                    return;
                case TargetKind.Loose:
                    if (_target.DistanceMm > _config.PickupReachMm)
                        return;
                    if (!_session.HandFull)
                        _session.PickUp(_target.Group, SeenRotation(_target.Group));
                    else
                        SetDown(_target.Point, _target.Normal);
                    return;
                case TargetKind.Surface:
                    if (_session.SelectedSlot >= 0 && _target.DistanceMm <= _config.PickupReachMm)
                        SetDown(_target.Point, _target.Normal);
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

        void SetDown(Vector3 point, Vector3 normal)
        {
            int group = _session.Release();
            if (group >= 0)
                _views.LayFlat(group, point + normal * (StickerViews.HalfThickness + 0.0002f), _player.Yaw);
        }

        void Toss()
        {
            if (_session.SelectedSlot < 0)
                return;
            GroupView view = _views.Get(_session.SelectedGroup);
            view.Root.SetActive(true);
            Transform eye = _player.Camera.transform;
            int group = _session.Release();
            _views.Toss(group, eye.forward * 2.4f + Vector3.up * 1.2f + _player.Velocity);
        }

        void ProcessEvents()
        {
            foreach (GameEvent e in _session.DrainEvents())
            {
                switch (e.Kind)
                {
                    case GameEventKind.PickedUp:
                    case GameEventKind.Peeled:
                        _views.Hold(e.Group, _player.Hand);
                        break;
                    case GameEventKind.PlacedMisplaced:
                        _views.PoseOnWall(e.Group);
                        break;
                    case GameEventKind.Joined:
                        _views.Merge(e.Group, e.Merged);
                        foreach (PieceView piece in _views.Get(e.Group).Pieces)
                            _glow.Add(piece.Material, 0f, 0.4f, 0.35f);
                        break;
                    case GameEventKind.PlacedCorrect:
                        _views.PoseOnWall(e.Group);
                        foreach (PieceView piece in _views.Get(e.Group).Pieces)
                            _glow.Add(piece.Material, 0f, 0.6f, 0.9f);
                        break;
                    case GameEventKind.SectionCompleted:
                        CelebrateSection(e.Section);
                        Toast($"{_session.Sections[e.Section].Name} is complete!");
                        break;
                    case GameEventKind.AllCompleted:
                        Toast("The whole room is tidy. Well done!");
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
            SectionReveal.Begin(section, _session, _murals, _room, _cell, _sparkles, materials =>
            {
                foreach (Piece piece in _session.Pieces.Where(p => p.Section == section))
                    _views.Piece(piece.Id).Renderer.enabled = false;
                foreach (Material material in materials)
                    _glow.Add(material, 0f, 1.4f, 0.45f);
            });
        }

        void Toast(string text) => _toasts.Add((text, Time.time + 5f));

        /// <summary>Shows the selected held item in the hand (or up close while inspecting); hides the others.</summary>
        void UpdateHand()
        {
            int selected = _session.SelectedGroup;
            bool onWall = _preview.HasPose;
            foreach (int id in _session.Hand)
                _views.Get(id).Root.SetActive(id == selected && !onWall);
            if (selected < 0)
                return;

            Group group = _session.GetGroup(selected);
            float radius = Mathf.Sqrt(group.CellCount) * _cell * 0.6f;
            _inspectBlend = Mathf.MoveTowards(_inspectBlend, _inspecting ? 1f : 0f, Time.deltaTime * 5f);
            if (!_inspecting)
            {
                _inspectYaw = Mathf.MoveTowards(_inspectYaw, 0f, Time.deltaTime * 200f);
                _inspectPitch = Mathf.MoveTowards(_inspectPitch, 0f, Time.deltaTime * 200f);
            }
            Vector3 hand = HandPosition + new Vector3(radius * 0.5f, -radius * 0.4f, radius);
            Vector3 inspect = new Vector3(0f, 0f, Mathf.Max(0.42f, radius * 1.9f));
            float t = Mathf.SmoothStep(0f, 1f, _inspectBlend);
            _player.Hand.localPosition = Vector3.Lerp(hand, inspect, t);
            _player.Hand.localRotation = Quaternion.Slerp(HandRotation, Quaternion.Euler(_inspectPitch, _inspectYaw, 0f), t);

            Transform root = _views.Get(selected).Transform;
            float step = Time.deltaTime * 8f;
            root.localPosition = Vector3.Lerp(root.localPosition, Vector3.zero, step);
            root.localRotation = Quaternion.Slerp(root.localRotation, Quaternion.Euler(0f, 0f, 90f * group.Rotation), step);
            root.localScale = Vector3.one;
        }

        // ------------------------------------------------------------------ HUD

        void OnGUI()
        {
            EnsureStyles();
            if (!_ready)
            {
                GUI.Label(new Rect(0, 0, Screen.width, Screen.height), "Cutting stickers...", _big);
                return;
            }

            float scale = Mathf.Max(1f, Screen.height / 720f);
            DrawCrosshair(scale);
            if (!string.IsNullOrEmpty(_prompt))
                Shadowed(new Rect(0, Screen.height / 2f + 18 * scale, Screen.width, 30 * scale), _prompt, _centered);
            DrawHand(scale);
            DrawProgress(scale);

            float y = 60 * scale;
            foreach ((string text, float until) in _toasts.Where(t => t.Until > Time.time))
            {
                Shadowed(new Rect(0, y, Screen.width, 40 * scale), text, _big);
                y += 44 * scale;
            }
            _toasts.RemoveAll(t => t.Until <= Time.time);

            if (!_scripted && Cursor.lockState != CursorLockMode.Locked && !_padPlaying)
            {
                GUI.color = new Color(0, 0, 0, 0.45f);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
                Shadowed(new Rect(0, Screen.height / 2f - 30 * scale, Screen.width, 40 * scale), "Click to play, or press A on a controller", _big);
            }
        }

        void EnsureStyles()
        {
            if (_label != null)
                return;
            int size = Mathf.Max(13, Screen.height / 48);
            _label = new GUIStyle(GUI.skin.label) { fontSize = size, wordWrap = false };
            _small = new GUIStyle(_label) { fontSize = Mathf.Max(11, size * 4 / 5) };
            _centered = new GUIStyle(_label) { alignment = TextAnchor.UpperCenter };
            _big = new GUIStyle(_label) { fontSize = size * 3 / 2, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }

        static void Shadowed(Rect rect, string text, GUIStyle style)
        {
            Color color = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.7f);
            GUI.Label(new Rect(rect.x + 1, rect.y + 1, rect.width, rect.height), text, style);
            GUI.color = color;
            GUI.Label(rect, text, style);
        }

        void DrawCrosshair(float scale)
        {
            Color color = _preview.Kind == PlacementKind.Correct || _preview.Kind == PlacementKind.Join
                ? new Color(0.4f, 1f, 0.5f)
                : _preview.Kind == PlacementKind.Blocked || _preview.Kind == PlacementKind.Invalid
                    ? new Color(1f, 0.35f, 0.3f)
                    : Color.white;
            float s = 4 * scale;
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.DrawTexture(new Rect(Screen.width / 2f - s / 2 - 1, Screen.height / 2f - s / 2 - 1, s + 2, s + 2), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(Screen.width / 2f - s / 2, Screen.height / 2f - s / 2, s, s), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawHand(float scale)
        {
            int slots = _config.HandCapacity;
            float size = 64 * scale, gap = 8 * scale;
            float x0 = (Screen.width - slots * size - (slots - 1) * gap) / 2f;
            float y = Screen.height - size - 16 * scale;
            for (int i = 0; i < slots; i++)
            {
                var rect = new Rect(x0 + i * (size + gap), y, size, size);
                bool selected = i == _session.SelectedSlot;
                GUI.color = selected ? new Color(1f, 0.9f, 0.4f, 0.9f) : new Color(0f, 0f, 0f, 0.35f);
                GUI.DrawTexture(new Rect(rect.x - 2, rect.y - 2, rect.width + 4, rect.height + 4), Texture2D.whiteTexture);
                GUI.color = new Color(0.15f, 0.15f, 0.17f, 0.75f);
                GUI.DrawTexture(rect, Texture2D.whiteTexture);
                GUI.color = Color.white;
                if (i < _session.Hand.Count)
                {
                    Group group = _session.GetGroup(_session.Hand[i]);
                    PieceArt art = _views.Piece(group.Pieces[0]).Art;
                    Matrix4x4 matrix = GUI.matrix;
                    GUIUtility.RotateAroundPivot(-90f * group.Rotation, rect.center);
                    float aspect = art.QuadSize.x / art.QuadSize.y;
                    Rect inner = aspect >= 1
                        ? new Rect(rect.x + 4, rect.center.y - (size - 8) / aspect / 2, size - 8, (size - 8) / aspect)
                        : new Rect(rect.center.x - (size - 8) * aspect / 2, rect.y + 4, (size - 8) * aspect, size - 8);
                    GUI.DrawTexture(inner, art.Texture, ScaleMode.ScaleToFit, true);
                    GUI.matrix = matrix;
                    if (group.Pieces.Count > 1)
                        Shadowed(new Rect(rect.x + 4, rect.y + 2, size, 20 * scale), $"×{group.Pieces.Count}", _small);
                }
                Shadowed(new Rect(rect.x + 4, rect.yMax - 18 * scale, size, 18 * scale), (i + 1).ToString(), _small);
            }
        }

        void DrawProgress(float scale)
        {
            float y = 10 * scale;
            for (int s = 0; s < _session.Sections.Count; s++)
            {
                Section section = _session.Sections[s];
                string done = _session.IsSectionComplete(s) ? "  done!" : "";
                Shadowed(new Rect(12 * scale, y, 520 * scale, 20 * scale),
                    $"{section.Name} ({section.Texture.ToString().ToLowerInvariant()}): {_session.CorrectCount(s)} / {_session.SectionPieceCount(s)}{done}",
                    _small);
                y += 20 * scale;
            }
            if (_showHelp)
            {
                y += 8 * scale;
                string[] lines = _padPlaying
                    ? new[]
                    {
                        "Left stick move, right stick look",
                        "A or right trigger: pick up / stick / set down / peel",
                        "LB / RB: rotate the held sticker",
                        "D-pad left / right: switch held sticker",
                        "Hold left trigger: inspect (right stick to tilt)",
                        "B or right stick click: crouch / stand up",
                        "X: toss, Back: hide help, Start: pause"
                    }
                    : new[]
                    {
                        "WASD move, mouse look",
                        "Click: pick up / stick / set down / peel",
                        "Q / E: rotate the held sticker",
                        "Z / X, scroll, 1-5: switch held sticker",
                        "Hold right mouse: inspect (move mouse to tilt)",
                        "C: crouch / stand up",
                        "G: toss, H: hide help, Esc: free the mouse"
                    };
                foreach (string line in lines)
                {
                    Shadowed(new Rect(12 * scale, y, 520 * scale, 20 * scale), line, _small);
                    y += 19 * scale;
                }
            }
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
                        game._player.SetPose(new Vector3(3.2f, 0f, 1.6f), 10f, 25f);
                        break;
                    case "progress":
                        Progress(game);
                        break;
                    case "complete":
                        Complete(game);
                        break;
                    case "stick":
                        game.StartCoroutine(StickAfterCarrying(game));
                        break;
                    case "bed":
                        OverTheBed(game);
                        break;
                    case "low":
                        CrouchedAtTheBottom(game);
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
                    case "corner":
                        FinishedCorner(game);
                        break;
                    case "pinned":
                        PinnedToTheTop(game);
                        break;
                    case "toss":
                        game.StartCoroutine(TossOntoTheFloor(game));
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

            static void AimHeldAtOwnSpot(GameController game, int wall, Vector2 offset)
            {
                Piece piece = LoosePieceNear(game, wall, new Vector2(0.5f, 0.7f), connected: true);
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

            /// <summary>Standing at the bed's edge, holding a piece whose spot is just above the bed.</summary>
            static void OverTheBed(GameController game)
            {
                Session session = game._session;
                Piece piece = TestablePieces(game, 2)
                    .Where(p => p.Centroid.X > 30 && p.Centroid.X < 90 && Connected(game, p))
                    .OrderBy(p => p.Centroid.Y).First();
                Hold(game, piece, rotation: 0);
                Face(game, 2, new Vector2(piece.Centroid.X + 0.5f, piece.Centroid.Y + 0.5f), 1.3f);
            }

            /// <summary>Crouched in front of a wall, holding a piece from its bottom row.</summary>
            static void CrouchedAtTheBottom(GameController game)
            {
                Piece piece = TestablePieces(game, 3).Where(p => Connected(game, p)).OrderBy(p => p.Centroid.Y).First();
                Hold(game, piece, rotation: 0);
                game._player.ToggleCrouch();
                game._player.Move(Vector2.zero, 1f); // finishes lowering the eyes
                Face(game, 3, new Vector2(piece.Centroid.X + 0.5f, piece.Centroid.Y + 0.5f), 1.0f);
            }

            /// <summary>
            /// Misplaced stickers on the north wall's free wall above the band and beside the bed below it; holding one
            /// more, aimed below the band (or, wide, standing back to see the whole wall).
            /// </summary>
            static void OffTheBand(GameController game, bool wide)
            {
                Session session = game._session;
                WallArea area = session.Areas[2];
                var spots = new[]
                {
                    new Int2(130, area.Height + 10), new Int2(165, area.Height + 22), new Int2(205, area.Height + 8),
                    new Int2(128, -20), new Int2(170, -12), new Int2(60, -28) // the last one is over the bed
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
                    game.Toss();
                    for (int f = 0; f < 6; f++)
                        yield return null;
                }
                for (int f = 0; f < 90; f++)
                    yield return null;
                game._player.LookAt(new Vector3(game._room.Width - 1.0f, 0f, 2.0f));
            }

            /// <summary>Looks at a loose piece on the floor and clicks it, as a player would.</summary>
            static IEnumerator PickUpFromTheFloor(GameController game)
            {
                Session session = game._session;
                Vector3 stand = new Vector3(3.2f, 0f, 1.4f);
                Group group = session.Groups.Where(g => g.State == GroupState.Loose)
                    .Select(g => (Group: g, At: game._views.Get(g.Id).Transform.position))
                    .Where(c => c.At.y < 0.05f && (c.At - stand).magnitude > 0.8f)
                    .OrderBy(c => (c.At - stand).magnitude).First().Group;
                game._player.SetPose(stand, 0f, 0f);
                game._player.LookAt(game._views.Get(group.Id).Transform.position);
                for (int i = 0; i < 20; i++)
                    yield return null;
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
                game.Click();
                for (int i = 0; i < 40; i++)
                    yield return null;
                Debug.Log($"[Sticker Game] picked up group {id}: lay at rotation {before}, art up at {lay:F0}° on " +
                          $"screen; held at rotation {session.GetGroup(id).Rotation}, art up at {ScreenAngle():F0}°");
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
                Int2 aim = session.CenterMm(new Int2(target.Centroid.X + 3, target.Centroid.Y - 2)) + new Int2(7, -4);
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

            static void Inspect(GameController game)
            {
                Hold(game, LoosePieceNear(game, 2, new Vector2(0.3f, 0.6f)), rotation: 0);
                game._player.SetPose(new Vector3(2.0f, 0f, 2.5f), -90f, 10f);
                game._scriptedInspect = true;
                game._inspectYaw = 28f;
                game._inspectPitch = -18f;
            }

            /// <summary>Most of the room done: shows correct pieces, a misplaced group and loose leftovers.</summary>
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
                    game._views.LayFlat(a.Id, new Vector3(2f, 0.01f, 1.5f), 0f);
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
        }

        bool _scriptedInspect;
    }
}
