

# Lets be clear: this is a filthy Hack of a mod

> **This is the `1.23.x` branch: the Vintage Story 1.23 prerelease build of BetterMods (1.3.x).** It holds only
> the 1.23 changes on top of [`main`](https://github.com/Seggr/BetterMods/tree/main), the build for the stable
> Vintage Story, 1.22 (BetterMods 1.2.x).

This mod introduces features I believe should be stock in the game, and I hope the developers look at this and say "oh yes, he is correct; this is how it should be" and then implement everything it does. They don't even need to say thank you, I'll know ;3

## Why is this a hack? Because it requires abusing .net to do what I want

Vintage Story runs no mod code before a world loads - the main menu only reads mod metadata. So on
a normal launch the Mods screen stays vanilla until you have loaded a world once that session.

The fix is a small **.NET startup hook**, `BetterModsHook.dll`, which the .NET runtime itself runs
before the game starts. It waits for the game to finish starting, then loads BetterMods' patches,
so the profiles are there from the very first screen. It does nothing else, and it changes
nothing once a world is loaded.

The catch: .NET only runs a startup hook when the `DOTNET_STARTUP_HOOKS` environment variable names
it, and a mod has no way to set that for the game. So BetterMods makes a **custom desktop shortcut**,
*Vintage Story (BetterMods)*, from **Add Shortcut** on its own row in the mod list. The shortcut sets
that variable for that one launch only - and only if the hook file is actually there - then starts
the game. Launch from the shortcut and the hook runs; launch the game normally and everything stays
vanilla until a world loads. Nothing on your system is changed globally. See
[Loading at startup](#loading-at-startup-the-startup-hook).

# BetterMods

Mod **profiles** for Vintage Story's mod manager + custom "Playstyles". Keep named sets of enabled and disabled mods,
switch between them with one click, pick which version of a mod each profile uses - installed or
straight from the mod DB - and browse, install and update mods from the mod DB - all inside the game's own Mods screen.

![Main-menu Mods screen: the Profiles sidebar with New profile, Apply, Export and Import profile; the filter box, sort, count and filter chips; compact mod rows with type and update badges, the ... menu and version drop-downs; the update status with Update all and Find New Mods; and the status bar with Open Mods Folder and Reload Mods](docs/moddb/screenshots/01-mods-screen.png)

| | |
|---|---|
| Side | **Client only.** Servers neither need nor see it; it works on any server. |
| Game version | **Vintage Story 1.23.0-pre.1 or newer** (1.23.x). For 1.22, use the BetterMods 1.2.x build from `main`. |
| Open it | Main menu: **Mods** screen. In game: the **Mod Profiles** dialog - bind a key to it under **Settings > Controls** (none by default). |
| Restart needed? | Only when a profile switches a mod you already used this session to a *different version*, or BetterMods' own version changes (no world or server loads until you restart). Enabling and disabling other mods never needs one. |

BetterMods follows the game's language. Besides English it is translated into all 32 languages the game offers: Arabic,
Belarusian, Bulgarian, Chinese (Simplified and Traditional), Czech, Danish, Dutch, Esperanto, Finnish, French, German,
Hungarian, Icelandic, Italian, Japanese, Korean, Lithuanian, Norwegian, Polish, Portuguese (Portugal and Brazil), Russian,
Serbian, Slovak, Spanish (Spain and Latin America), Swedish, Thai, Turkish, Ukrainian and Vietnamese. Text without a
translation shows in English.
Found a wrong or clumsy one? Suggest a correction to your language's file in
[src/Localization/lang](https://github.com/Seggr/BetterMods/tree/main/src/Localization/lang) on GitHub, as an issue or a pull request.

## Contents

- [Lets be clear: this is a filthy Hack of a mod](#lets-be-clear-this-is-a-filthy-hack-of-a-mod)
  - [Why is this a hack? Because it requires abusing .net to do what I want](#why-is-this-a-hack-because-it-requires-abusing-net-to-do-what-i-want)
- [BetterMods](#bettermods)
  - [Contents](#contents)
  - [Installing](#installing)
  - [Loading at startup (the startup hook)](#loading-at-startup-the-startup-hook)
    - [The easy way: Add Shortcut (Windows)](#the-easy-way-add-shortcut-windows)
    - [What the shortcut does](#what-the-shortcut-does)
    - [BetterMods installs and updates the hook itself](#bettermods-installs-and-updates-the-hook-itself)
    - [Other mods can load early too](#other-mods-can-load-early-too)
    - [For mod authors: loading before a world](#for-mod-authors-loading-before-a-world)
    - [Making the shortcut by hand (Windows)](#making-the-shortcut-by-hand-windows)
    - [Linux and macOS](#linux-and-macos)
    - [Starting from Steam](#starting-from-steam)
  - [Profiles](#profiles)
    - [The list toolbar: filter, sort, switch all](#the-list-toolbar-filter-sort-switch-all)
    - [Sharing profiles: Export and Import](#sharing-profiles-export-and-import)
    - [Profiles and game versions](#profiles-and-game-versions)
  - [The in-game Mod Profiles dialog](#the-in-game-mod-profiles-dialog)
    - [Mod rows](#mod-rows)
    - [Several versions of one mod](#several-versions-of-one-mod)
    - [Update checking](#update-checking)
    - [Updating or rolling back BetterMods](#updating-or-rolling-back-bettermods)
    - [Browse mods online](#browse-mods-online)
    - [The install queue and 1-click installs](#the-install-queue-and-1-click-installs)
    - [Open mod page and trusted links](#open-mod-page-and-trusted-links)
    - [Fix dependencies](#fix-dependencies)
    - [Purge unused versions](#purge-unused-versions)
    - [Core-mod protection](#core-mod-protection)
    - [Mod licenses](#mod-licenses)
  - [Editing mod configs](#editing-mod-configs)
    - [Mod tabs in the Settings window](#mod-tabs-in-the-settings-window)
    - [For mod authors: describing your config](#for-mod-authors-describing-your-config)
  - [Worlds remember their profile and mods](#worlds-remember-their-profile-and-mods)
    - [Missing mods when you start a world](#missing-mods-when-you-start-a-world)
  - [Diagnostics](#diagnostics)
  - [Saved playstyles (Accepted feature creep)](#saved-playstyles-accepted-feature-creep)
    - [For mod authors: the `.vsplaystyle` format](#for-mod-authors-the-vsplaystyle-format)
  - [Multiplayer](#multiplayer)
  - [Network use](#network-use)
  - [Safety and fallbacks](#safety-and-fallbacks)
  - [Where BetterMods keeps its data](#where-bettermods-keeps-its-data)
  - [Uninstalling](#uninstalling)
  - [Known limitations](#known-limitations)
  - [Troubleshooting and bug reports](#troubleshooting-and-bug-reports)
  - [Releases](#releases)
  - [License](#license)

## Installing

1. Click the one-click link thing
2. Confirm
3. Open a world, then exit back to the main menu. BetterMods can't do anything until a world has loaded once - that's the hack.
4. In **Mods**, open the **`...`** menu on BetterMods' own row and click **Add Shortcut** (Windows; on Linux/macOS see [Linux and macOS](#linux-and-macos)).
5. Close the app and open using the new desktop link or whatever abortion you produce to open the game.
   1. OR TECHNICALLY you don't have to restart right now - after step 3 the menu already works for the rest of this session... but you would still need to use the link next time, it's really not that hard.
6. Manage your mods.

## Loading at startup (the startup hook)

Why this is needed: see [Why is this a hack?](#why-is-this-a-hack-because-it-requires-abusing-net-to-do-what-i-want).

### The easy way: Add Shortcut (Windows)

1. Load any world once with BetterMods installed (the button is also in the in-game dialog).
2. On **BetterMods' own row** in the mod list, open the **`...`** menu and click **Add Shortcut**.
3. From now on, start the game from the new desktop shortcut **`Vintage Story (BetterMods)`**.

![BetterMods' own card in the classic layout, with the Add Shortcut button greyed out once the shortcut exists](docs/moddb/screenshots/07-add-shortcut.png)

Starting the game any other way gives the normal behaviour (profiles after the first world). The
entry greys out once the shortcut exists - hover the row to see which shortcut it found. If creating
it fails, the Mods screen says "Add Shortcut failed" and the row's tooltip gives the reason. (In the
[classic layout](#profiles) Add Shortcut is a button on the card itself.)

### What the shortcut does

It runs minimised, in the game folder, with the game's icon:

```bat
%SystemRoot%\System32\cmd.exe /d /v:on /c set "H=<hook>" & (if exist "!H!" set "DOTNET_STARTUP_HOOKS=!H!") & start "" "<game folder>\Vintagestory.exe"
```

`<hook>` is `%APPDATA%\VintagestoryData\ModConfig\BetterMods\BetterModsHook.dll`; `--dataPath` is
passed on if you started the game with one.

- `DOTNET_STARTUP_HOOKS` is set **for that one launch only** - nothing on your system changes.
- It is set **only if the hook file exists**. Delete the file and the shortcut still starts a
  normal game.

### BetterMods installs and updates the hook itself

No copying by hand: the hook is carried inside `BetterMods.dll`. Every time BetterMods runs, it
makes sure `%APPDATA%\VintagestoryData\ModConfig\BetterMods\BetterModsHook.dll` matches that copy -
writing it if missing, replacing it after an update or downgrade. This works even on a hooked
launch: the running hook cannot be overwritten, so it is renamed to `BetterModsHook.dll.old-1` and
removed on a later start. With `--dataPath`, the file lives under that data folder instead.

### Other mods can load early too

A mod can opt in to run its startup code through the same hook, right after BetterMods' own. Its
main-menu changes then show on the first screen too, not only after the first world. A mod opts in
in its `modinfo.json`, so you don't need to do anything. BetterMods checks each such mod strictly:
if anything about it could differ from what the game will load later, it is skipped, and it loads at
world load like any other mod. `client-main.log` gives the reason.

- **On by default.** To turn it off, switch off **Allow other mods to load early** in
  [BetterMods' own settings](#bettermods-own-settings). BetterMods then early-loads no other mod.
  Read once per launch.
- **Switching such a mod off** during the session may show "Restart needed - mod turned off": its
  startup code is still active. Mods that can undo it themselves need no restart. Picking another
  version of one always needs a restart.
- **For mod authors:** see [the next section](#for-mod-authors-loading-before-a-world).

### For mod authors: loading before a world

Your mod's code normally first runs when a world loads, so a Harmony patch on a main-menu screen does
nothing on the first menu after a launch. Through BetterMods' hook it can run at game start instead,
before the main menu appears. You need no reference to BetterMods.

1. Put a public static, parameterless method in your mod's dll that installs your patches, and make
   it safe to call twice (Harmony runs a patch twice if you apply it twice).
2. Name it in your `modinfo.json`, as `Namespace.Type.Method`, under `custom` (the mod DB rejects
   unknown top-level keys; this form needs BetterMods 1.2.9 or later, 1.3.7 on Vintage Story 1.23):

   ```json
   "custom": { "betterMods": { "earlyLoad": "MyMod.EarlyEntry.Load" } }
   ```

   An optional `"earlyUnload"` names a method that undoes it, so a player can switch your mod off
   without a restart.
3. Call the same method from your `ModSystem`'s `StartClientSide`. That covers every player who
   does not launch through the hook, and every launch where BetterMods skipped your mod; when it
   already ran, the second call does nothing.

```csharp
public static class EarlyEntry
{
    private static bool patched;

    public static void Load() // modinfo.json "earlyLoad"; also called from StartClientSide
    {
        if (patched && HarmonyLib.Harmony.HasAnyPatches("mymod")) return;
        new HarmonyLib.Harmony("mymod").PatchAll(typeof(EarlyEntry).Assembly);
        patched = true;
    }
}
```

What to know:

- **Only on a hooked launch.** It happens only when the player starts the game through BetterMods'
  startup hook (the **Add Shortcut** shortcut), with BetterMods on and early load allowed. Otherwise
  your mod loads at world load as usual, which is why step 3 matters.
- **No game API yet.** There is no world, no `ICoreAPI` and no `ModSystem`; assets, translations and
  the game's mod list are not loaded. Install patches and hooks, and leave anything else to your mod
  system. Use only your own dll and the game's assemblies.
- **Strict checks.** A client-side code mod with exactly one dll at its root, installed as a folder or
  zip, switched on and with its dependencies met; code dependencies must be early-loaded too. A mod
  that does not qualify is skipped, with the reason in `client-main.log`, and loads normally.
- **Failures stay contained.** An exception from your method is caught and logged, and your mod
  then loads at world load - but any patches it applied before throwing stay in place.
- **Check it ran:** `AppContext.GetData("BetterMods.EarlyLoaded.mymod") is bool b && b` (your mod id).

The full reference - every rule, `earlyUnload`, dependencies, zips and a complete example - is in
[docs/EARLY-LOAD.md](docs/EARLY-LOAD.md).

### Making the shortcut by hand (Windows)

Right-click the desktop > **New > Shortcut** and set:

| Field | Value |
|---|---|
| Program | `%SystemRoot%\System32\cmd.exe` |
| Arguments | `/d /v:on /c set "H=%APPDATA%\VintagestoryData\ModConfig\BetterMods\BetterModsHook.dll" & (if exist "!H!" set "DOTNET_STARTUP_HOOKS=!H!") & start "" "<GAME FOLDER>\Vintagestory.exe"` |
| Start in | `<GAME FOLDER>` |
| Run | Minimized |
| Change Icon | `<GAME FOLDER>\Vintagestory.exe` |

- The **Target** box takes the program and the arguments together, separated by a space.
- Replace `<GAME FOLDER>` with your install folder (the installer's default is
  `%APPDATA%\Vintagestory`).
- With a custom data folder, change the hook path to
  `<your data folder>\ModConfig\BetterMods\BetterModsHook.dll` and add
  `--dataPath "<your data folder>"` after `Vintagestory.exe"`.

The Target box holds about 260 characters. If yours is cut off, save this as
`Vintage Story (BetterMods).cmd` and start the game from it instead:

```bat
@echo off
set "HOOK=%APPDATA%\VintagestoryData\ModConfig\BetterMods\BetterModsHook.dll"
if exist "%HOOK%" set "DOTNET_STARTUP_HOOKS=%HOOK%"
start "" "<GAME FOLDER>\Vintagestory.exe"
```

The hook file only exists after BetterMods has run once, so load a world once first.

### Linux and macOS

No shortcut is made. The greyed-out **Add Shortcut** button's tooltip shows the exact command for
your install, and the same command is written once to `client-main.log`. It sets the variable only
when the hook file is there, so the game still starts if the file is ever missing:

```sh
H='<data folder>/ModConfig/BetterMods/BetterModsHook.dll'; [ -f "$H" ] && export DOTNET_STARTUP_HOOKS="$H"; exec '<game folder>/Vintagestory'
```

The exact hook path for your install is in that tooltip and log line - prefer copying it from there
over typing it. With a custom data folder the command also ends in `--dataPath '<data folder>'`.

**Linux.** The data folder is normally `~/.config/VintagestoryData` (`$XDG_CONFIG_HOME` when that is
set). These steps make a launch script and a menu entry with the Vim editor, in a terminal. Type
what is shown `like this` exactly; **bold** names a key to press.

*A word to Linux players: I understand you are a neck beard and a nerd - you use Linux, after all -
so I assume you want to keep growing that beard and use Vim like a true alpha nerd. These steps are
written for you.*

1. Create the folders: `mkdir -p ~/.local/bin ~/.local/share/applications`
2. If Vim is not installed (`vim: command not found`), install it with your distro's package
   manager, e.g. `sudo apt install vim` (Debian, Ubuntu, Mint), `sudo dnf install vim` (Fedora) or
   `sudo pacman -S vim` (Arch).
3. Open the new script in Vim: `vim ~/.local/bin/vs-bettermods`
4. Press `i`. The bottom line shows `-- INSERT --`: you can now type.
5. Paste this script with **Ctrl+Shift+V** (the terminal's paste; or right-click > Paste):

   ```sh
   #!/bin/sh
   HOOK="${XDG_CONFIG_HOME:-$HOME/.config}/VintagestoryData/ModConfig/BetterMods/BetterModsHook.dll"
   if [ -f "$HOOK" ]; then export DOTNET_STARTUP_HOOKS="$HOOK"; fi
   exec '<game folder>/Vintagestory' "$@"
   ```

6. Replace `<game folder>` with your game folder, and the hook path if yours differs from the
   tooltip or log line. Move with the arrow keys; **Backspace** deletes while `-- INSERT --` shows.
7. Press **Esc** (`-- INSERT --` goes away), type `:wq` and press **Enter** to save and quit.
8. Make it executable: `chmod +x ~/.local/bin/vs-bettermods`
9. Test it: `~/.local/bin/vs-bettermods` - the game should start.
10. For a menu entry, open `vim ~/.local/share/applications/vintagestory-bettermods.desktop`,
    press `i`, paste the lines below with **Ctrl+Shift+V**, replace `/home/<you>` with your real
    home folder (`echo $HOME` prints it), then press **Esc**, type `:wq` and press **Enter**.
    `Exec=` is not a shell: use the script's absolute path - no `~`, no `$HOME`, no `VAR=x` prefix.
    Optionally add an `Icon=` line pointing at the game's icon.

    ```ini
    [Desktop Entry]
    Type=Application
    Name=Vintage Story (BetterMods)
    Exec="/home/<you>/.local/bin/vs-bettermods"
    Terminal=false
    Categories=Game;
    ```

If something goes wrong in Vim:

- Press **Esc**, then `u` to undo the last change (press `u` again to undo more).
- Press **Esc**, type `:q!` and press **Enter** to quit without saving, then start that step again.
- If the pasted lines come out with ever-growing indentation (an older Vim without bracketed
  paste), press **Esc** and `u` until the paste is gone, type `:set paste` and press **Enter**,
  then press `i` and paste again.

**Flatpak (Flathub `at.vintagestory.VintageStory`).** The data folder is
`~/.var/app/at.vintagestory.VintageStory/config/VintagestoryData`, and the variable is passed into
the sandbox with `flatpak run --env=`. The tooltip and log line already give the Flatpak form when
the game runs as a Flatpak. Same keystrokes as above, with a different script:

1. Do steps 1-4 above: create the folders, install Vim if needed, run
   `vim ~/.local/bin/vs-bettermods` and press `i`.
2. Paste this script instead with **Ctrl+Shift+V**:

   ```sh
   #!/bin/sh
   HOOK="$HOME/.var/app/at.vintagestory.VintageStory/config/VintagestoryData/ModConfig/BetterMods/BetterModsHook.dll"
   if [ -f "$HOOK" ]; then
     exec flatpak run --env=DOTNET_STARTUP_HOOKS="$HOOK" at.vintagestory.VintageStory "$@"
   else
     exec flatpak run at.vintagestory.VintageStory "$@"
   fi
   ```

3. There is no game folder to fill in; change the hook path only if yours differs from the tooltip
   or log line. Press **Esc**, type `:wq` and press **Enter**.
4. Do steps 8-10 above unchanged: `chmod +x`, test, and the menu entry.

**macOS.** The data folder is normally `~/Library/Application Support/VintagestoryData`. Use the
Linux script with that hook path:
`HOOK="$HOME/Library/Application Support/VintagestoryData/ModConfig/BetterMods/BetterModsHook.dll"`,
and the game launcher inside `<game folder>` - copy both from the tooltip or log line. The Vim
steps for the script (1-9 above) work the same in Terminal.app, except paste is **Cmd+V**.

> **Warning: never set `DOTNET_STARTUP_HOOKS` globally.** If it points at a file that is missing or
> is not a valid startup hook, **the game does not start at all** - no error dialog, no game log.
> That is why the shortcut sets it for one launch only, and only when the file exists.
>
> - Do **not** set it machine-wide or per-user (`setx`, or the system environment settings). Every
>   .NET program you run would try to load the hook.
> - Do **not** edit `Vintagestory.runtimeconfig.json` (its `STARTUP_HOOKS` property). A bad path
>   there stops the game launching, every game update overwrites the file, and an uninstall leaves
>   the setting behind.

### Starting from Steam

You can add the game to Steam as a **non-Steam game** and still start it with BetterMods' hook. On
Windows this was tried and works: profiles on the first screen, the Steam overlay, the "Running"
status and the play time. Steam starts the same command as the [shortcut](#what-the-shortcut-does),
so the variable is set for that launch only.

**Windows.** Load a world once first, so that the hook file exists.

1. In Steam, choose **Games > Add a Non-Steam Game to My Library**, click **Browse** and pick
   `Vintagestory.exe` in your game folder. Starting from the game itself gives the entry its name,
   icon and start folder.
2. In the game, open the **`...`** menu on **BetterMods' own row** and click **Copy Steam launch
   options** (Mods screen or in-game dialog; in the [classic layout](#profiles) it is the **Copy Steam
   options** button on the card, if there is room for it).
3. Right-click the new entry in Steam and open **Properties**. Rename it if you like, then set:

   | Field | Value |
   |---|---|
   | Target | `C:\Windows\System32\cmd.exe` |
   | Start In | your game folder - already filled in, just check it |
   | Launch Options | paste what the button copied |

4. Start the game from that entry.

Without the button, type this into **Launch Options**, with your install folder for `<GAME FOLDER>`:

```bat
/d /v:on /c set "H=%APPDATA%\VintagestoryData\ModConfig\BetterMods\BetterModsHook.dll" & (if exist "!H!" set "DOTNET_STARTUP_HOOKS=!H!") & start "" "<GAME FOLDER>\Vintagestory.exe"
```

With a custom data folder, change the hook path to
`<your data folder>\ModConfig\BetterMods\BetterModsHook.dll` and add
`--dataPath "<your data folder>"` at the end. The button does both for you if you started the game
with `--dataPath`. It refuses, for the same reason as **Add Shortcut**, when the data folder's path is
very long or a path contains a character `cmd.exe` cannot pass on (`%`, `!`, `^` or `"`).

**Linux, Steam Deck and macOS: not tested.** There is no button here; this is what should work, and
reports are welcome.

- **Linux:** make the launch script from [Linux and macOS](#linux-and-macos) and check that it starts
  the game. Steam's file picker normally lists only `*.sh` scripts, so give it a copy with that ending:
  `cp ~/.local/bin/vs-bettermods ~/.local/bin/vs-bettermods.sh`. Add that copy as the non-Steam game
  and leave Launch Options empty.
- **Steam Deck:** the same in Desktop Mode, with the Flatpak script if you installed the game from
  Flathub.
- **macOS:** the same with the macOS script, if Steam lets you pick it.

What to know:

- **Do not add the `Vintage Story (BetterMods)` desktop shortcut to Steam.** Steam may lose its
  arguments and keep only `cmd.exe`, which does not start the game.
- **1-click installs while the game is closed** start the game without the Steam entry, and so
  without the hook.
- **Moved or renamed the game folder?** The entry stops working. Copy the launch options again and
  correct **Start In**.
- **The Flatpak version of Steam is not supported.** It runs in a sandbox and cannot see a normal
  install in your home folder.

## Profiles

A profile is a named list of which mods are on and which are off. **Profile 1** is created from
whatever was enabled when BetterMods first ran, so nothing changes until you change it.

The Mods screen is laid out like a mod manager: **Installed mods** along the top with the update
status and its buttons, the **Profiles** sidebar on the left, the
[toolbar and filter chips](#the-list-toolbar-filter-sort-switch-all) and the [mod rows](#mod-rows)
on the right, and a status bar along the bottom. The in-game dialog looks the same.

- **Profiles sidebar** - one entry per profile (the list scrolls with the mouse wheel when they do
  not fit). The one you are viewing is highlighted; a green dot marks the applied one. Left-click a
  profile to view and edit it.
- **+ New profile** (under the list) - creates "Profile N" as a **copy of the profile you are
  viewing** and switches to it.
- **Right-click a profile** - opens a panel under it to rename it (**Enter** saves, **Esc** cancels)
  or **Delete** it (click a second time to confirm). The last profile for your game version cannot
  be deleted. Names need not be unique.
- **Apply Profile**, **Export profile** and **Import profile** sit at the bottom of the sidebar,
  under a line that says what your clicks do: "Viewing the applied profile: changes apply at once."
  or "Viewing Profile 2: changes apply on Apply Profile."
- **Viewed vs active.** The highlighted profile is the *viewed* profile - the one your clicks edit.
  The *active* (applied) profile is the one the game actually loads. The Mods screen always opens on
  the active one.
- **Toggling a mod** edits the viewed profile only (except BetterMods itself, see below). On the main menu, if the viewed profile is also
  the active one, the change goes straight to the game, exactly like vanilla; otherwise nothing
  reaches the game until you apply it.
- **Apply Profile** makes the viewed profile active: it writes its on/off list into the game's own
  settings and reloads the mod list. The game then boots with that set on every launch, with or
  without BetterMods.
- **Deleting the active profile** applies the first remaining one, so the game and the sidebar always
  agree.
- **Mods the game changes itself** (for example one it installs when you join a server) are folded
  into the active profile, so the next Apply Profile does not silently undo them.
- **Blocked mods stay blocked.** A profile cannot re-enable a mod on the game's official blocklist.
- **BetterMods is shared by every profile.** Its version and on/off state are the same in all of them.
  Changing either applies to every profile at once, without **Apply Profile**, and switching profiles
  never changes them. After its version changes, you must
  [restart the game](#updating-or-rolling-back-bettermods) before loading another world or server.

**Small windows: the classic layout.** When the window is too small for the sidebar at your GUI
scale, the Mods screen and the in-game dialog keep BetterMods' older arrangement instead (decided
each time the screen is built): one **tab** per profile above the list (left-click to view,
right-click to rename or delete, the last tab **`+`** is New profile), the toolbar between the tabs
and the list, taller [mod cards](#mod-rows) with their actions as buttons, **Export / Import
profile** at the bottom left of the Mods screen and **Browse mods online** in place of Find New
Mods. Everything works the same; only the filter chips and the status bar are missing. If the mod
manager layout cannot be built for any reason, the classic one is used too.

**Where profiles are stored.** Each profile is its own file in
`%APPDATA%\VintagestoryData\ModConfig\BetterMods\Profiles\`, named after the profile: **Profile 1**
is `profile-1.json`, and a name whose file name is already taken gets `-2`, `-3`, ...

- **Renaming** a profile renames its file.
- **Deleting** a profile renames its file to `<name>.json.deleted` in the same folder; nothing is
  removed. To get it back, close the game and rename the file back to `.json`.
- **By hand:** with the game closed, you can copy profile files out of the folder or drop them in
  (from another computer, for example). BetterMods reads the folder when the game starts, gives a
  file without an id a new one, and gives a file without a game version the running game's version
  (see [Profiles and game versions](#profiles-and-game-versions)). A file it cannot read is skipped,
  logged and left as it is.

The active profile, world bindings and recorded mod lists stay in
`%APPDATA%\VintagestoryData\ModConfig\bettermods.json`, with a `.bak` of the last good save. If that
file exists but cannot be read (locked by another program, for example), or the `Profiles` folder
cannot be listed, BetterMods shows **"Not saving - config unreadable"** and writes nothing until it
can, so your profiles are never overwritten.

**Upgrading from an older BetterMods.** Older versions (up to 1.2.5, and 1.3.4 for 1.23) kept every
profile inside `bettermods.json`. The first time a newer version starts, it moves them into their
own files and keeps a copy of the old file as `ModConfig\bettermods.v6.bak`. Older versions read
profiles only from `bettermods.json`, so if you go back to one, it does not see the moved profiles
and starts a fresh one from the mods that are enabled. When you come forward again, the newer
version merges in any profile an older one wrote there (as a profile for the game version it is
running on), without overwriting an existing profile file.

### The list toolbar: filter, sort, switch all

Above the mod list, on the main-menu Mods screen and in the in-game dialog alike, sits one toolbar
row:

- **Filter box** - shows only the mods whose name or mod id contains what you type.
- **Sort button** - cycles **Name**, **Enabled first** and **Updates first**. It only changes the
  order on screen and is never saved.
- **Count** - "N of M on" for the viewed profile; while a filter is active, "K shown" comes first.
- **Master checkbox** - in line with the rows' own checkboxes, showing whether all, some or none of
  the shown mods are on. One click switches **every shown mod** in the viewed profile on (or off, when
  they all already are), with no confirmation - for example, filter `lib` and untick it to turn off
  only the matching mods. It follows the same rules as toggling one row.
  - It never touches BetterMods itself, the game's core mods or blocked mods.
  - Enabling uses the version each row already has selected, so it never needs a restart.

Under the toolbar, the **filter chips** - **All**, **Enabled**, **Disabled**, **Updates**,
**Code** and **Content**, each with its count - narrow the list further. One is selected at a time
(**All** shows everything), and it works on top of the filter box and the sort, so the master
checkbox then switches only what the chip leaves shown. **Enabled** and **Disabled** mean on or off
in the viewed profile; **Updates** means an update is on offer. Like the sort, the chip only changes
what is on screen: it is never saved and goes back to **All** when you open the screen again. On a
narrow window, chips that do not fit are left out.

The **status bar** along the bottom sums it up - for example "5 of 11 mods on", "2 updates available"
and "Profile 1 applied": the count is for the viewed profile, the profile named is the applied one. On
the Mods screen it has **Open Mods Folder** and **Reload Mods** at the right; in the in-game dialog,
**Close**.

### Sharing profiles: Export and Import

Send a friend your exact mod list, and they get the same mods at the same versions in one go.

- **Export profile** (under **Apply Profile** in the sidebar, on the Mods screen and in the in-game
  dialog) saves the profile you are viewing as a small text file in
  `%APPDATA%\VintagestoryData\ProfileExports\` and copies the same text to the clipboard. It lists
  the mods that are **on** in that profile, each at the version it uses. Game mods and BetterMods
  itself are left out. On the main menu the folder opens; in game the full path goes to chat.
  An existing file is never overwritten - a second export of the same name gets `-2`, `-3`, ...
- **Import profile** (main menu only, because it downloads) asks where the profile comes from:
  **Paste from clipboard**, one of the files in `ProfileExports` (click its name; **Open folder**
  is there to drop a file you received into it), or one of your profiles for another game version
  (see [Profiles and game versions](#profiles-and-game-versions)). You then name the new profile and
  see what will happen before anything changes:
  - mods you already have at that exact version are simply selected;
  - the others are **downloaded from the mod DB** at exactly that version and switched on in the
    new profile only - every other profile keeps what it has;
  - mods you have installed that are not in the file are **off** in the new profile;
  - game mods and BetterMods stay as they are.
- The import always creates a **new** profile and does not apply it - press **Apply Profile** when
  you want to play with it.
- A mod that cannot be installed at the version in the file (not on the mod DB, retracted, blocked,
  a download error) does not stop the import. When the downloads finish, BetterMods lists those mods
  with their mod DB page and the newest release it can find for your game version, and
  **Install latest** installs those into the new profile instead. Mods that are not on the mod DB
  at all stay listed so you can get them yourself.
- The file is plain JSON (`"format": "bettermods-profile"`). BetterMods reads only that shape and
  refuses anything else, oversized files (over 256 KB) included, with the reason.

### Profiles and game versions

Each profile belongs to the Vintage Story version it was made for, at major.minor: 1.22.3 and
1.22.7 share profiles, 1.22 and 1.23 do not. A profile made before BetterMods recorded this gets the
running game's version the first time BetterMods loads it. (If two game versions share one data
folder, the first to start with a BetterMods that records versions claims those old profiles.)

- **The sidebar shows only profiles for your game version**, on the Mods screen and in the in-game
  dialog. The others are hidden, not deleted, and are never applied here. If the mods set right now
  come from another version's profile (applied by the other install), the Mods screen says
  "Mods set by a 1.23 profile" until you apply one of yours.
- **Import profile > From another game version** lists those hidden profiles. Picking one warns
  that it was made for another version and creates a **copy** for yours; the original stays as it
  is for the other install. The copy is built from the mods installed here: what the original
  switched off stays off, other installed mods are on, and nothing is downloaded.
- **A file exported on another game version** gets the same warning when you import it.
- **After such a migration**, BetterMods looks up the new profile's mods on the mod DB. Where the
  version it uses is not tagged for your exact game version but another release is, it lists the
  mod with that release, and **Install latest** switches the new profile to it. Mods with no release tagged
  for your version are not offered anything. The status line also counts the mods with unmet
  dependencies - see [Fix dependencies](#fix-dependencies).
- **Starting a world bound to another version's profile** offers a copy for yours - see
  [Worlds remember their profile and mods](#worlds-remember-their-profile-and-mods).

## The in-game Mod Profiles dialog

The same Profiles sidebar, toolbar, filter chips, mod rows, version picker and **Apply Profile**,
inside a running world - so you never *need* the main menu. Bind a key to *Mod Profiles* under
**Settings > Controls** (none by default); that key opens and closes the dialog.

Next to the Mods screen it differs only where the game does: the top line has **Find New Mods** but
no Update all, the sidebar has no Import profile, a notice line above the list explains what toggling
and Apply Profile do (or gives the update hint or a restart notice instead), and the status bar ends
in **Close**. For the applied profile the sidebar says "changes take effect in
the next world". On a small screen the dialog uses the [classic layout](#profiles) (tabs and cards).

In game, toggling edits the viewed profile only (even the active one; BetterMods itself is shared by
every profile), and **Apply Profile takes
effect the next time you load a world** - mods cannot be unloaded from the world you are in. No
game restart is needed, except in the version case under
[Several versions of one mod](#several-versions-of-one-mod).

| | Main-menu Mods screen | In game |
|---|:---:|:---:|
| Create, rename, delete, switch profiles | yes | yes |
| Toggle mods, pick versions, Apply Profile | yes | yes (applies at next world load) |
| Filter, chips, sort, switch all shown mods | yes | yes |
| Row tooltips, update and `Retracted` badges | yes | yes |
| Update check | yes | yes |
| Download and install updates | yes | no - the status line points you to the main menu |
| Fix dependencies: switch on installed versions | yes | yes |
| Fix dependencies: download missing ones | yes | no |
| Purge unused versions | yes | no |
| Export profile (file + clipboard) | yes | yes |
| Import profile | yes | no - it downloads; use the main menu |
| Open mod page | yes | yes |
| Edit mod configs (Settings, Other configs) | yes | yes |
| Browse mods online | yes | yes |
| Install from the mod browser | yes | queued for the main menu |
| 1-click install from the mod DB website | queued; **Install selected** | queued for the main menu (chat notice) |
| Add Shortcut | yes | yes |
| Copy Steam launch options (Windows) | yes | yes |
| Prompt when starting a world with the wrong profile | yes | - |
| Offer to download a world's missing mods when it starts | yes | - |

### Mod rows

Each row of the mod list is redrawn as a **compact row**: the icon on the left; the name in bold
followed by its badges, over a second line with the authors and the first line of the description
(or the load error, in red); then a **`...`** button, the version and the on/off checkbox.

- **Badges** after the name, as many as fit: the mod's type (**Code**, **Content**, ...), **Core**
  for the game's own mods, a green **Update x.y.z** when an update is available (yellow
  **Update x.y.z (1.22)** for a release made for an older game version), **Updating...** or
  **Fixing...** while BetterMods works on the mod, **Retracted** in yellow when the release you
  have installed was retracted on the mod DB (the tooltip gives the DB's reason), and **For x.y.z**
  in yellow for a mod made for another game version - in place of the game's warning icon.
- **`...`** opens the row's menu: its actions as they apply, most important first - **Update to
  x.y.z** (**Update to x.y.z (1.22)**), **Fix dependencies** (marked **!**), **Settings** ([edit its
  config](#editing-mod-configs)), **Open mod page**, **Add Shortcut** and **[Copy Steam launch
  options](#starting-from-steam)** (BetterMods' own row only) and, last, **[Purge unused
  versions](#purge-unused-versions)** (Mods screen only). An entry that cannot be used right now is
  greyed out. A row with no actions has no `...`.
- **The version** is a drop-down (with an arrow) when there is another version to pick - see
  [Several versions of one mod](#several-versions-of-one-mod) - and plain grey text otherwise.
- **Hover a row** for details: name, mod id, version, type and side; authors, contributors and the
  description; then dependencies and any update, retraction, dependency or error detail.

  ![Mod tooltip: name, mod id, version and side on one line; authors; description; then dependencies, an update for an older game version and the retraction reason](docs/moddb/screenshots/05-tooltip.png)

**Classic cards.** In the [classic layout](#profiles) (small windows) each row is a taller
**fixed-height card** instead: icon on the left, title and version on top, a status line only when
there is a load error, and the actions as a row of buttons at the bottom. A **yellow triangle** next
to the version means an update is available, and **`(Retracted)`** follows a retracted release. On a
narrow window the mod page button goes first; the update button always stays.

If a game update means the rows can no longer be drawn safely, they stay vanilla and the update
and dependency information is added to the row text instead.

### Several versions of one mod

All installed versions of a mod share **one row**. Click its version (the one with the drop-down
arrow) and pick a version: it is switched on in the **viewed profile** and the others are switched off, so
each profile can use a different version. BetterMods is the exception: every profile shares one
version, whether you pick an installed one or download another.

**Every mod DB version.** For a mod the update check found on the mod DB, the drop-down also lists
every release the DB has for it - so a mod with only one version installed gets the drop-down too.
Newest first, installed and not-installed mixed: not-installed versions are greyed out with a
download symbol, and a release not tagged for your game version carries a hint such as **(1.22)**.
Clicking one downloads and installs that version (the others stay installed) and switches the
**viewed profile** to it, exactly like **Update**; a release for another game version asks first.
Long lists show your installed versions and the newest 10 others, plus **Show all N versions**.
Installing is main-menu only: in game, those versions are listed but clicking one only says
"install from the main menu". The list is fetched the first time you open a mod's drop-down.

![Two installed versions of one mod (classic card): the version drop-down open under the version label, the one in use ticked](docs/moddb/screenshots/03-version-dropdown.png)

![Version drop-down of a mod on the mod DB (classic card): the version in use ticked, another installed version in white, every other release greyed out with a download symbol and its game version, then Show all](docs/moddb/screenshots/10-version-dropdown-moddb.png)

**Restart notice.** The game cannot swap the code of a mod it has already loaded this session. If
the viewed profile points such a mod at a *different* version, BetterMods says so:

- Mods screen (above the list): **"Restart needed - version changed"**.
- In-game dialog: "Restart the game to use the new version of ...".

BetterMods has its own notice, such as "BetterMods updated - restart the game to use it." It can
appear right after a start with the hook, because BetterMods is already running. You must restart
before loading another world or server: see
[Updating or rolling back BetterMods](#updating-or-rolling-back-bettermods).

For other mods, the notice appears only in that case - never after a fresh launch, for a mod that is switched off, for
content-only mods, or for simply enabling or disabling mods.

### Update checking

BetterMods checks your installed mods against the official mod DB (**mods.vintagestory.at**) in the
background: once per session, the first time you open the Mods screen or the in-game dialog, and
again when you press **Reload Mods** or the status button. It never checks on a timer.

- **Exact game version only.** An update is offered only when the mod DB has a newer release
  **tagged for the exact game version you are running** (for example `1.23.0-pre.1`). It never moves
  a stable release onto a pre-release.
- **Releases for an older game version.** If a mod has nothing for your version, BetterMods also
  looks at the newest stable game version before yours (for example 1.22.7). Such a release gets a
  yellow **Update x.y.z (1.22)** badge, **Update to x.y.z (1.22)** in the row's `...` menu (a
  yellow button on a classic card) and an "untested" note in the tooltip. Clicking it **asks you
  first**, and it is **not included in Update all**.

  ![Classic cards with yellow update markers and Update to buttons: updates for an older game version show (1.22), an exact-version update does not, and a retracted release shows (Retracted)](docs/moddb/screenshots/04-update-and-retracted.png)

- **Status line** (on the "Installed mods" heading): "Checking for updates...", "N updates
  available" with an **Update all** button, "1 update only for game 1.22.7 - confirm on the card",
  "Update check failed" with **Retry**, or **"No newer releases for 1.23.0-pre.1"**. Few mods are
  tagged for a preview build yet, so BetterMods never claims you are "up to date".
- **Not checked:** the game's own core mods, mods whose `modinfo.json` failed to
  load, and anything inside the game's install folder.

![Tooltip of a mod with an update tagged for the exact game version: the green Update available line](docs/moddb/screenshots/08-tooltip-update.png)
*(Also Bannta you should go lookup what Semver is and what the numbers mean)*

**Installing** happens only when you click **Update to ...**, **Update all** or a greyed-out
version in the version drop-down, and only on the main menu:

- The new version is downloaded into your `Mods` folder **next to** the old one. **Old versions are
  never deleted** - they stay installed and in the version drop-down until you
  [purge them](#purge-unused-versions).
- **Only the viewed profile** switches to the new version. Every other profile keeps its version.
  BetterMods is the exception: every profile shares its version.
- Every download is checked:
  - **https only**, and only from the mod DB (`mods.vintagestory.at`) and its download server
    (`moddbcdn.vintagestory.at`) - also after any redirect;
  - saved under a temporary name and **verified before use**: it must be a valid zip whose
    `modinfo.json` names the exact mod id and version requested;
  - file names from the DB are checked, oversized downloads are refused, and **nothing is ever
    overwritten** - if a file of that name exists, the install stops;
  - retracted and blocklisted releases are never installed.

If an install fails, the status line says why and the row's tooltip keeps the reason.

### Updating or rolling back BetterMods

Update BetterMods, or pick another version on its row, from the main-menu Mods screen. A version
that needs a newer game than yours is refused. One made for an older game is not.

**After its version changes, you must restart the game:**

- **Until you restart, no new world or server can be loaded.** Reloading or reconnecting is refused
  too. A world that is already open stays open, and a chat line says why something was refused. (If a
  server sends you to another one, you still leave the first.)
- **At the main menu,** a popup offers **Quit game** or **Back**. Choosing the running version again
  in **Mods** removes the block.
- **There is no automatic restart.** Close the game, then start it the way you usually do, using the
  BetterMods shortcut if you have one.
- **The block is not a guarantee.** If one of its patches is missing (after a game update, for
  example), or BetterMods can't read the game state it needs, worlds start normally. Restart anyway.

**While BetterMods is being installed,** world starts may have to wait. If you are already in a
world, the install may not finish until you return to the main menu. If you quit before then, you
have to install it again. If you change your BetterMods choice while it waits, your choice is kept.

**If the versions already differ when the game starts,** restarting may not help. The popup gives
two options: choose the running version in **Mods**; or quit, start the game **without** the
BetterMods shortcut (or its launch command), load a world once, quit, then use the shortcut again.
The second may not work in every case.

**One-click install from the mod DB:**

- With BetterMods already running, the click goes into the
  [install queue](#the-install-queue-and-1-click-installs), whose **Install selected** installs BetterMods
  like an update from the Mods screen, restart notice included. What follows is about a click the
  game handles itself (one that starts the game).
- Close the game completely, then start it with the BetterMods shortcut (startup hook on). Without
  the hook, no mod code can run until a world loads.
- **Older releases, including 1.2.1, 1.2.2 and 1.3.2, have neither this block nor BetterMods' own
  restart notice.** After a one-click install from one of them, don't load a world before you have
  closed the game.
- **From 1.2.0, 1.3.0 and possibly some 1.2.1 builds:** their hook cannot unpack a new zip and may
  start the old version. After updating, do this instead: quit, start the game without the shortcut
  (or anything else that turns the hook on), load a world, quit, then use the shortcut. No shortcut
  yet? Click **Add Shortcut** before that last quit.

**Rolling back:** older versions follow their own profile rules. Some treat any disabled BetterMods
version as BetterMods being off, so their menu may not appear. Versions up to 1.2.5 (1.3.4 for 1.23)
do not see profiles stored in their own files - see
[Upgrading from an older BetterMods](#profiles).

**Multiplayer after choosing an older version:** if a newer copy is still installed, joining a
server can load no BetterMods at all. The game keeps only the newest copy, then finds that it is
turned off. Restarting doesn't help, and singleplayer isn't affected. The same load order applies to
other mods. This comes from the game's code and hasn't been tested on a real server. A suggested
workaround, also untested: with the game closed, move the newer zip out of your `Mods` folder.

### Browse mods online

The mod DB inside the game. BetterMods replaces vanilla's **Browse Online Mods** button (which
opened the website in your browser) with **Find New Mods**, at the right end of the "Installed mods"
line of the Mods screen (**Browse mods online** in the [classic layout](#profiles)). The in-game
dialog has the same button.

![Browse mods online: search box, sort and the side, type, tags, show and game version filters, then each mod's logo, name, author, summary and downloads, a page at a time](docs/moddb/screenshots/11-moddb-browser-list.png)

- **The list** shows every mod on the mod DB as a card: its logo in a frame, name, author, summary
  and download count; **[installed]** marks the ones you have.
  - **Search** matches names, authors, summaries, mod ids and tags (every word must match).
  - **Sort:** Trending (the default, as on the website), Downloads, Follows, Updated, Comments or
    Name.
  - **Filters:** side, type, tags (any of those picked), **Installed only** or **Has update only**,
    and **Compatible only** - mods with a release for your game version. **Clear filters** resets
    them all.
  - The list is loaded once per session; **Refresh** loads it again.
- **Click a mod** for its page: author, downloads and follows, and the description with its
  pictures, plus a **Contents** list of its headings to jump to. Click the author's name (here or in
  the list) to list only their mods. **Open mod page** or **Engage In Mod Drama** opens the mod's
  page in your browser - that is where its comments are - with the same trust question as the
  mod list's Open mod page. Other links keep the game's normal confirmation.

  ![A mod's page in the browser: author, downloads, follows and Engage In Mod Drama, the Contents list beside the description and its pictures, the version drop-down with Install, and Open mod page](docs/moddb/screenshots/12-moddb-browser-detail.png)
- **Install** (the bold button): choose a version from the drop-down. The newest release for your game version (or the
  closest one) is preselected; the others show the game version they are for, or "untested", and
  installing one of those asks first. With more than one profile, BetterMods asks which profile
  switches the mod on (**Add to current** picks the one you are viewing); every other profile keeps
  what it has. Downloads get the same checks as updates.
- **In game,** nothing can be installed while a world is open, so the button is **Queue install**.
  It goes into the [install queue](#the-install-queue-and-1-click-installs): back on the main menu,
  the Mods screen shows **Install N queued**.
- Pictures load only from the mod DB and from GitHub; a picture hosted anywhere else shows as a link
  instead (see [Network use](#network-use)).

### The install queue and 1-click installs

The mod DB website's **1-click install** buttons go into a queue instead of being installed one by
one. In vanilla each click leaves the world you are in, and a second click replaces the first.

- **In a world,** a click never leaves it: the chat says *Queued &lt;mod&gt; for install (N pending)*.
  The in-game browser's **Queue install** adds to the same queue.
- **On the main menu,** a click opens the Mods screen (from the home screen or a sidebar screen) and
  the queue on top of it. With something half done on screen - a question, a form - the click is only
  queued, and the Mods screen's status line says so.
- **The queue** (**Install N queued** on the Mods screen) shows every queued mod as a card, like
  the Mods screen's: its logo, name, version (or "newest for &lt;your game version&gt;" when the link
  named none) and where it stands, with a checkbox at the right. Everything starts ticked; untick a
  mod you changed your mind about and it dims. **Clear** empties the queue, **Back** returns to the
  Mods screen.
- **Install selected (N)** first drops the unticked mods from the queue, then asks the mod DB which
  exact release each ticked entry means, skips a mod already installed at that version, and installs
  the rest with the same checks as updates, into the profile you are viewing (switched on there;
  every other profile keeps what it has). Then it runs [Fix dependencies](#fix-dependencies) for
  each new mod, so missing dependencies are downloaded too. Progress and errors show on each card.
  When everything installed (or was skipped), the queue closes by itself once any dependency
  question is answered: the Mods screen reloads with the new mods in it, and its status line sums
  the run up. A mod that fails keeps the queue open: it stays in the queue with the reason in red
  (installed and skipped mods are listed below it until the next install or **Clear**), and the
  next **Install selected** tries it again.
- One entry per mod: clicking another version of a queued mod replaces it (ticked again if you had
  unticked it).
- The queue lasts until you quit the game.

### Open mod page and trusted links

BECUASE I DON'T WANT TO HIT CONFIRM EVERY TIME 

**Open mod page** is in the `...` menu (a button on a classic card) of every mod the update check
found on the mod DB. It looks up the page (once per mod per session) and opens it in your browser. The first time, BetterMods asks:
**Cancel**, **Always trust mods.vintagestory.at**, or **Open**. Trust applies only to the mod page
links BetterMods builds itself; every other link keeps the game's normal confirmation.

To undo "Always trust", remove the site from **Sites opened without asking** in
[BetterMods' own settings](#bettermods-own-settings). It works at once.

### Fix dependencies

When a mod that is **switched on in the viewed profile** has a dependency that is missing, switched
off or too old, its row's `...` menu gets **Fix dependencies** (a yellow button on a classic card)
and the tooltip lists each problem (for example "configlib 1.10.0 or newer: not installed").

Clicking it, for the **viewed profile only** (except BetterMods, which every profile shares):

1. **Uses what you already have** - switches on the newest installed version that satisfies the
   requirement.
2. **Downloads what is missing** (main menu only) - the newest release for your game version or,
   after asking you, one for the older game version. Same safety checks as updates; other profiles
   are not changed.
3. **Follows the chain** - a newly installed dependency's own dependencies are fixed too (up to a
   sensible depth).

Anything it could not do - nothing on the DB, nothing new enough, blocked, declined, a failed
download, or (in game) a dependency that has to be downloaded - is listed in the status line, the
row's tooltip and the log. Nothing is half-done silently.

It does **not** fix requirements on the game itself (`game`, `survival`, `creative` or other core
mods). Those are shown in the tooltip - for example "this game provides 1.23.0-pre.1 (cannot be
fixed here)", or a core mod switched off in this profile - and left to you.

### Purge unused versions

Updates keep every old version, so they pile up. **Purge unused versions**, the last entry of a mod
row's `...` menu on the main-menu Mods screen (not on [classic cards](#mod-rows)), removes the
installed versions of that mod that nothing uses. Only mods installed in your data folder's `Mods`
folder count: a copy anywhere else (an `--addModPath` folder, the game's own folder, a read-only file)
is ignored - never removed, and never counted as a version or a duplicate.

If the mod is switched **on** in at least one profile (profiles kept for other game versions count
too) or in the game's own current settings, a version counts as **used** when:

- a profile or the game's settings with the mod on use it - the newest version switched on there. A
  profile with the mod **off** uses no version at all;
- the game has it loaded this session, or the row shows it while the mod is on in the profile you
  are looking at.

If the mod is switched **off everywhere** - in every profile and in the game's settings - nothing uses
it, not even the copy loaded this session or the version the row shows, and purging **uninstalls** it:
every copy in the `Mods` folder goes. The question says so plainly (*Uninstall Teepee?* - "This
removes all 3 installed copies - the mod will be uninstalled") and its button reads **Uninstall**.

A world does **not** keep a version: if a world last loaded with a version that is purged, starting
that world [offers to download it again](#missing-mods-when-you-start-a-world) - unless a newer
version of the mod is installed by then.

The same version installed twice counts once: the extra copies go and one stays. Nothing is purged
while mods are being installed. Once a version is gone - no copy of it left anywhere the game loads
mods from - its "switched off" entries are removed too, from the game's settings and from every
profile, so they do not pile up; after an uninstall no entry for any of its versions is left. A bare
"switched off" entry for the mod (its id with no version, which older BetterMods wrote and the game's
own Mods screen can neither show nor clear) does not survive a purge either: it becomes one entry per
version that is left, so those stay off, and goes when none is left. The question and the "nothing
to purge" note say what keeps each version that stays (a profile, the game's settings, this session).

It asks first and lists every version and file that will go. On **Windows** they go to the
**Recycle Bin**; on Linux and macOS they are **deleted permanently**, and the question says so. A
copy that is in use (a mod loaded this session) is left alone - restart the game and purge again.

When it works there is no second window: the status line says what was purged and the mod list
reloads. "Nothing to purge" (and why), "not now, mods are being installed" and a mod that cannot be
purged show as a short note in the bottom-right corner for a few seconds. Only a **problem** - a copy
that could not be removed (in use, locked, access denied), or a purge that could not run at all - shows
a red notification there, such as *Purge: 1 of 3 copies could not be removed*. It stays for about ten
seconds (longer while the pointer is on it); its **x** or a right click dismisses it. **Click it** for
the purge's log: every step, with the errors and warnings marked in red, each failed file with its
path and reason. **Copy error** puts the errors and the lines before them on the clipboard as plain
text (for a bug report), **Open log file** opens the game's `client-main.log`, and **Close** goes back.

**BetterMods itself:** old copies can be purged; the running copy is always kept. Besides the versions
in use as above, two copies of BetterMods always stay: the one this session is running from (*1.2.7 -
running now* in the question) and the one the next start will load. BetterMods never uninstalls
itself: if a purge would leave no copy of it in the `Mods` folder, it refuses with an error instead.
Its old versions' "switched off" entries go from the game's settings and every profile, as for any
other mod.

Not offered for core mods, the game's bundled mods or a mod that
[loaded early](#other-mods-can-load-early-too) this session.

### Core-mod protection

Switching off a core mod (`game`, `survival`, `creative` and the like) asks for confirmation first,
with the game's own warning - on the Mods screen and in the in-game dialog alike. Switching one back
on never asks.

### Mod licenses

A mod can ask you to accept its license. BetterMods then shows the text, page by page, with **Accept** and
**Decline** - once per license, and again when that mod's license changes. Mods that declare no license
never ask.

- **When:** before BetterMods installs such a mod, before you switch it on or apply a profile that has
  it on, and when the game starts, a world starts or you join a server with one you have not answered
  yet - for example a zip you copied into the Mods folder.
- **Two texts:** some mods add an end user license agreement. The window has a button for each text, and
  **Accept** becomes active once you have opened both.
- **Language:** the texts show in the game's language by themselves when the mod comes with that translation, otherwise
  in English. Your acceptance is for the English text.
- **Decline** leaves the mod uninstalled or switched off. Mods that need it are switched off as well, since
  the game would not start a world without it; the window names them first. When joining a server it means
  not joining.
- **Closing the window** accepts nothing. **Not now** at game start leaves the mod on and asks again later.
- **What is kept:** what you accepted, when and in which language you saw it, in `ModConfig\BetterMods\license-acceptances.json` on your
  computer. It is never sent anywhere. Delete the file to be asked again.
- **For mod authors:** how to declare a license and add translations, and how your mod can ask whether it was accepted, is in
  [docs/LICENSE-PROMPTS.md](docs/LICENSE-PROMPTS.md).

## Editing mod configs

Most mods keep their settings in a JSON file in `%APPDATA%\VintagestoryData\ModConfig\`. BetterMods
lets you edit those files from the game, on the main menu and in game alike.

- **Settings** in a mod's **`...`** menu (a button on a [classic card](#mod-rows)) opens that mod's
  files. It is there only when the mod has a config file - most mods write theirs the first time a
  world loads them. On BetterMods' own card it opens
  [BetterMods' own settings](#bettermods-own-settings).
- **Other configs**, on the "Installed mods" line, opens the files no installed mod claims. It is
  there only when there are any.
- Which files are a mod's: the ones the mod names itself (see
  [For mod authors](#for-mod-authors-describing-your-config) below), else the ones whose name
  matches its mod id (`mymod.json`, `mymod-client.json`, `mymodconfig.json`, ...). Every `.json`
  directly in `ModConfig` is offered except BetterMods' own `bettermods.json`; files over 8 MB are
  not opened.

**The editor** shows the mod's name, the file (a drop-down when the mod has several), and one row per
value: the name on the left, a control on the right.

| Value in the file | Control |
|---|---|
| `true` / `false` | switch |
| a number | number field - or a slider, when the mod gives a range |
| text | text field |
| a list of plain values (all text, all numbers or all true/false) | comma-separated field: `a, b, c` |
| any other list, an object, `null` | the JSON text itself |

Nested objects get their own headed sections. Hover a value's name for its description and default,
when the mod gives them; **Reset** puts a value back to that default. A mod that does not describe its
config still gets every value, with the note "This mod does not describe these settings; every value
is shown as found in the file."

**Saving.** **Save** writes the file on show (edits to the other files are kept until you save them
too); **Cancel** closes without saving.

- **Nothing invalid is written.** Every changed value is checked first: a fraction where the file has
  a whole number (numbers always take a dot as the decimal point, whatever your language), a number outside
  the mod's range, JSON that does not parse - any one of them, and nothing is saved; the reason shows
  under the value.
- **Types stay as they are.** A whole number stays a whole number, text stays text, a list stays a
  list - so the mod can still read its file.
- **Only your changes are written,** into the file as it is on disk at that moment, so a change the
  mod made since you opened the editor survives. Keys the editor does not show and the key order are
  kept; the file is written indented, the way the game writes configs.
- **Comments.** The game's JSON reader cannot keep a comment that sits between settings. If saving
  would remove any, the editor asks first ("Remove comments?").
- **Safe write.** The new file is written next to the old one and swapped in, so the file is never
  half-written; a failed save leaves it as it was. No backup copy is kept.
- **When it takes effect:** "Saved. Changes take effect the next time a world loads." - unless the
  mod says it re-reads the file while running, then "Saved. This mod applies the changes while it
  runs." BetterMods never reloads a mod itself.
- A file that is not valid JSON, or not a JSON object, cannot be edited: the editor says why and
  offers no Save.
- **In game on a multiplayer server,** settings the mod marks as server-side are shown but not
  editable ("Server setting: edit it on the server") - the server reads its own copy.

### BetterMods' own settings

**Settings** in the **`...`** menu of BetterMods' own card (a button on a classic card), on the main
menu and in game. Same editor, but it shows these options instead of a file:

| Option | Default | What it does |
|---|---|---|
| **Allow other mods to load early** | on | [Other mods can load early too](#other-mods-can-load-early-too) |
| **Sites opened without asking** | none | The sites you chose ["Always trust"](#open-mod-page-and-trusted-links) for, comma-separated. Add or remove them here, for example `mods.vintagestory.at` |
| **Record diagnostics** | off | [Diagnostics](#diagnostics) recording; the same setting as the icon on the card |
| **Disk space limit (MB)** | 50 | The most the recordings may use, 5 to 10240; the oldest go first |
| **Slow call limit (ms)** | 50 | From how long a call into a mod is recorded as slow, 1 to 60000 |
| **Record hardware details** | on | Adds the OS, CPU, memory and graphics card to a recording |

The site list works at once, everything else from the next game start; a recording that is running is
not touched. The options are stored in `ModConfig\bettermods.json` with the rest of BetterMods' data,
which the editor neither shows nor changes. There is no tab for them in the Settings window.

### Mod tabs in the Settings window

The game's own **Settings** window (main menu, and **Settings** in the in-game menu) gets one tab per
installed mod that has settings, after Graphics, Mouse, Controls, Accessibility, Sounds and Interface
(and Developer). Each tab is the same editor as the card's **Settings**, showing that mod's files.

- **Which mods get a tab:** a mod whose config file BetterMods can find - one its
  `bettermods-config.json` names, the `"file"` of its ConfigLib `configlib-patches.json`, a file named
  after its mod id (the same rule as above), or the files in a `ModConfig` folder named after its mod
  id (`ModConfig\mymod\*.json`, one level down). A mod with nothing found gets no tab.
- **Guessed tabs are marked.** When every file of a tab was matched by its name only, the tab reads
  `Mod name (?)`; inside, a yellow line names the guessed files - they might belong to another mod.
- **ConfigLib mods** get ConfigLib's labels, help, ranges, allowed values and defaults for their JSON
  file (labels that are lang keys show the setting's key in the main menu, where a mod's translations
  are not loaded). ConfigLib's YAML mode (`ModConfig\<domain>.yaml`) is **not** shown or edited:
  such a mod gets a tab only if it also has a JSON file.
- **Many mods:** tabs that do not fit on the row are paged - **<** and **>** at either end of the
  mod tabs step through them. In game the Back button stays at the end of the row.
- **Save** writes the file; **Revert** forgets your unsaved edits and reads the file again. Switching
  to another tab keeps unsaved edits until the window is closed. The "takes effect" message and the
  server-side rule are the same as above.

### For mod authors: describing your config

The editor works with any config, but a `bettermods-config.json` in your mod (at its root, next to
`modinfo.json`, or at `assets/<modid>/config/`) gives your settings titles, help text, ranges,
sliders, dropdowns, headings, defaults and hidden values, and claims your file whatever it is called.
You need no reference to BetterMods, and the game ignores the file.

```json
{
  "format": 1,
  "configs": [
    {
      "file": "mymod.json",
      "settings": [
        { "heading": "General" },
        { "path": "Radius", "title": "Search radius", "min": 1, "max": 32, "step": 1, "default": 8 },
        { "path": "Mode", "options": ["Off", "Sparse", "Dense"] },
        { "path": "Loot.Copper", "description": "Chance per block, 0 to 1." }
      ]
    }
  ]
}
```

Values you leave out are still shown, under **Other**. Problems in the file are skipped and logged
to `client-main.log` (`[BetterMods] Config editor: ...`). The full format - paths, options,
controls, `side` and `applies`, and how files are matched - is in
[docs/CONFIG-EDITOR.md](docs/CONFIG-EDITOR.md), with a JSON Schema in
[docs/bettermods-config.schema.json](docs/bettermods-config.schema.json).

## Worlds remember their profile and mods

**Singleplayer only.** Every time you start one of your singleplayer worlds, BetterMods binds it to
the active profile and, once it has loaded, records which mods it actually loaded with. On a
multiplayer server none of this happens: no binding, no recorded mod list, no chat notice.

**When you start a world**, BetterMods shows one prompt before it loads - after the
[offer to restore missing mods](#missing-mods-when-you-start-a-world), if that came first - but only if:

- mods this world loaded with last time are **not enabled** in the active profile (listed by name);
- **another profile matches this world exactly** - it enables exactly the mods the world last loaded
  with; or
- the world is **bound to a different profile** than the active one, including a profile for
  another game version; or
- the mods set right now come from **a profile for another game version** (the other install
  applied it). This one is asked for new worlds too.

Version differences and extra mods never raise the prompt on their own (a newer version usually
loads fine, and adding mods is normal), but they are listed if it appears anyway. If the active
profile already matches the world exactly, nothing is asked - unless the mods set right now come
from another game version's profile. These checks ignore BetterMods itself.

| Button | What it does |
|---|---|
| **Switch to `<profile>`** | Applies the suggested profile (the exact match, or the bound profile), then starts the world. |
| **Copy for `<x.y>`** | Only when the world is bound to a profile for another game version and no profile for yours is suggested. Copies that profile for your version from the mods installed here (nothing is downloaded, the original is not changed), applies the copy, starts the world and binds it to the copy. If the copy cannot be made, the world is not started and BetterMods says why. |
| **Play with `<profile>`** | Starts the world as it is and rebinds it to the active profile, so you are not asked again. If the mods set right now come from another game version's profile, it applies the active profile first. |
| **Cancel** (or Esc) | Back to the world list. |

**World list tooltip.** Hover a world on the singleplayer list to see its profile (with its game
version, when it is for another one), the mods it last loaded with, and a note if the active profile
would leave some of them off.

![Singleplayer world list: hovering a world shows, at the bottom of its tooltip, the BetterMods profile it is bound to and the mods it last loaded with](docs/moddb/screenshots/06-world-list-tooltip.png)

**Copied worlds.** A small record of the bound profile and mod list is also stored inside the save
file, so it travels with a world you copy to another computer - which is also how its missing mods
can be offered there. BetterMods never writes that record into a save that is read-only, about to be
upgraded by the game, or being repaired.

**Without the startup hook**, the first singleplayer world of the session starts before BetterMods
is running, so no prompt can appear. Once that world has loaded, BetterMods posts a `[BetterMods]`
chat line if something did not match and suggests restarting the world from the main menu to be
offered the switch.

### Missing mods when you start a world

If a world last loaded with a mod version that is **no longer installed** - you purged it, deleted
the file, or copied the world from another computer - BetterMods asks before the world starts, and
lists each such mod with its name and version. A mod is not listed when a **newer version** of it is
installed (that one is used instead), nor for the game's own mods or BetterMods itself.

| Button | What it does |
|---|---|
| **Download and play** | Downloads exactly those versions from the mod DB, switches them on in the world's profile (the one it is bound to, else the active one), fixes their dependencies, then starts the world. A progress window shows what is happening. |
| **Play anyway** | Starts the world without them, as the game would. |
| **Cancel** (or Esc) | Back to the world list. |

If anything cannot be restored - you are offline, the release was retracted or is not on the mod DB,
a download failed - the world is **not** started: a red notification (click it for the log) and a
window saying what is missing offer **Play anyway** or **Cancel**. A restored mod needs no restart,
unless this session already loaded another version of it; then BetterMods says so before you play.
The profile check above runs after this, on the mods as they are then; a mod you chose to play
without is not asked about again.

## Diagnostics

Is a mod slowing the game down or throwing errors? BetterMods can record every launch and show it
as a report in your browser. **Off by default**, and **nothing leaves your computer**: nothing is
uploaded, and the report page has no network access.

![The Mods screen's status bar: Diagnostics beside Open Mods Folder](docs/moddb/screenshots/18-diagnostics-button.png)

- **Turn it on:** click **Diagnostics** on the main-menu Mods screen (the status bar; the header row
  in the classic layout) and choose **Turn on**. Recording starts with the next game launch. Once it
  is on, or once there is recorded data, the same button opens the report. Its tooltip says which
  of these applies, and shows the data folder and the size cap.
- **What it records, per launch:** the time each mod's tick listeners and delayed callbacks take,
  client and singleplayer server, per minute; calls of 50 ms or more (you can change that) and exceptions that escape a
  mod's tick listener, callback or loader phase; each world join, mod system phase by phase; frame
  rate and frame times; CPU, memory and garbage collection; the game log (never chat, audit, debug or
  worldgen lines); BetterMods' own mod DB requests; mods and profiles that changed since the previous
  join; and the OS, CPU, RAM and GPU. Worlds are recorded only as a hashed id, never by name or path.
- **Where:** `ModConfig\BetterMods\Diagnostics\`, gzipped, at most 50 MB unless you change it, oldest first out. Detailed
  files are kept 7 days, hourly summaries 365 days.
- **Open the report:** the **Diagnostics** button, or **Open report** in the in-game Mod Performance
  window (below). It refreshes the data, the last seconds included, and opens
  `diagnostics-viewer.html` in your default browser. Its tabs: **Overview**, **Performance** (tick
  time per mod over time), **Startup** (world joins as a timeline, two compared), **Failures**,
  **Slow calls**, **Logs**, **Dependencies** (BetterMods' mod DB requests), **Counters** (CPU, memory,
  GC, threads, FPS, frame time, chunks, entities) and **Sessions** (one row per launch, two compared).
- **Settings:** on or off, the size cap, the slow call limit and whether to record hardware details are
  in [BetterMods' own settings](#bettermods-own-settings); read once per launch. In
  `ModConfig\bettermods.json` they are the object `Diagnostics`: `Enabled`, `MaxDiskMB` (5-10240),
  `SlowCallMs` (1-60000) and `RecordHardware`.

![The report's Overview: totals for the range, and the mods with the most tick time](docs/moddb/screenshots/13-diagnostics-overview.png)

**The Mod Performance window** (in game) shows the same costs live, with or without recording: bind
a key to **Mod Performance** under **Settings > Controls** (none by default). **Ticks** lists each
mod's tick listeners and delayed callbacks, client and server: ms per second over the last 10 s,
total, calls and longest call. **Startup** and **Systems** show the last world join per mod and per
mod system. It times ticks only while it is open, and delayed callbacks only when they were
registered while it was open. Time spent inside another mod's Harmony patch is
counted under the method it patches.

The file format, for anyone writing their own reader, is [docs/DIAGNOSTICS-FORMAT.md](docs/DIAGNOSTICS-FORMAT.md).

## Saved playstyles (Accepted feature creep)

> **Accepted feature creep.** This has nothing to do with mod profiles. It lives in BetterMods
> because I'm lazy, and a separate mod just for two buttons on one screen was not worth it.

On **Create New World**, the **Select A Playstyle** row gets two buttons at its right end:
**Save playstyle** and **Delete playstyle** (just **Save** and **Delete** when the window is narrow).

![Create New World with Save playstyle and Delete playstyle on the Select A Playstyle row, the built-in playstyles, and a saved playstyle "Basic" tagged Custom with the line "Based on Standard, world height 256."](docs/moddb/screenshots/09-saved-playstyles.png)

- **Save playstyle** asks for a name (and an optional description) and saves the selected
  playstyle, everything you changed under **Customize**, and the world height. The **seed and world
  name are never saved.** It then appears in the playstyle list every time you create a world, and
  in the Customize screen's playstyle dropdown. Saving over an existing name asks first.
- **Delete playstyle** deletes the selected saved playstyle, after asking. It is disabled for the
  game's own playstyles, for playstyles other mods define in their `worldconfig.json`, and for files
  a mod marked read-only.
- **In the list**, a saved playstyle shows its name, its description, a line such as "Based on
  Standard, world height 256.", and a tag at the top right: **Custom** for your own,
  **By `<author>`** (or **From a mod** with no author) for a read-only file a mod supplied, or
  **Unavailable** when it cannot be used.
- **Picking one** applies all of its settings and its world height, clearing anything you
  customized before. Picking a normal playstyle afterwards puts the height back to 256.
- **Worlds stay vanilla.** The world is created as the *base* playstyle (for example "Survive and
  Build") with the saved settings applied in full. Nothing in it refers to BetterMods; it loads and
  lists the same without it, and the world list shows the base playstyle's name.
- **Missing pieces.** If the base playstyle is not installed (its mod is disabled or removed), the
  entry stays in the list, greyed out, tagged *Unavailable* with the reason, and cannot be picked.
  That is the only thing that blocks an entry. Settings it cannot use - for mods that are not
  installed, ones no installed mod defines, or invalid values - are skipped and the entry still
  loads; hover it to see what was skipped ("2 settings ignored: mod X not installed").

Like everything on the main menu, the buttons need a world loaded once or the
[startup hook](#loading-at-startup-the-startup-hook).

### For mod authors: the `.vsplaystyle` format

Any mod (or player) can add playstyles to that list by writing files into one folder:

- **Folder:** `<data path>\Playstyles\` - `%APPDATA%\VintagestoryData\Playstyles\` on Windows; it
  follows `--dataPath`. From a mod, `api.GetOrCreateDataPath("Playstyles")` returns exactly this
  folder.
- **File:** `<name>.vsplaystyle`, directly in that folder (no subfolders), UTF-8 JSON. The file name
  may only use `A-Z a-z 0-9 _ -`, 1-128 characters.

```json
{
  "format": "vsplaystyle",
  "name": "Hardcore Survival",
  "description": "Survive and Build with one life and harsh winters.",
  "basePlaystyle": "surviveandbuild",
  "worldHeight": 320,
  "worldConfig": { "playerlives": "1", "harshWinters": "true", "graceTimer": "0" },
  "readOnly": false,
  "author": ""
}
```

| Field | Meaning |
|---|---|
| `format` | Optional type marker, `"vsplaystyle"`. BetterMods writes it but never checks it - the `.vsplaystyle` extension is what counts. |
| `name`, `description` | Shown in the list, any script; up to 60 and 200 characters. Characters beyond U+FFFF (emoji) show as `?`. |
| `basePlaystyle` | Required. Code of a real playstyle (`surviveandbuild`, `exploration`, `wildernesssurvival`, `creativebuilding`, or one a mod defines). The world is created as this playstyle. |
| `worldHeight` | Optional, default 256. Rounded to the Customize slider: 128-512 in steps of 64 (128-2048 for `creativebuilding`). |
| `worldConfig` | Sparse overrides on top of the base playstyle, keyed by world-config attribute code - the same keys and values as a `worldconfig.json` playstyle. Strings, numbers or booleans. |
| `settingMods` | Optional: attribute code -> mod id. Only used to explain skipped keys ("mod X not installed"). BetterMods writes it. |
| `readOnly` | `true` for files your mod supplies: BetterMods never deletes or overwrites them, and Delete is disabled for them. |
| `author` | Informational. A read-only file's tag is `By <author>`, or "From a mod" when `author` is empty. |

There is **no version number** to match. Any other field - including the `formatVersion`,
`gameVersion` and `createdBy` that older BetterMods versions wrote - is ignored, so those files keep
loading unchanged.

Effective settings: every attribute's default, overridden by the base playstyle's `worldConfig`,
overridden by the file's `worldConfig`.

**Validation.** The files are **data only** - nothing in them is executed, and they are read as
plain JSON with no type handling.

- At most 200 files of at most 64 KB each are read.
- A file that is not valid JSON, has no `basePlaystyle` (or names another saved playstyle as its
  base) or has a bad file name is skipped and logged. Nothing else keeps a file out of the list.
- A `basePlaystyle` that is not installed lists the entry as *Unavailable* with the reason.
- Each `worldConfig` value is checked against the attribute's own data type: numbers are clamped to
  its min/max, a dropdown value must be one of its allowed values, and text may not contain `<` or
  `>`. A rejected value keeps the base playstyle's value. Keys no installed mod defines, and values
  that are not a string, number or boolean, are skipped. **The entry still loads either way**: its
  tooltip says how many settings were skipped, and the log names each one.
- Two files whose names differ only in case both load; the later one's code gets `-2`.

## Multiplayer

BetterMods is **client-only** (`requiredOnServer: false`): servers do not need it, do not see it,
and it works on any server.

- What a server makes you load is up to the server and the game's own mod download screen.
  Profiles decide only what *your* client has enabled.
- If one of those mods [asks you to accept its license](#mod-licenses), you are asked before you join.
- The in-game dialog works while connected; changes apply the next time you load a world or join.
- **World binding is singleplayer only.** On a server BetterMods binds no profile, records no mod
  list and posts no chat notices; the world-start prompt only appears for your own singleplayer
  worlds.

## Network use

BetterMods contacts the mod DB configured in the game (by default `https://mods.vintagestory.at`)
and its download server (`moddbcdn.vintagestory.at`) - and, only for pictures in
[Browse mods online](#browse-mods-online), GitHub:

| When | What is sent / fetched |
|---|---|
| First time per session you open the Mods screen or the in-game dialog; Reload Mods; the status button | The update check: your game version and the ids and versions of your installed mods (core mods excluded), plus the DB's list of game versions. |
| You click **Open mod page** | One lookup of that mod's page address (cached for the session). |
| You first open a mod's version drop-down (mods found on the mod DB only) | One request for that mod's list of releases (cached for the session). |
| You open **Browse mods online** | The mod DB's list of mods (once per session, again on **Refresh**). With **Compatible only**, the DB's list of game versions and the list narrowed to yours. |
| The browser shows a mod, or you open one | Its logo (from the mod DB's download server); for an opened mod, its details and description, and the pictures in it. Pictures load only from the mod DB and from GitHub (`*.githubusercontent.com`, and `github.com` attachment links; no `.svg` from GitHub). A picture anywhere else is shown as a link instead. |
| You click **Update**, **Update all**, **Fix dependencies**, a not-installed version in the drop-down, **Install** in the browser, **Import profile**, or **Download and play** when a world misses mods | Downloads of the releases you chose. If Import profile cannot install a mod at its exact version, one lookup per such mod for its newest release. |
| You open the install queue, or click its **Install selected** | For a mod queued by a 1-click link, one lookup of its name and logo. On Install selected, one lookup of the queued mods' releases, then their downloads and those of their missing dependencies. |

Nothing else: no telemetry, no other sites. Opening a mod page or a link hands the address to your
browser.

## Safety and fallbacks

- **A game update that breaks a patch** turns that part back into vanilla behaviour instead of
  crashing. Each patch checks its target first and is skipped if it is gone; the row redraw is
  all-or-nothing, so you get either BetterMods' rows or plain vanilla ones. If the mod manager
  layout cannot be built, the screen keeps the classic one.
- **Errors are logged, never thrown into the menu.** If the Mods screen cannot be decorated, it
  stays vanilla.
- **Other mods removing patches.** Some mods remove every Harmony patch in the game when you leave
  a world. BetterMods notices and puts its own back.
- **Turning BetterMods off** in the mod manager fully disables it from the next launch - even when
  you start the game through the startup-hook shortcut.
- **Your profiles are protected:** an unreadable `bettermods.json` is never overwritten, and a
  damaged one is kept as `bettermods.json.corrupt` while the last good `.bak` is used. A profile file
  that cannot be read is skipped and left as it is, every profile file is written atomically, and a
  deleted profile's file is renamed, never removed.

## Where BetterMods keeps its data

All under `%APPDATA%\VintagestoryData\` on Windows (or your `--dataPath` folder):

| Path | What |
|---|---|
| `ModConfig\bettermods.json` (+ `.bak`) | The active profile, world bindings and recorded mod lists, and [BetterMods' own settings](#bettermods-own-settings) (`AllowEarlyLoad`, `TrustedLinkHosts`, `Diagnostics`) |
| `ModConfig\BetterMods\Profiles\*.json` | One file per profile; a deleted one is kept as `*.json.deleted` |
| `ModConfig\bettermods.v6.bak` | A copy of `bettermods.json` from before its profiles moved into their own files (made once) |
| `ModConfig\BetterMods\license-acceptances.json` | The [mod licenses](#mod-licenses) you accepted |
| `ModConfig\BetterMods\BetterModsHook.dll` | The startup hook (written by BetterMods itself) |
| `ModConfig\BetterMods\Diagnostics\` | [Diagnostics](#diagnostics) recordings and the report page - only once you turn recording on |
| `Mods\` | Updates and dependencies BetterMods downloads, next to your other mods |
| `Logs\bettermods-hook.log` | The startup hook's own log |
| Each singleplayer save (`Saves\*.vcdbs`) | A small record of its bound profile and mod list |
| `Playstyles\*.vsplaystyle` | Saved playstyles (yours, and any other mod's) - created the first time you save one |
| `ProfileExports\*.json` | Exported profiles, and the files Import profile lists - created the first time you export |
| Desktop: `Vintage Story (BetterMods)` | The shortcut, if you made one |

## Uninstalling

1. Remove the BetterMods zip (or folder) from your mods folder. The game keeps booting with the last
   profile you applied - that is just the game's own enabled/disabled setting.
2. Optionally, with the game closed, delete the `Vintage Story (BetterMods)` desktop shortcut,
   `ModConfig\BetterMods\` (your profiles are in it too) and `ModConfig\bettermods.json`.

Leaving the hook file and shortcut behind is harmless: the hook finds no BetterMods, writes one line
to its log, and the game starts normally.

## Known limitations

- **Main menu needs a world load or the startup hook** - without the hook, the Mods screen is
  vanilla until you have loaded a world once that session.
- **Zip install + hook:** the very first install still needs one world load, because the hook only
  exists once BetterMods has run. After that, the hook unpacks a new or updated BetterMods zip
  itself (into the same cache folder the game would use), so the first launch after an update
  already has the profiles. Some older hooks cannot unpack it - see
  [Updating or rolling back BetterMods](#updating-or-rolling-back-bettermods). Folder installs of
  BetterMods have no gap.
- **In game, Apply Profile waits for the next world load** - mods cannot be unloaded from a running
  world.
- **Changing the version of a mod already used this session needs a game restart.**
- **Downloads only from the main menu** - the in-game dialog reports updates but cannot install them,
  and the in-game mod browser and 1-click links queue their installs for the main menu.
- **Mods added while the game is running** appear only after **Reload Mods**, as in vanilla.
- **New mods start switched on in every profile.** A profile records what is *off*, so a mod you
  drop into the Mods folder by hand is on everywhere until you switch it off, and a profile that had
  an older version of it on moves to the newest. (Updates and dependencies BetterMods installs
  itself go only to the viewed profile. BetterMods' own version is shared by every profile.)
- **No emoji, no font fallback** - names in any script are kept, but the game draws them with its one
  font for your language: characters that font lacks show as boxes, and emoji show as `?`.
- **Windows-only shortcut.** On Linux and macOS (Flatpak included) you add the launch script, and
  any menu entry, yourself - see [Linux and macOS](#linux-and-macos). The shortcut
  also cannot be made if a path contains `%` or `"`.
- **Saved playstyles based on Creative Building** are not recognised as creative by the game's
  new-world checks: the random world name is a survival one, the large-height warning uses the
  survival limit (384), and the Customize slider stops at 512, so pressing **Apply** in Customize
  caps a taller saved height at 512. The world is still created as Creative Building with your
  settings.
- **Patches the vanilla Mods screen** - another mod changing the same screen may conflict; a missing
  patch target falls back to vanilla. A mod that restyles that screen can read BetterMods' public
  `BetterMods.Gui.NativeModManagerLayout` class (`Active`, `IsActiveOn(composer)`) by reflection to
  see when the mod manager layout is in use and leave it alone.

## Troubleshooting and bug reports

Logs are in `%APPDATA%\VintagestoryData\Logs\`:

| Log | What is in it |
|---|---|
| `client-main.log` | The game's client log. Every BetterMods line starts with `[BetterMods]`: patches, update checks and downloads, dependency fixes, installing the hook and creating the shortcut. |
| `bettermods-hook.log` | One line per hooked launch saying what the startup hook did. If the profiles are missing on a hooked launch, this says why (including every path it searched when it found no BetterMods). |

Don't bother me but When reporting a bug, please include your game version, BetterMods version, both log files, what you
clicked, and what you expected to see. A screenshot of the Mods screen helps.

Common questions:

- *No profiles on the main menu?* Load a world once, or set up the startup hook. If you use the hook,
  check `bettermods-hook.log`.
- *The game will not start after I set `DOTNET_STARTUP_HOOKS` myself?* Remove the variable (see the
  warning above) and use the shortcut instead.
- *"Restart needed - version changed"?* You picked a different version of a mod you already played
  with this session. Restart the game, or pick the version you were using.
- *"No newer releases for 1.23.0-pre.1"?* That is not "up to date": no release on the mod DB is
  tagged for your exact game version.

## Releases

GitHub Releases are built automatically: pushing a version tag (`vX.Y.Z`, matching `modinfo.json`)
builds the mod zip and attaches it to a new release. Uploading that zip to the mod DB is done by
hand.

## License

BetterMods is released under the [Zero-Clause BSD licence](LICENSE) (SPDX `0BSD`): use, copy, modify
and distribute it for any purpose, no attribution required. That covers BetterMods' own code and
documentation only - Vintage Story, its API, Harmony, the mods it downloads and everything else it
links to or works with stay under their own licences and terms, which you must follow; see
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
