# La-Mulana 2 Randomizer + Live Check Tracker

> **This is [Coookie93](https://github.com/Coookie93)'s [La-Mulana 2 Randomizer](https://github.com/Coookie93/LaMulana2Randomizer).**
> Everything that makes a randomizer work is their work: the item and entrance shuffling, the logic, the seed
> generator and the game mod. This fork only bolts a live check tracker on top of it.
>
> The original project has been inactive since 2023, so this lives as an unofficial fork with the full original
> history. The randomizer itself is unchanged: same seeds, same logic, same game mod. If Coookie93 wants
> anything changed or this fork taken down, open an issue and it will be done.

![The tracker: checks by area on the left, live map with your position on the right](Tracker/docs/screenshots/overview.jpg)

## What the tracker adds

- **Every check, by area**, each with its map cell (chess-style, like `C-4`), colour-coded live while you play:

  | Colour | Meaning |
  |---|---|
  | Green | Checked: you already got it |
  | White | Reachable now, according to the randomizer's own logic |
  | Blue | Seen in a shop but not bought yet, so you know what to come back for |
  | Grey | Blocked: you are still missing something |

- **Live map** of the area you are in, with your position and every check on it. The list and the map follow you
  as you move between areas.
- **"What am I missing?"** Hover the eye icon of a blocked check (or the check on the map) to see its requirements,
  each marked as met or not, plus the minimum set of items you still need:

  ![Requirements of a blocked check](Tracker/docs/screenshots/why-blocked.png)

- **Nothing to set up while playing.** Chests, items, shops and progressive items are detected from the game. You
  can still mark any check by hand.

The tracker uses the randomizer's own logic code, not a rewrite, so "reachable" means exactly what the seed
generator guaranteed.

## Install

1. Download the zip from this fork's [Releases](../../releases).
2. Extract it into your La-Mulana 2 folder, the one with `LaMulana2.exe`. In Steam: right click La-Mulana 2 >
   Manage > Browse local files.
3. Open `LaMulana2Randomizer\LaMulana2Randomizer.exe` and generate a seed, as usual.
4. Run `LaMulana2Randomizer\Tracker\LM2Tracker.exe` once. It patches the game, keeping a backup of your files,
   and opens the tracker in your browser.

Already had the original randomizer installed? That's fine: the installer starts from the game's original files
and keeps a backup of what you had. Your seeds are not touched. Nothing else to install: the tracker is a single
self-contained program.

## Play

Start La-Mulana 2. On the title screen click **Open Tracker**, or press **F6** at any time.

![The Open Tracker button on the title screen](Tracker/docs/screenshots/title-button.jpg)

The tracker starts in the background and opens in your browser at <http://localhost:5690>. It closes by itself
when you close the game. A second monitor, a laptop or a phone browser on the same PC all work.

Tips:

- **Hide blocked / Hide completed** (above the list) keep the list short. Completed areas disappear.
- Click a cell like `C-4` to see that check on the map. Click an area name to switch the map.
- **Follow player** keeps the map on your current area. Turn it off to browse other areas.
- The box on the right of each check marks it by hand. Click it again to go back to what the game reports.
- **Options > Reset progress for this seed** clears manual marks and opened shops.

## Uninstall

Run `LaMulana2Randomizer\Tracker\LM2Tracker.exe uninstall` in a terminal. The game files go back exactly to how they
were before installing. Or use Steam's *Verify integrity of game files*, which restores the original game.

`LM2Tracker.exe status` shows what is installed.

## Troubleshooting

- **The browser did not open.** Go to <http://localhost:5690> yourself.
- **"Waiting for the game".** The tracker is running but the game is not, or it is not patched: run
  `LM2Tracker.exe` once more, then start the game.
- **The game was not found.** Make sure the `LaMulana2Randomizer` folder is inside the game folder, or run
  `LM2Tracker.exe --game "<game folder>"`.
- **The game hangs on start after a crash.** Check `%USERPROFILE%\AppData\LocalLow\NIGORO\LaMulana2\Config`. If
  `configsys.xml` is missing, the game waits forever on an error dialog that fails to draw. Steam does not back
  that folder up. Create the file with this content:
  ```xml
  <?xml version="1.0" encoding="utf-8"?>
  <ConfigSystem xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
    <keyConfigver>2</keyConfigver>
  </ConfigSystem>
  ```
- Tracker log: `LaMulana2Randomizer\Tracker\data\tracker.log` (when started from the game).

## How it works

- **Game mod.** Coookie93's mod plus one small addition, `TrackerBridge`. It reports your position, the items you
  have and the shops you open on `127.0.0.1:56790`. The original item tracker channel (56789, used by
  LM2ItemTracker) still works.
- **Tracker.** A small local web server (`Tracker/`, .NET 8) that rebuilds your seed with the randomizer's own logic
  and serves the page.
- **Map data.** Each check's position was extracted from the game's scene files.

Some area maps are community-made maps of La-Mulana 2, credit to their authors. The rest were assembled from in-game
screenshots.

### Building from source

Requires the .NET 8 SDK and La-Mulana 2 installed (the mod compiles against the game's DLLs). The game folder is
taken from the `LAMULANA2PATH` environment variable, or edit `Directory.Build.props`.

```bash
dotnet build LaMulana2Randomizer.sln -c Release        # randomizer app + mod
dotnet run --project Tracker/tracker -- install        # patch your game with the freshly built mod
dotnet run --project Tracker/tracker -- serve --open   # run the tracker
python Tracker/tools/package.py                        # build the release zip
```

Technical notes for contributors are in [`Tracker/CLAUDE.md`](Tracker/CLAUDE.md).

---

## Original randomizer README (by Coookie93)

*Kept as written. With the release zip above, the manual MonoMod steps below are not needed: `LM2Tracker.exe`
does them for you.*

Before playing a run it is best to head over to https://github.com/Coookie93/LaMulana2Randomizer/wiki for more information about the randomizer.

### Installing:
1. Get the lastest version from https://github.com/Coookie93/LaMulana2Randomizer/releases
2. Place the `LaMulana2Randomizer` folder in the La-Mulana 2 root directory, the one with `lamaulana2.exe`
3. Copy all the files from the `LaMulana2Randomizer/Monomod` folder to the `LaMulana2_Data/Managed` folder
4. Now in the `LaMulana2_Data/Managed` folder, drag the `Assembly-CSharp.dll` onto `monomod.exe`
5. Make a backup of `Assembly-CSharp.dll` eg. create an `Original` folder inside `LaMulana2_Data/Managed` and place the file in there.
6. Rename the `MONOMODDED_Assembly-CSharp.dll `file to `Assembly-CSharp.dll`
7. Now open the `LaMulana2Randomizer.exe` program, create a seed and you're good to go

### Updating:
1. Get the lastest version from https://github.com/Coookie93/LaMulana2Randomizer/releases
2. If new version supports older seeds copy current seed if you want it.
3. Delete the `Assembly-CSharp.dll` in the `LaMulana2_Data/Managed` folder
4. Copy `LaMulana2_Data/Managed/Original/Assembly-CSharp.dll` back to `LaMulana2_Data/Managed/Assembly-CSharp.dll`.
5. Replace current `LaMulana2Randomizer` folder with the newer version.
6. Refer to steps 3-6 on the [Installing](#installing) section.
7. Copy old seeds into the seed folder if that is applicable.

### Unistall:
1. Delete the `Assembly-CSharp.dll` in the `LaMulana2_Data/Managed` folder
2. Choose ONE of the following:
    * Copy `LaMulana2_Data/Managed/Original/Assembly-CSharp.dll` back to `LaMulana2_Data/Managed/Assembly-CSharp.dll`.
    * Use Steam's file verification and it will redownload the original `Assembly-CSharp.dll`
3. Remove `Assembley-CSharp.mm.dll` and all monomod related files from the `LaMulana2_Data/Managed` folder

### Compiling:
The randomisation application should compile fine.

The patch library will require both installing La-Mulana 2 and setting the system environment variable `LAMULANA2PATH` before building. Set the variable to where La-Mulana 2 is installed. Refer to [How to change Environment Variables on Windows 10](https://www.architectryan.com/2018/08/31/how-to-change-environment-variables-on-windows-10/) for additional information. Make sure the environment variable is set before launching Visual Studio.
