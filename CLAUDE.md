# Agent instructions

"Quiet Restoration" is the game's name (shown on the title screen; `GameController.Title`). "Sticker Game"
was the working title and is still the project's, the code's and the build's name. The title font is Italianno
(`Resources/Fonts`, SIL Open Font License alongside); every other in-game text is in Noto Serif (`Fonts`, same folder and
license), except the build label. Input icons in hints and the controls list are Kenney's Input Prompts (CC0,
`Resources/Prompts`, the "Double" 128 px set: keyboard and mouse, Xbox), drawn by `Prompts`. The itch.io cover is `promo/itch-cover.png`, made by
`python3 tools/promo/cover.py`; the mouse cursor is `Resources/Cursors/cursor.bytes` (a PNG), made by
`python3 tools/promo/cursor.py`. Web builds use the `Assets/WebGLTemplates/Fill` page: just the game, filling its frame, under a loading screen (title and
a thin progress bar) until the game calls `LoadingDone` (`Plugins/WebGL/Loading.jslib`) after its
first frame; its title font is cut down by `tools/web/loading_fonts.sh`. There is no Unity splash screen.

## Project stage: greenfield, early development

This project is unreleased and has no users to protect. Treat it as greenfield:

- **No legacy support.** When something is replaced, delete the old path — don't keep it behind a
  flag, a fallback branch, or a `// kept for compatibility` comment. No deprecation shims, no
  migration code for old save files or old asset formats, no back-compat overloads. If a rename or
  restructure touches many call sites, change them all rather than aliasing the old name.
- **Fail loudly.** Prefer a thrown exception or an assert over a silently swallowed error, a
  `catch` that logs at info level, or a default value that papers over missing data. Null/missing
  references, unexpected states and failed lookups should be noisy — a loud crash in the Editor is
  cheaper right now than a subtle wrong behaviour that hides for weeks. Don't add defensive
  `if (x == null) return;` guards unless null is a genuinely valid state.

## Design docs

Design docs live in `notes/` (see `notes/README.md`). When a design doc is the source of truth for rules and numbers,
follow it; add rule questions it doesn't answer to its "Decisions to confirm" list instead of guessing silently.
`notes/scrap/` is personal scratch space and is not tracked by git.

## Architecture rules

The project starts with no game code. When the first gameplay code is written, set it up this way (and record the
names here):

- **Simulation core** (`Assets/_Project/Scripts/Core`, its own assembly definition with `noEngineReferences`) is plain
  C#. All game rules live here. Never add `UnityEngine` usage to it.
- **Unity layer** (`Assets/_Project/Scripts/Game`, an assembly that references the core) only reads input, turns it
  into core actions and renders state and events. It must never change game state directly or decide rules.
- **Determinism:** the core gets randomness only from its own seeded generator (e.g. a PCG32 implementation in the
  core) — no `System.Random`, `UnityEngine.Random` or wall-clock time, and whole numbers (not floats) for rule
  logic. Use fine units rather than coarse steps when something should feel continuous: wall positions are whole
  millimetres. Same seed + input log must replay to the same state.
