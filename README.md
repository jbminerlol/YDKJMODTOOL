"# YDKJ Mod Tool

A Windows modding tool for the original *You Don't Know Jack* CD-ROM games: Vol. 1 XL, Sports,
Vol. 2, Movies, Television and Vol. 3. It makes a modded copy of a game, lets you change its
questions, sounds, pictures, segues, fonts and settings, and runs the copy with the game's own exe.

> **No game data is included.** You need your own copies of the games installed. The tool never
> changes them: every mod is a full copy in its `Modded Games` folder. This is an unofficial fan
> project, not affiliated with or endorsed by Jellyvision or any rights holder of the games.

## What it does

- **Questions**: every kind, each with its own editor: Shorties (and Fill in the blank, What's his
  name, Picture, Audio, Guest), Fiber Optic Field Trip, Celebrity Collect Call, Gibberish (with its
  hints and accepted spellings), Jack Attack (clues, matches, decoys), Dis or Dat and ThreeSome.
  Add a question of any kind (blank, with placeholders, or a copy of one), and delete one or many
  at once: the tool keeps any the game can't run without
  (asked for by name, or needed to fill every slot of the game's layouts).
- **New game from scratch** on any of the six: every question the game can do without is deleted
  and the few it needs are blanked (placeholder texts, black pictures, silent host lines) to be
  written.
- **Sounds**: play, export or replace any sound with your own WAV/MP3 (converted to the games'
  22 kHz IMA4); add or delete lines in the groups the game picks from at random.
- **Segues and intros as video**: replace the big number before a question, or the game's opening,
  with any video Windows can play (`.mp4`, ...; sound included) or with PNGs; export them as whole
  640 x 480 pictures, or all frames in one PNG.
- **Segues**: the "question N" intros, take by take: replace, delete or add back a take.
- **Difficulty and the host's lines**: a question's value, and which lines of its own it plays.
- **Pictures**: export any picture to PNG and put an edited one back, matched to the game's colours;
  export every picture of a game at once.
- **Fonts** (Vol. 1 XL, Sports): replace the four Jack fonts with any TrueType font.
- **Settings and high scores**: `YDKJ.SET` and the high-score list.
- **Check mod**: before running, the tool checks a mod for anything that would crash the game's
  exe (pictures its decoder can't read, questions without files, emptied sound groups, ...) and
  repairs it.

## Building

Requirements: the [.NET 9 SDK](https://dotnet.microsoft.com/) on Windows.

```sh
dotnet build -c Release
```

The tool is in `bin/Release/net9.0-windows/`. Start it with `YDKJ Mod Tool.bat` there (it runs the
tool through `dotnet`, which security software that blocks unsigned programs lets save files) or
`YDKJModTool.exe`. It looks for the games in the folders above itself
(`YDKJVOL1XL`, `YDKJ_SPORTS`, `YDKJ_VOL2`, `YDKJ_MOVIES`, `YDKJ_TV`, `YDKJ_VOL3`), or click
"Games folder..." to pick the folder that holds them.

## Checks

The tool tests itself against your installed games from the command line (`dotnet YDKJModTool.dll ...`):

| Option | What it checks |
|--------|----------------|
| `--selftest [games] [audio]` | every SRF file reads back the same, every sound decodes, pictures re-encode, every Vol. 1 strip passes the exe's own decoder rules |
| `--qtest [games] [audio]` | adding/deleting questions, sound-group lines and segue takes in a scratch copy; delete plans; every question kind's parts read and written back byte for byte |
| `--blanktest` | a game from scratch on a scratch copy of each game |
| `--fonttest some.ttf` | replacing and restoring fonts, and that Windows finds a replacement by its new name |
| `--checkmod "Modded Games\<mod>" <game> [--repair]` | what in a mod would crash the game |
| `--seguetest <game> <video or png> <mod>`, `--introtest ...` | makes a mod whose question 1 segue, or whose opening, is the video |
| `--modchecktest` | the check finds (and repairs) a picture that crashes the game, in a scratch mod |
| `--uitest` | paints every page for every game |

## Source layout

| Path | What |
|------|------|
| `Core/Srf.cs` | Jellyvision SRF archives |
| `Core/Snd.cs`, `Core/Audio.cs` | game sounds (IMA4) and importing WAV/MP3 |
| `Core/Images.cs`, `Core/Palettes.cs` | `off4` pictures (LZ) and Vol. 1 `RLEP` strips, with the games' palettes |
| `Core/Questions.cs`, `Core/QuestionContent.cs` | question headers, the game layouts, delete plans, every kind's parts |
| `Core/SegueMovie.cs`, `Core/IntroMovies.cs`, `Core/VideoFile.cs` | whole animations out and in; the games' openings; reading videos (Media Foundation) |
| `Core/QuestionCache.cs` | the exes' own copy of the question list and play history |
| `Core/SoundGroups.cs` | random sound groups and segue takes |
| `Core/Fonts.cs` | Vol. 1 / Sports TrueType fonts |
| `Core/ModCheck.cs`, `Core/BlankGame.cs` | crash checks and repairs; games from scratch |
| `UI/` | the WinForms pages |
| `Program.cs` | start-up and the command-line checks |"
-Claude Opus 5.5, I thought of this tool...
