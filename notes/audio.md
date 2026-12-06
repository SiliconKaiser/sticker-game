# Audio

## Mixing

Everything plays through `Assets/_Project/Resources/Audio/Mixer.mixer`: **Master → Music, Effects**. The settings'
two volume sliders set the groups' exposed volumes `MusicVolume` and `EffectsVolume` (`Mixer.SetVolumes`, 0–1 mapped
to decibels: 20·log10, silent below 0.0001). Volume is the only mixer property web builds support, so no effects on
the groups. The mixer was made by **Tools → Sticker Game → Create Audio Mixer** (`AudioSetup.CreateMixer`); edit it
in Unity's Audio Mixer window if needed, keeping the group and parameter names.

## Sound effects

Copied from the Imphenzia *Universal Sound FX* library (`~/game-dev/resources/imphenzia-universal-sound-fx`) into
`Assets/_Project/Resources/Audio/`, renamed by what they're for. `Sfx` plays them; numbered names (`pickup-1`,
`pickup-2`) are variants picked at random. Game sounds are nudged up to ±7% in pitch so repeats sound natural (menu
sounds aren't). **correct** instead rises through a section: the first piece the player puts in its spot plays at
0.85×, the section's last at 1.4×, the ones between in even steps (`GameController.CorrectPitch`). `SoundImport` (an
`AssetPostprocessor` for `Resources/Audio/`) makes them **decompress on load and preload** with the game: loading a
sound on its first play made the game hitch then.

| Sound | When | Source file |
| --- | --- | --- |
| pickup | picking a sticker up | CARDS/CARDS_Deal_01_RR1 |
| peel | peeling a misplaced sticker off | FOLEY/GAFFER_TAPE/FOLEY_Gaffer_Tape_Remove |
| stick | sticking anything onto the wall | THUDS_THUMPS/THUD_Subtle_Tap |
| correct | (with stick) into its own spot | PUZZLES/PUZZLE_Success_Xylophone_2_One_Note_Dry |
| join | (with stick) joining misplaced neighbours | PUZZLES/PUZZLE_Success_Xylophone_2_Two_Note_Climb_Bright_Dry |
| section | a section finished | PUZZLES/PUZZLE_Success_Harp_Three_Note_Bright_Wet |
| complete | the whole room finished | PUZZLES/PUZZLE_Success_Brass_Fanfare_Bright_Wet |
| snap | the crosshair turns green (a snap is found) | USER_INTERFACES/Clicks_Taps/UI_Click_Organic |
| nope | a click that can't do anything (blocked, too far, hands full) | USER_INTERFACES/Errors/UI_Error_Subtle |
| rotate | turning the held sticker | USER_INTERFACES/Clicks_Taps/UI_Click_Tap_05 |
| cycle | switching held sticker | USER_INTERFACES/Clicks_Taps/UI_Click_Subtle |
| toss | dropping (the Drop key) | WHOOSHES/Air/WHOOSH_Air_Fast_Subtle_RR1 |
| land | a dropped sticker first hits something (placed in 3D, louder when faster) | THUDS_THUMPS/THUD_Subtle_Muted_01 |
| set-down | setting a sticker down | CARDS/CARDS_Deal_02_RR1 |
| pause, resume | pausing and resuming | USER_INTERFACES/Appear_Disappear/UI_3_Clicks_01_Disappear, _Appear |

The pause menu reuses some: cycle for every menu action (moving the focus, pressing, switching tabs, toggling), stick
(previewing the sound effects level), toss (the room reset).

Picked by name and length, not by ear: swap any that sound wrong.

## Music

`Assets/_Project/Resources/Music/calm-piano.mp3` (Fabian's pick, ~10 min, loops), played by `Mixer` through the Music
group from when play first starts, **paused while the pause menu is open** (it carries on where it stopped). Import settings, set by
`MusicImport` (an `AssetPostprocessor` for anything under `Resources/Music/`): desktop builds **stream** it from disk
(Standalone override); the default, which web builds use, is **compressed in memory**, because web builds can't stream
and Unity recommends that for web music (the importer refuses a web override set from script). Web builds may click
slightly at the loop point (Unity's AAC encoding); with a 10-minute track that's rare.

What suits it: calm, warm, unhurried music that sits under concentration, like the cozy tidy-up and puzzle games
(A Little to the Left by Justin Karas, Unpacking by Jeff van Dyck). Soft acoustic instruments (felt piano, nylon
guitar, ukulele, glockenspiel, marimba, light pizzicato), slow to mid tempo (roughly 70–95 bpm), little percussion,
no strong hooks or vocals that pull attention, long loop-friendly tracks with gentle variation. One idea that fits
the walls: a theme per section (sea, harbour, jungle, desert, snow) that crossfades as the player turns to face
that part of the room, and a short flourish in the section's instrument when it's finished.