- **Tunable numbers** go in a config type in the core (defaults = the design doc's values). No magic numbers in rule
  code.
- **Every rule change gets EditMode tests** in `Assets/_Project/Tests/EditMode` (its own test assembly).
- **Project tooling** (`Assets/_Project/Scripts/Runtime` and `Scripts/Editor`, namespace `ProjectTools`) is what the
  scripts rely on: `BuildCommands` (builds, **Tools → Build**), `ScreenshotRunner`, `BuildInfo` and `BuildLabel`.
  Change them only for tooling reasons; game code goes elsewhere.
- **Input** goes through the Input System package. Define input actions in code, not in an `.inputactions` asset.

Names in use:

- Core assembly `StickerGame.Core` (namespace `StickerGame.Core`): `Session` (state and rules), `Level` (walls in strip
  order + `Section`s), `WallSpec` (a wall's precut cell grid), `WallArea` (where stickers can go on a wall: the band
  plus free wall above and below it; `Room.Areas` builds them from the room geometry), `GameConfig`, `Levels` (the mural room), `Pcg32`. Pieces are made of 20 mm mural cells; positions on a wall
  are whole millimetres ("wall mm", `Session.CenterMm` / `PosedCenter`). Tests: `StickerGame.Tests.EditMode`.
- Unity assembly `StickerGame.Game`: `GameController` (on the "Game" object in `Assets/Scenes/Room.unity`; builds
  everything at runtime), `Room` (room geometry from the wall specs), `MuralArt` and `PieceArt` (the pieces' 4 cm wooden slabs, from the outlines; `Piece.shader` draws their wood), `FrameArt` (the band's gilt frame, carried by the edge pieces; made by `tools/frame/strip.py` into `Resources/Frame`), `SectionReveal` and `Sparkles` (a finished section's seamless sweep), `StickerViews`, `Ghost` (a see-through slab; also a snap's shared-border glow), `Reticle` (the crosshair), `IntroLook` (the title screen's blurred, desaturated room), `Sfx` (sound effects, notes/audio.md),
  `Mixer` (the audio mixer's volumes and the music), `PauseMenu` (IMGUI; Resume, Settings, Reset), `Settings` (the
  player's settings, PlayerPrefs), `Fonts` (the text font), `Prompts` (input icons in a line of text), `PlayerRig` (and `Controls`, the bindings and `Controls.Map`, their icons for the menu's list and the hints; held items are on `PlayerRig.HeldLayer`, drawn
by an overlay camera over the room).
- The room's look is not built at runtime: `Room` (in `RoomBuilder.cs`) makes only its layout and colliders, and
  `RoomBake` (**Tools → Sticker Game → Build & Bake Room**; headless: `scripts/editor.sh batch -executeMethod
  StickerGame.GameEditor.RoomBake.BuildAndBake -quit -logFile local/logs/bake.log`, ~2 min) builds the visible room
  from that layout into `Room.unity` as "Room look" (meshes and materials in `Art/Room/Generated`; the props, such as
  the table, with mesh colliders, so pieces can land under it and lean on its legs), with its lights,
  light probes and colour grade, and bakes the lightmaps. Rebake after changing the room's layout or `RoomBake`.
  Props and textures come from Poly Haven: `tools/props/fetch_polyhaven.py` downloads them to `art/` (not tracked),
  `prepare_room_textures.py` (tints, the floor's desaturation, the table's stain) and `export_props.py` (Blender) write
  `Art/Room/Textures` and `Art/Room/Props`;
  `room_preview.py` renders the Blender preview of the room.
- Editor assembly `StickerGame.GameEditor`: `RoomBake`, `RoomSceneSetup` (**Tools → Sticker Game → Create Room Scene**),
  `AudioSetup` (**Tools → Sticker Game → Create Audio Mixer**, `Resources/Audio/Mixer.mixer`) and `MusicImport`
  (music under `Resources/Music/` streams on desktop, stays compressed in memory on the web) and `SoundImport`
  (sound effects under `Resources/Audio/` preload, decompressed) and `PromptImport` (input icons: mipmapped,
  uncompressed).
- Murals are cut offline around the objects SAM 2 finds (`tools/cutter/setup_sam.sh` once, `tools/cutter/segment.py`
  ~30 min on the CPU, `tools/cutter/semantic.py`), then `tools/cutter/export.py`; see `notes/cutter.md`. Per wall,
  `Assets/_Project/Resources/Murals/<wall>-image.bytes` (JPEG), `-labels.bytes` (PNG label map), `-cells.bytes`
  (the core's cell grid) and `-outlines.bytes` (each piece's polygon, `tools/cutter/outlines.py`), read at runtime.
- Screenshot setups: `scripts/screenshot.sh -- -scenario <start|hint|hint-edge|near|blocked|blocked-join|join|inspect|hand|progress|complete|complete-all|cycle-hint|cycle-hint-pad|drop-down|stick|offband|offband-wide|pickup|corner|pinned|toss|pickup-frame|curl|window|room-a|room-b|trim|door|side|paused|settings|settings-audio|settings-graphics|reset-confirm|reset|debug|floor|intro|hand-wall|hand-down|hand-long|hand-long-turned|down|hand-pad|seams|under-table|floor-corner-0..3> -seed N`.

## How this project is synced

The project lives in `~/game-dev/<project>` on a headless Linux server and is synced two-way with a MacBook by
Syncthing. The server is where agents edit code and run Unity jobs. The Mac runs the Unity Editor to play and to edit
scenes and prefabs. Git lives on the server only (`.git` is not synced). See `~/game-dev/README.md`.

- **Never write or edit `.meta` files by hand.** Unity creates them: after adding or moving assets, run
  `scripts/editor.sh compile`, which imports them and writes their `.meta` files.
- **Scenes, prefabs, materials and other editor-authored assets are the user's.** They edit them in the Editor on the
  Mac. Before changing one, say so in your reply; read the file first, and keep the edit targeted.
- **Sync conflicts:** Syncthing keeps both versions of a file edited on both machines at once, as
  `<name>.sync-conflict-<date>-<device>.<ext>`. `scripts/editor.sh compile` lists them and exits 3 when there are any
  (`scripts/check-sync-conflicts.sh` lists them alone). Never delete one silently: show the user the difference
  and ask which to keep, unless the right choice is obvious (e.g. two `.meta` files for a brand-new asset nothing
  references yet: keep one, delete the other, and say so).
- **`local/`** is git-ignored scratch space. Synced with the Mac: `local/inbox` (files the user drops in from the
  Mac), `local/screenshots`, `local/logs`. Server only: `local/build` (player builds), `local/web` (hosted releases).
- **`local/inbox/`**: when asked to import something from it, move it (don't copy) to the right place under
  `Assets/`, then run `scripts/editor.sh compile` so Unity imports it and writes its `.meta`. For a `.unitypackage`
  or archive, list its contents first and say what it holds. Anything else in `local/` is throwaway too.

## Commits

- **At the start of a task**, if `git status` shows changes you didn't make (usually editor work synced from the Mac),
  commit them first as their own checkpoint (`Checkpoint: changes synced from the Mac`), so your work and theirs stay
  separate and either can be undone.
- **At the end of a task**, when it compiles and its tests pass, commit your work with a message that says what
  changed and why.
- A git pre-commit hook bumps `Assets/_Project/Resources/BuildNumber.txt` on every commit; the game shows it as
  `Build N` in the top-right corner. **Never edit `BuildNumber.txt` by hand** (the hook rejects it; restore with
  `git checkout -- Assets/_Project/Resources/BuildNumber.txt`). Merges and rebases don't bump it.

## Running Unity

Machine-specific rules are in `CLAUDE.local.md` (not tracked, not synced). On the Linux server, every Unity job is a
one-shot batch run through these scripts, one job at a time (Unity locks the project):

```bash
scripts/editor.sh compile         # after every code change; prints error CS lines; lists sync conflicts
scripts/editor.sh test            # EditMode tests: summary + failed test names; local/logs/test-results.xml
scripts/setup.sh                  # one-time setup on a server (git, first import, web hosting); safe to re-run
scripts/editor.sh log 100         # tail of the last compile/test log
scripts/screenshot.sh             # Linux build on a virtual display → local/screenshots/<time>/frame-*.png
scripts/screenshot.sh --frames 30,300 --scene Assets/Scenes/Other.unity
scripts/build-webgl.sh            # WebGL build → local/build/webgl (several minutes); --fullscreen-toggle keeps the in-game toggle
scripts/web.sh publish            # serve it at http://<server>:<port>/ (the project's own port)
scripts/web.sh list | rollback | status
scripts/itch-push.sh [--dry-run]  # upload that WebGL build to itch.io (scripts/itch-page.txt, html5); only when Fabian asks
```

**Releasing to itch.io** (only when Fabian asks for that upload): commit everything, build with
`scripts/build-webgl.sh` (without `--fullscreen-toggle`: itch.io has its own full-screen button), check with
`scripts/itch-push.sh --dry-run`, then run `scripts/itch-push.sh`. It pushes to the `html5` channel of the page in
`scripts/itch-page.txt`, labelled with the build number, waits until itch.io has processed it and prints the page's
URL. Use the script, not `butler push` directly, and report the page, channel and build number. The page's settings
are Fabian's, on the itch.io website.

Other projects on the server are worked on in parallel, each by its own session. Their jobs, builds and web servers
are independent of this one: never touch another project's files or services.

**Screenshots** come from a real player (`ScreenshotRunner`), so they show the composited frame, UI included. Rendering
is in software, so they are for checking layout and visuals, not performance. Read the PNGs to check a visual change
before saying it works; if you couldn't check something visually, say so.

## After making changes: tell the user what to try

Whenever you implement a feature, change gameplay/behavior, or fix something the player can notice in-game, end your
response with a short **Try it** section:

1. **How to run**: e.g. "on the Mac, click into Unity, wait for the recompile, open `<scene>` and press Play", or the
   phone URL after a WebGL publish.
2. **What to do**: concrete in-game steps using the real controls.
3. **What to expect**: the observable result if the change works.
4. **Edge cases** (only when useful): one or two quick checks that would catch an obvious regression.

Keep it brief. Skip it for pure refactors, docs-only edits, or changes with no player-facing effect.
