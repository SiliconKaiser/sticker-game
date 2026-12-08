using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace StickerGame.Game
{
    /// <summary>
    /// The pause menu: Resume, Settings (Graphics, Audio, Controls: both devices' settings and one list of the
    /// bindings for both) and Reset (after a confirmation). Drawn with IMGUI like the rest of the HUD. Works with the mouse (hover, click, drag
    /// sliders), the keyboard (arrows, Enter, Esc) and a controller (d-pad or left stick, A, B, LB/RB for tabs, Start
    /// to resume; P or Esc open it from the keyboard). Settings apply as they change and are saved when the page is left.
    /// </summary>
    public sealed class PauseMenu
    {
        public enum Page
        {
            Main,
            ConfirmReset,
            Settings
        }

        public enum Tab
        {
            Graphics,
            Audio,
            Controls
        }

        enum Kind
        {
            Button,
            Slider,
            Toggle,
            Tabs,
            /// <summary>Not focusable: the list of bindings.</summary>
            Table
        }

        sealed class Item
        {
            public Kind Kind;
            public string Label;
            public bool Danger;
            /// <summary>Button: pressed (true if from a controller).</summary>
            public Action<bool> Press;
            public Func<float> Get;
            public Action<float> Set;
            public float Min, Max, Step;
            public Func<float, string> Show;
            public Func<bool> GetOn;
            public Action<bool> SetOn;
            public string[] Options;
            public Func<int> GetIndex;
            public Action<int> SetIndex;
            public (string Action, string[][] Keyboard, string[][] Pad)[] Rows;
        }

        const float NavigateFirstRepeat = 0.4f;
        const float NavigateRepeat = 0.11f;
        static readonly Color Accent = new Color(1f, 0.8f, 0.38f);
        static readonly Color DangerColor = new Color(1f, 0.45f, 0.38f);
        static readonly Color DarkText = new Color(0.12f, 0.1f, 0.08f);

        readonly Controls _controls;
        readonly Settings _settings;
        readonly Action<bool> _resume;
        readonly Action _reset;
        readonly Action _apply;
        readonly Action<string, float> _sound;

        public bool IsOpen { get; private set; }
        public Page CurrentPage { get; private set; }
        public Tab CurrentTab { get; private set; }

        int _focus;
        Vector2Int _heldDirection;
        float _repeatAt;
        int _dragging = -1;
        Vector2 _lastMouse;
        float _scale = 1f;
        Rect[] _rects = Array.Empty<Rect>();
        GUIStyle _title, _label, _centered, _value, _cell, _message;
        int _styleSize;

        /// <param name="resume">Closes the menu and goes back to the game (true: with a controller).</param>
        /// <param name="reset">Puts every piece back where it started.</param>
        /// <param name="apply">Applies the settings (field of view, volumes) after a change.</param>
        /// <param name="sound">Plays a sound effect (name, volume).</param>
        /// <remarks>Every menu action (moving the focus, pressing, switching, toggling) makes the same soft click.</remarks>
        public PauseMenu(Controls controls, Settings settings, Action<bool> resume, Action reset, Action apply,
            Action<string, float> sound)
        {
            _controls = controls;
            _settings = settings;
            _resume = resume;
            _reset = reset;
            _apply = apply;
            _sound = sound;
        }

        public void Open(Page page = Page.Main)
        {
            IsOpen = true;
            Go(page);
        }

        public void Close()
        {
            if (CurrentPage == Page.Settings)
                _settings.Save();
            IsOpen = false;
            _dragging = -1;
        }

        /// <summary>For screenshots: shows a settings tab.</summary>
        public void ShowTab(Tab tab)
        {
            Open(Page.Settings);
            CurrentTab = tab;
        }

        void Go(Page page)
        {
            if (CurrentPage == Page.Settings && page != Page.Settings)
                _settings.Save();
            CurrentPage = page;
            _focus = 0; // on the reset page that's Cancel
            _dragging = -1;
        }

        void Click() => _sound("cycle", 0.4f);

        // ------------------------------------------------------------------ items

        List<Item> Items() => Items(CurrentTab);

        List<Item> Items(Tab tab)
        {
            var items = new List<Item>();
            switch (CurrentPage)
            {
                case Page.Main:
                    items.Add(Button("Resume", pad => _resume(pad)));
                    items.Add(Button("Settings", _ => Go(Page.Settings)));
                    items.Add(Button("Reset", _ => Go(Page.ConfirmReset)));
                    break;
                case Page.ConfirmReset:
                    items.Add(Button("Cancel", _ => Go(Page.Main)));
                    items.Add(new Item
                    {
                        Kind = Kind.Button, Label = "Reset", Danger = true, Press = _ =>
                        {
                            _reset();
                            Go(Page.Main);
                        }
                    });
                    break;
                case Page.Settings:
                    items.Add(new Item
                    {
                        Kind = Kind.Tabs, Options = new[] { "Graphics", "Audio", "Controls" },
                        GetIndex = () => (int)CurrentTab, SetIndex = i => CurrentTab = (Tab)i
                    });
                    switch (tab)
                    {
                        case Tab.Graphics:
                            items.Add(Slider("Field of view", Settings.MinFieldOfView, Settings.MaxFieldOfView, 1f,
                                () => _settings.FieldOfView, v => _settings.FieldOfView = v, v => $"{v:F0}°"));
#if UNITY_EDITOR || !UNITY_WEBGL || WEB_FULLSCREEN_TOGGLE
                            // Not a saved setting: it's the window's (or the browser's) state, which Esc also leaves. Web
                            // builds leave it out unless built with it (build-webgl.sh --fullscreen-toggle): on itch.io the
                            // page's own full-screen button can't be seen from here, and the two together break the view.
                            items.Add(Toggle("Full screen", () => Screen.fullScreen, on => Screen.fullScreen = on));
#endif
                            break;
                        case Tab.Audio:
                            items.Add(Slider("Music", 0f, 1f, 0.05f, () => _settings.MusicVolume,
                                v => _settings.MusicVolume = v, Percent));
                            items.Add(Slider("Sound effects", 0f, 1f, 0.05f, () => _settings.EffectsVolume,
                                v => _settings.EffectsVolume = v, Percent));
                            break;
                        case Tab.Controls:
                            items.Add(Slider("Mouse sensitivity", Settings.MinSensitivity, Settings.MaxSensitivity, 0.05f,
                                () => _settings.MouseSensitivity, v => _settings.MouseSensitivity = v, Times));
                            items.Add(Toggle("Invert Y (mouse)", () => _settings.MouseInvertY, on => _settings.MouseInvertY = on));
                            items.Add(Slider("Controller sensitivity", Settings.MinSensitivity, Settings.MaxSensitivity, 0.05f,
                                () => _settings.PadSensitivity, v => _settings.PadSensitivity = v, Times));
                            items.Add(Toggle("Invert Y (controller)", () => _settings.PadInvertY, on => _settings.PadInvertY = on));
                            items.Add(new Item { Kind = Kind.Table, Rows = Controls.Map });
                            break;
                    }
                    items.Add(Button("Back", _ => Go(Page.Main)));
                    break;
            }
            return items;
        }

        static string Percent(float v) => $"{Mathf.RoundToInt(v * 100f)}%";
        static string Times(float v) => $"{v:F2}×";

        static Item Button(string label, Action<bool> press) => new Item { Kind = Kind.Button, Label = label, Press = press };

        Item Slider(string label, float min, float max, float step, Func<float> get, Action<float> set, Func<float, string> show) =>
            new Item
            {
                Kind = Kind.Slider, Label = label, Min = min, Max = max, Step = step, Get = get, Show = show,
                Set = v =>
                {
                    set(Mathf.Clamp(Mathf.Round(v / step) * step, min, max));
                    _apply();
                }
            };

        Item Toggle(string label, Func<bool> get, Action<bool> set) =>
            new Item
            {
                Kind = Kind.Toggle, Label = label, GetOn = get, SetOn = on =>
                {
                    set(on);
                    _apply();
                }
            };

        static bool Focusable(Item item) => item.Kind != Kind.Table;

        // ------------------------------------------------------------------ keyboard and controller

        /// <summary>Reads the keyboard and controller (call every frame while open; not in the frame it opened).</summary>
        public void Update()
        {
            if (!IsOpen)
                return;
            List<Item> items = Items();
            _focus = Mathf.Clamp(_focus, 0, items.Count - 1);

            if (_controls.Pause.WasPressedThisFrame() && _controls.Pause.activeControl?.device is Gamepad)
            {
                _resume(true); // Start resumes from any page
                return;
            }
            if (_controls.Cancel.WasPressedThisFrame())
            {
                if (CurrentPage != Page.Main)
                {
                    Click();
                    Go(Page.Main);
                }
                // The web player can only capture the mouse on a click, so Esc doesn't resume there.
                else if (_controls.Cancel.activeControl?.device is Gamepad || Application.platform != RuntimePlatform.WebGLPlayer)
                    _resume(_controls.Cancel.activeControl?.device is Gamepad);
                return;
            }
            if (CurrentPage == Page.Settings)
            {
                int tabs = Enum.GetValues(typeof(Tab)).Length;
                if (_controls.TabPrevious.WasPressedThisFrame() || _controls.TabNext.WasPressedThisFrame())
                {
                    int by = _controls.TabNext.WasPressedThisFrame() ? 1 : -1;
                    CurrentTab = (Tab)(((int)CurrentTab + by + tabs) % tabs);
                    _focus = 0;
                    Click();
                    return;
                }
            }

            Item focused = items[_focus];
            if (_controls.Submit.WasPressedThisFrame())
            {
                Activate(focused, _controls.Submit.activeControl?.device is Gamepad);
                return;
            }

            Vector2 stick = _controls.Navigate.ReadValue<Vector2>();
            var direction = new Vector2Int(stick.x > 0.5f ? 1 : stick.x < -0.5f ? -1 : 0, stick.y > 0.5f ? 1 : stick.y < -0.5f ? -1 : 0);
            if (direction.y != 0)
                direction.x = 0;
            float now = Time.unscaledTime;
            bool step = direction != Vector2Int.zero &&
                        (direction != _heldDirection || now >= _repeatAt);
            if (direction != _heldDirection)
                _repeatAt = now + NavigateFirstRepeat;
            else if (step)
                _repeatAt = now + NavigateRepeat;
            _heldDirection = direction;
            if (!step)
                return;

            if (direction.y != 0)
            {
                int next = _focus;
                do
                    next = (next - direction.y + items.Count) % items.Count;
                while (!Focusable(items[next]));
                _focus = next;
                Click();
                return;
            }
            switch (focused.Kind)
            {
                case Kind.Slider:
                    float before = focused.Get();
                    focused.Set(before + direction.x * focused.Step);
                    if (!Mathf.Approximately(before, focused.Get()))
                    {
                        if (focused.Label == "Sound effects")
                            _sound("stick", 0.4f); // hear the new level
                        else
                            Click();
                    }
                    break;
                case Kind.Toggle:
                    focused.SetOn(direction.x > 0);
                    Click();
                    break;
                case Kind.Tabs:
                    int index = Mathf.Clamp(focused.GetIndex() + direction.x, 0, focused.Options.Length - 1);
                    if (index != focused.GetIndex())
                    {
                        focused.SetIndex(index);
                        Click();
                    }
                    break;
            }
        }

        void Activate(Item item, bool pad)
        {
            switch (item.Kind)
            {
                case Kind.Button:
                    Click();
                    item.Press(pad);
                    break;
                case Kind.Toggle:
                    item.SetOn(!item.GetOn());
                    Click();
                    break;
                case Kind.Tabs:
                    item.SetIndex((item.GetIndex() + 1) % item.Options.Length);
                    Click();
                    break;
            }
        }

        // ------------------------------------------------------------------ drawing and the mouse

        public void Draw(float scale)
        {
            if (!IsOpen)
                return;
            _scale = scale;
            EnsureStyles();
            List<Item> items = Items();
            _focus = Mathf.Clamp(_focus, 0, items.Count - 1);
            Layout(items, out Rect panel, out Rect title, out Rect message);
            HandleMouse(items);

            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            Box(panel, new Color(0.1f, 0.11f, 0.14f, 0.95f), 16f * scale);
            GUI.Label(title, CurrentPage switch
            {
                Page.Main => "Paused",
                Page.ConfirmReset => "Reset the room?",
                _ => "Settings"
            }, _title);
            if (CurrentPage == Page.ConfirmReset)
                GUI.Label(message, "Every sticker goes back to where it lay at the start, and all placed pieces come off " +
                                   "the wall. This can't be undone.", _message);
            for (int i = 0; i < items.Count; i++)
                DrawItem(items[i], _rects[i], i == _focus);
        }

        const float RowHeight = 38f, RowGap = 6f, TableLine = 28f, ButtonWidth = 300f;

        /// <summary>
        /// Places the panel and its items. The settings panel is as tall as its tallest tab whichever tab shows, with
        /// Back at its bottom, so switching tabs doesn't resize it. Buttons are narrower than the rows and centred.
        /// </summary>
        void Layout(List<Item> items, out Rect panel, out Rect title, out Rect message)
        {
            float s = _scale;
            float width = Mathf.Min((CurrentPage == Page.Settings ? 700f : 440f) * s, Screen.width * 0.92f);
            float gap = RowGap * s, pad = 24f * s;
            float titleHeight = 56f * s;
            float messageHeight = CurrentPage == Page.ConfirmReset ? 96f * s : 0f;
            float content = ContentHeight(items);
            if (CurrentPage == Page.Settings)
                foreach (Tab tab in (Tab[])Enum.GetValues(typeof(Tab)))
                    content = Mathf.Max(content, ContentHeight(Items(tab)));
            float height = pad * 0.6f + titleHeight + messageHeight + content + pad;
            panel = new Rect((Screen.width - width) / 2f, Mathf.Max(8f * s, (Screen.height - height) / 2f), width, height);
            title = new Rect(panel.x, panel.y + pad * 0.6f, width, titleHeight);
            message = new Rect(panel.x + pad, title.yMax, width - 2f * pad, messageHeight);
            float y = message.yMax;
            if (_rects.Length != items.Count)
                _rects = new Rect[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                float h = Height(items[i], RowHeight * s);
                bool last = i == items.Count - 1;
                if (CurrentPage == Page.Settings && last)
                    y = panel.yMax - pad - h; // Back stays at the bottom
                float w = items[i].Kind == Kind.Button ? Mathf.Min(ButtonWidth * s, width - 2f * pad) : width - 2f * pad;
                _rects[i] = new Rect(panel.center.x - w / 2f, y, w, h);
                y += h + gap;
            }
        }

        float ContentHeight(List<Item> items)
        {
            float total = 0f;
            foreach (Item item in items)
                total += Height(item, RowHeight * _scale) + RowGap * _scale;
            return total - RowGap * _scale;
        }

        float Height(Item item, float row) =>
            item.Kind == Kind.Table ? (item.Rows.Length + 1) * TableLine * _scale + 8f * _scale : row; // + the header

        void HandleMouse(List<Item> items)
        {
            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            bool moved = (mouse - _lastMouse).sqrMagnitude > 1f;
            if (e.type == EventType.Repaint)
            {
                if (moved && _dragging < 0)
                    for (int i = 0; i < items.Count; i++)
                        if (Focusable(items[i]) && _rects[i].Contains(mouse))
                            _focus = i;
                _lastMouse = mouse;
                return;
            }
            if (e.type == EventType.MouseDown && e.button == 0)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (!Focusable(items[i]) || !_rects[i].Contains(mouse))
                        continue;
                    _focus = i;
                    Item item = items[i];
                    switch (item.Kind)
                    {
                        case Kind.Slider:
                            _dragging = i;
                            SlideTo(item, _rects[i], mouse.x);
                            break;
                        case Kind.Tabs:
                            int index = Mathf.Clamp((int)((mouse.x - _rects[i].x) / (_rects[i].width / item.Options.Length)),
                                0, item.Options.Length - 1);
                            if (index != item.GetIndex())
                            {
                                item.SetIndex(index);
                                Click();
                            }
                            break;
                        default:
                            Activate(item, false);
                            break;
                    }
                    e.Use();
                    return;
                }
            }
            else if (e.type == EventType.MouseDrag && _dragging >= 0 && _dragging < items.Count)
            {
                SlideTo(items[_dragging], _rects[_dragging], mouse.x);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _dragging >= 0)
            {
                if (_dragging < items.Count && items[_dragging].Label == "Sound effects")
                    _sound("stick", 0.8f); // hear the new level
                _dragging = -1;
                e.Use();
            }
        }

        Rect Track(Rect row) => new Rect(row.x + row.width * 0.46f, row.center.y - 4f * _scale, row.width * 0.38f, 8f * _scale);

        void SlideTo(Item item, Rect row, float x)
        {
            Rect track = Track(row);
            item.Set(Mathf.Lerp(item.Min, item.Max, Mathf.InverseLerp(track.x, track.xMax, x)));
        }

        void DrawItem(Item item, Rect rect, bool focused)
        {
            float s = _scale, radius = 10f * s;
            switch (item.Kind)
            {
                case Kind.Button:
                {
                    Color fill = focused ? item.Danger ? DangerColor : Accent : new Color(1f, 1f, 1f, 0.08f);
                    Box(rect, fill, radius);
                    Text(rect, item.Label, _centered,
                        focused ? DarkText : item.Danger ? DangerColor : Color.white);
                    break;
                }
                case Kind.Slider:
                {
                    Row(rect, focused, radius);
                    Text(Inset(rect), item.Label, _label, Color.white);
                    Rect track = Track(rect);
                    float t = Mathf.InverseLerp(item.Min, item.Max, item.Get());
                    Box(track, new Color(1f, 1f, 1f, 0.16f), track.height / 2f);
                    Box(new Rect(track.x, track.y, Mathf.Max(track.height, track.width * t), track.height), Accent, track.height / 2f);
                    float knob = 20f * s;
                    Box(new Rect(track.x + track.width * t - knob / 2f, track.center.y - knob / 2f, knob, knob),
                        focused ? Color.white : new Color(0.92f, 0.9f, 0.86f), knob / 2f);
                    Text(new Rect(track.xMax + 8f * s, rect.y, rect.xMax - track.xMax - 18f * s, rect.height),
                        item.Show(item.Get()), _value, Color.white);
                    break;
                }
                case Kind.Toggle:
                {
                    Row(rect, focused, radius);
                    Text(Inset(rect), item.Label, _label, Color.white);
                    bool on = item.GetOn();
                    float h = 24f * s, w = 46f * s;
                    var pill = new Rect(rect.xMax - w - 14f * s, rect.center.y - h / 2f, w, h);
                    Box(pill, on ? Accent : new Color(1f, 1f, 1f, 0.2f), h / 2f);
                    float knob = h - 6f * s;
                    Box(new Rect(on ? pill.xMax - knob - 3f * s : pill.x + 3f * s, pill.y + 3f * s, knob, knob), Color.white, knob / 2f);
                    Text(new Rect(pill.x - 60f * s, rect.y, 50f * s, rect.height), on ? "On" : "Off", _value,
                        new Color(1f, 1f, 1f, 0.7f));
                    break;
                }
                case Kind.Tabs:
                {
                    Box(rect, new Color(1f, 1f, 1f, focused ? 0.1f : 0.06f), radius);
                    float segment = rect.width / item.Options.Length;
                    for (int i = 0; i < item.Options.Length; i++)
                    {
                        var r = new Rect(rect.x + i * segment + 4f * s, rect.y + 4f * s, segment - 8f * s, rect.height - 8f * s);
                        bool selected = i == item.GetIndex();
                        if (selected)
                            Box(r, focused ? Accent : new Color(1f, 1f, 1f, 0.85f), radius * 0.7f);
                        Text(r, item.Options[i], _centered,
                            selected ? DarkText : new Color(1f, 1f, 1f, 0.75f));
                    }
                    break;
                }
                case Kind.Table:
                {
                    // Three columns: the action, then mouse and keyboard, then controller, under a header line.
                    float line = TableLine * s;
                    float keyboardAt = rect.width * 0.27f, padAt = rect.width * 0.70f;
                    var header = new Rect(rect.x, rect.y + 4f * s, rect.width, line);
                    var faint = new Color(1f, 1f, 1f, 0.5f);
                    Text(new Rect(header.x + keyboardAt, header.y, padAt - keyboardAt, line), "Mouse and keyboard", _cell, faint);
                    Text(new Rect(header.x + padAt, header.y, rect.width - padAt, line), "Controller", _cell, faint);
                    for (int i = 0; i < item.Rows.Length; i++)
                    {
                        var r = new Rect(rect.x, header.yMax + i * line, rect.width, line);
                        if (i % 2 == 0)
                            Box(r, new Color(1f, 1f, 1f, 0.04f), 6f * s);
                        (string action, string[][] keyboard, string[][] pad) = item.Rows[i];
                        Text(new Rect(r.x + 12f * s, r.y, keyboardAt - 16f * s, r.height), action, _cell, new Color(1f, 1f, 1f, 0.72f));
                        // The bindings as icons, alternatives split by a faint slash.
                        Prompts.Draw(new Rect(r.x + keyboardAt, r.y, padAt - keyboardAt - 8f * s, r.height),
                            Prompts.Join(keyboard, "  /  "), _cell, line * 1.25f, centred: false, shadow: false);
                        Prompts.Draw(new Rect(r.x + padAt, r.y, rect.width - padAt - 12f * s, r.height),
                            Prompts.Join(pad, "  /  "), _cell, line * 1.25f, centred: false, shadow: false);
                    }
                    break;
                }
            }
        }

        Rect Inset(Rect rect) => new Rect(rect.x + 16f * _scale, rect.y, rect.width * 0.44f, rect.height);

        void Row(Rect rect, bool focused, float radius)
        {
            // Focus (for the keyboard and controller) only lifts the row a little; only buttons light up fully.
            Box(rect, new Color(1f, 1f, 1f, focused ? 0.1f : 0.05f), radius);
        }

        static void Box(Rect rect, Color color, float radius, float border = 0f) =>
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, border, radius);

        static void Text(Rect rect, string text, GUIStyle style, Color color)
        {
            Color before = GUI.contentColor;
            GUI.contentColor = color;
            GUI.Label(rect, text, style);
            GUI.contentColor = before;
        }

        void EnsureStyles()
        {
            int size = Mathf.RoundToInt(17f * _scale);
            if (_title != null && size == _styleSize)
                return;
            _styleSize = size;
            var baseStyle = new GUIStyle(GUI.skin.label) { fontSize = size, wordWrap = false, clipping = TextClipping.Clip };
            baseStyle.normal.textColor = Color.white;
            _label = Fonts.Use(new GUIStyle(baseStyle) { alignment = TextAnchor.MiddleLeft });
            _centered = Fonts.Use(new GUIStyle(baseStyle) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold });
            _value = Fonts.Use(new GUIStyle(baseStyle) { alignment = TextAnchor.MiddleRight });
            _title = Fonts.Use(new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(size * 1.6f), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter });
            _cell = Fonts.Use(new GUIStyle(baseStyle) { fontSize = Mathf.RoundToInt(size * 0.88f), alignment = TextAnchor.MiddleLeft });
            _message = Fonts.Use(new GUIStyle(baseStyle) { wordWrap = true, alignment = TextAnchor.MiddleCenter });
            _message.normal.textColor = new Color(1f, 1f, 1f, 0.8f);
        }
    }
}
