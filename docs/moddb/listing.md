# BetterMods - mod DB publishing kit

Everything needed to fill in the BetterMods page on mods.vintagestory.at. The page body is
`description.html` in this folder.

## Summary (required, max 100 characters)

Shown on listing cards and link previews, not on the page itself. Pick one:

| # | Summary | Chars |
|---|---|---|
| 1 | `Switch between mod profiles in one click, pick mod versions, and update mods from the Mods screen.` | 98 |
| 2 | `Adds mod profiles, a version picker and mod DB update checks to the Mods screen. Client-side.` | 93 |
| 3 | `Save sets of enabled mods as profiles; switch in one click from the menu or in game. Client-side.` | 97 |
| 4 | `Switch mod profiles in one click, filter and toggle mods in bulk, and update them from the mod DB.` | 98 |
| 5 | `Switch and share mod profiles in one click; importing one downloads its exact mod versions.` | 91 |
| 6 | `Switch mod profiles in one click, browse and install mods from the mod DB, and update them.` | 91 |

Recommendation: **4** (the mod list toolbar shipped in 1.2.2 and 1.3.2) - it is **1** plus the toolbar (filter, switch all) - or
**3** if the listing should lead with what it does for the player. **5** leads with profile sharing (Export / Import profile),
**6** with the in-game mod DB browser (Browse mods online, shipped in 1.2.4).

## Fields

| Field | Value |
|---|---|
| Name | BetterMods |
| Mod id | `bettermods` (must match `modinfo.json`) |
| Side | Client |
| Tags | see below |
| Homepage / Wiki / Issues / Source / Donate | Fill in whichever exist - each one that is filled appears as a tab on the page. **Issues** and **Source** are the most useful (the page has no Bug reports section any more; the README's "Troubleshooting and bug reports" says what to include). Leave the rest empty rather than pointing them at placeholders. |
| Logo | `screenshots/logo-480x320.png`, uploaded as a screenshot and selected as the logo - see below |
| License | 0BSD. The mod DB has no licence field and the description no longer has a License section (the README does); every release zip carries `LICENSE` and `THIRD-PARTY-NOTICES.md`. If **Source** is linked, those files are visible there too. |

Suggested **tags** (use whichever of these the DB's tag list offers): `Utility`, `QoL`, `Client-side`,
`GUI`, `Mod management`. Avoid tags that imply gameplay or server content.

**Changelogs** belong to each release in the **Files** tab (one per uploaded zip), not in the
description. On every release, set the game version tags to the versions it actually supports:
each file is for the game version its branch builds against. The 1.2.x files (from `main`) are for 1.22 (`1.22.0`
through `1.22.8`); the 1.3.x files (from the `1.23.x` branch) are for `1.23.0-pre.1` and later 1.23 builds.

## Screenshots

The images are ready in `screenshots/` (PNG, native game pixels, cropped, no edits beyond cropping;
each well under the DB's 2 MB and 1920x1080 px limits; the hero shot is scaled 88.9% to fit 1080, with
one author name removed from its WaterSim row, and the playstyles shot trimmed 2 px to fit 1080). The
DB takes up to 12.

`description.html` already points at these files in the GitHub repo
(`https://raw.githubusercontent.com/Seggr/BetterMods/main/docs/moddb/screenshots/<file>`), so the
page shows them without any editing. Uploading them to the DB as well is still worthwhile: they
fill the gallery at the top of the page, and the logo has to be one of the uploads.
**Keep these files at these paths on `main`** - renaming or deleting one breaks its image on the
mod page.

17 of the 19 shots are figures in `description.html`; the "Where" column names the section each sits
in. `02` and `11-mod-list-toolbar.png` are retired: they show the profile tabs, which the mod manager
layout replaced with the Profiles sidebar (the tabs remain only in the classic layout on small
windows), so they are no longer on the page or in the gallery. The files stay, unused.
The diagnostics shots `13`-`18` are page
figures only, not in the gallery (see the upload order below).

| File | Where in `description.html` | Caption / what it shows |
|---|---|---|
| `logo-480x320.png` | - (select as **logo**) | The top left of the mod manager layout: Installed mods, the Profiles sidebar (Profile 1 applied, withVer, + New profile), the filter box, the All / Enabled / Disabled chips and four compact rows, BetterMods' with its green Update 1.2.7 badge. Cropped (716x477 from the full-resolution capture of the hero shot) and downscaled to exactly 480x320. |
| `01-mods-screen.png` | the section grid's default pane ("Pick a section on the left"), shown until a section is opened (hero) | Main-menu Mods screen: Profiles sidebar, filter chips, compact mod rows with update badges and version drop-downs. (Also shows the update status with Update all and Find New Mods; Profiles sidebar with Profile 1 applied, + New profile, Apply / Export / Import profile; Filter mods, Sort: Name and "5 of 11 on"; the All / Enabled / Disabled / Updates / Code / Content chips; the ... menus; Open Mods Folder and Reload Mods.) |
| `02-rename-panel.png` | - (retired, not on the page) | Right-clicking a tab opens the rename panel under it: name field, Delete, Enter saves, Esc cancels. Shows the old tab strip. |
| `03-version-dropdown.png` | Mod rows, versions and the restart notice | Two installed versions of one mod: the version drop-down open under the version label, the one in use ticked. (Classic card look.) |
| `04-update-and-retracted.png` | Update checking and installing, first | Classic cards: update markers and Update to buttons; (1.22) marks a release for an older game version, (Retracted) a retracted one. Two crops of one screenshot stacked (the two cards between them left out). |
| `05-tooltip.png` | Mod rows, versions and the restart notice, first | Mod tooltip: name, mod id, version and side on one line; authors; description; then dependencies, an update for an older game version and the retraction reason. |
| `06-world-list-tooltip.png` | Worlds remember their profile and mods | Singleplayer world list: hovering a world shows, at the bottom of its tooltip, the BetterMods profile it is bound to and the mods it last loaded with. |
| `07-add-shortcut.png` | Load at startup | Classic card: Add Shortcut, greyed out once the shortcut exists. |
| `08-tooltip-update.png` | Update checking and installing | Tooltip of a mod with an update tagged for the exact game version: the green Update available line. |
| `09-saved-playstyles.png` | Saved playstyles | Create New World with Save and Delete playstyle, and a saved custom playstyle. |
| `10-version-dropdown-moddb.png` | Mod rows, versions and the restart notice | Version drop-down of a mod on the mod DB: the version in use ticked, another installed version in white, every other release greyed out with a download symbol and its game version, then Show all. |
| `11-mod-list-toolbar.png` | - (retired, not on the page) | The toolbar between the tabs and the list: Filter mods box, Sort: Name, the "16 of 21 on" count and the master checkbox, part-ticked because some mods are off. (Taken on a 1.23 build: the status line reads "No newer releases for 1.23.0-pre.1".) |
| `11-moddb-browser-list.png` | Browse mods online, under the intro | Browse mods online: search box, sort and the side, type, tags, show and game version filters, then each mod's logo, name, author, summary and downloads, a page at a time. |
| `12-moddb-browser-detail.png` | Browse mods online, before "Click a mod" | A mod's page in the browser: author, downloads, follows and Engage In Mod Drama, the Contents list beside the description and its pictures, the version drop-down with Install, and Open mod page. |
| `13-diagnostics-overview.png` | Diagnostics, after the bullets | Overview: totals for the range, and the mods with the most tick time. (The report's header with Open Diagnostics folder, Open files, the range and the tab row; the Sessions, World joins, In-world time, Tick time, Failures, Slow calls, Average FPS and Crashes cards; the Top mods by tick time table.) |
| `14-diagnostics-startup.png` | Diagnostics, after `13` | Startup: two world joins compared, each mod's phases on a timeline. |
| `15-diagnostics-logs.png` | Diagnostics, after `14` | Logs: the recorded game log, filtered by level (level checkboxes with counts, source, text and time filters). |
| `16-diagnostics-counters.png` | Diagnostics, after `17` | Counters: CPU, memory, garbage collection, threads and frame rate over time. (Also frame time, loaded chunks and entities.) |
| `17-diagnostics-sessions.png` | Diagnostics, after the tab list | Sessions: one row per launch, and two launches compared. (Versions, profile, hardware and the mods that changed.) |
| `18-diagnostics-button.png` | Diagnostics, first | The Mods screen's status bar: Diagnostics beside Open Mods Folder. |

**Upload order** - 12 files for 12 slots: `logo-480x320.png` first (then select it as the logo),
then `01`, `03`, `04`, `05`, `06`, `07`, `08`, `09`, `10`, `11-moddb-browser-list.png` and
`12-moddb-browser-detail.png`, so the gallery opens on the hero shot. Do not upload the retired `02`
and `11-mod-list-toolbar.png`; if they are already in the gallery, delete them there. The
diagnostics shots `13`-`18` are not in this list: the gallery is full, and whether any of them should
replace a current upload is not decided yet. The page shows them regardless.

**Logo.** The DB wants **480x480** or **480x320**; `logo-480x320.png` is the 480x320 one (it matches
the listing cards). It is uploaded as a screenshot and counts toward the 12.

**BetterMods has no `modicon.png` yet**, so its own row (shots 01, 07 and the logo) shows the game's
generic tree-and-gear icon - the same one other icon-less mods get. No current shot shows its
shared-state tooltip note, its restart notice, the **Restart the game** and **Please wait** popups,
or the new error messages. Making a proper `modicon.png` (and retaking 01, 07 and the logo
afterwards) is recommended; it would also make the logo far more recognisable.

**Shots in the classic look.** The hero and the logo show the mod manager layout (1.2.7). `03`, `04`,
`05`, `07`, `08` and `10` still show the classic, taller cards, which now appear only on small
windows - their captions say so where it matters (`07` shows Add Shortcut as a card button; it is now
in the row's `...` menu). `11-moddb-browser-list.png` and `12-moddb-browser-detail.png` predate the
browser's card look (result rows on cards, the bold Install button). All of them are worth retaking
in the new look.

### Optional - add later

Not captured yet. When one exists, commit it as `19-...png` to `docs/moddb/screenshots/`,
push it, and add a figure for it in the section named (copy an existing figure; one costs about
450 bytes, see the size note below). The gallery is full, so a new shot only goes there in place of
another:

| Shot | What to capture | Section in `description.html` |
|---|---|---|
| In-game dialog | **In game**, the Mod Profiles dialog over a world (bind its key under Settings > Controls first - it has none by default): the Profiles sidebar, chips, compact rows, the notice line, Apply Profile and the status bar with Close. | "The in-game Mod Profiles dialog" |
| Fix dependencies | A row whose `...` menu is open on **Fix dependencies**, or the row hovered so the tooltip lists the dependency problems. | "Fix dependencies" |
| World-start prompt | Starting a singleplayer world with the wrong profile: headline, list of missing mods, and **Cancel / Play with ... / Switch to ...** (or **Copy for 1.22** for a world bound to a profile for another game version). | "Worlds remember their profile and mods" |
| BetterMods restart notice | The Mods screen after updating BetterMods, before restarting: the notice above the list ("BetterMods updated - restart the game to use it. Don't load a world first."). | "Update checking and installing" |
| Restart popup | The main menu after BetterMods' version changed: the **Restart the game** popup with **Quit game** and **Back**. | "Update checking and installing" |
| BetterMods' shared state | BetterMods' own row, hovered so the tooltip shows that every profile shares its version and on/off switch. | "Profiles" |
| Config editor | A mod's **Settings** (from its row's `...` menu), ideally one that ships a `bettermods-config.json`: the file drop-down, a heading, a switch, a slider, a dropdown, a comma-separated list, a Reset button and a hovered description; or a value refused on Save with its reason under it. | Features (the **Edit mod configs** line); a figure would need a byte trim elsewhere |
| Open mod page question | The first-click question: **Cancel / Always trust mods.vintagestory.at / Open**. | "Open mod page and trusted links" |
| Export / Import profile | The Import profile plan: "Create the profile ...?" with the Download from the Mod DB list, Already installed, and Off in the new profile. Or the Export / Import buttons in the sidebar. | "Profiles" (the Export / Import bullet) |
| Profiles from another game version | The Import profile chooser with its **From another game version** list, or the "Migrate profile" plan that follows ("Made for Vintage Story 1.23 - migrating to ..."). | "Profiles" (the Per game version bullet) |
| Install queue | The **Mod install queue** panel over the Mods screen after a few 1-click installs: a card per mod (logo, name, version, state) with its checkbox, one unticked and dimmed, one failed in red with its reason, the status line, and **Back / Clear / Install selected (N)**. | "Browse mods online" (the In game bullet) |

Take them at a GUI scale where text is easy to read, then crop to the feature with a little room
around it (no upscaling).

## Pasting the description

1. Push `main` to GitHub first, so every image the description links to is there.
2. Upload the screenshots to the mod's edit page (the **Screenshots** section), logo first, and
   select the logo. These feed the gallery and the logo; the description does not depend on them.
3. On the edit page, switch the description editor to its **source code** view (the `<>` /
   "Source code" button in the editor toolbar).
4. Select everything in the source view, delete it, paste the whole of `description.html`, and switch
   back to the normal view to check that the images load. The spoilers save collapsed, which is
   intended. Never paste an image as a `data:` URI - it counts against the 65,535-byte limit.
5. Fill in the **Summary** (one of the options above) and the link fields, then **Save**.
6. Open the public page and check: the callout box at the top, the 13 section tabs on the left of
   the grid (Installing first, Saved playstyles last) with the hero beside it, each section opening in the right-hand pane (and closing again with
   its toggle), the spoilers nested inside a section opening, every image showing, and the code blocks
   readable.

Notes for later edits:

- The editor strips `<script>`, `<style>` blocks, `<link>`, forms, `on*` attributes and most embeds.
  Keep styling inline, as the file does.
- **Do not add HTML comments** - the site turns them into visible text.
- **Layout** (taken from BetterUIX's mod page, same author, so the two pages look alike): the badges, a
  heading with the tagline, the intro and the hack callout, then one grid holding every section. Each
  section is a mod DB spoiler with `display: contents`: its toggle falls into the left column as a tab,
  its text is placed over the right-hand pane (`grid-area: 2 / 2 / 16`). An open section covers the
  default pane and any section above it in the list, which the orange note at the top of the grid
  explains. The grid has 15 rows (`repeat(14, auto) 1fr`; the note takes the first, the last soaks up
  the pane's extra height), exactly enough for its 13 sections; to add one, raise the row count and
  every `grid-area` end (the default pane's included) together. Spoilers inside a
  section use the lighter nested style (plain border, bold toggle). Text inside the grid inherits
  `line-height: 1.6` from its section, so its paragraphs and lists leave it out.
- The file is **61,461 bytes with LF** and **61,879 bytes with CRLF** line endings (most of it inline
  styling). The hard limit is 65,535 bytes, so **4,074** (LF) / **3,656** (CRLF) bytes are left. Check BOTH
  counts after every edit, and keep at least 300 bytes free with CRLF. Image alt texts are short
  because the captions hold the full description; keep them short. Anything new needs an equal trim elsewhere -
  measure the byte count (not characters) after every edit.
- Keep the lean markup that made room for the figures. A figure's box centres the picture
  (`text-align: center`) and the image is inline with only `max-width` and `border-radius`; the
  caption needs no margin or alignment of its own. Inline `<code>` of 20 characters or fewer leaves
  out `overflow-wrap: anywhere;` (it only matters for a span too long for one line); keep it on longer
  ones. Write styles as `name: value;` with the spaces - the editor re-serialises them that way, so
  squeezing the spaces out saves nothing once saved.
- If the editor rewrites something on save, edit `description.html` here to match so the next paste
  does not undo it.
- Images are loaded from `raw.githubusercontent.com` on `main`; keep the files there.

## Publishing a release

The GitHub Release is built by `.github/workflows/release.yml`; the mod DB upload is manual (the DB
has no upload API).

1. Bump `"version"` in `modinfo.json` (and `dependencies.game` if the target game version changed).
2. Commit it on `main` (the build for the stable game version) or on the matching `<major>.<minor>.x`
   branch (the build for another game version, e.g. `1.23.x`).
3. Tag that commit `vX.Y.Z`, matching the new version exactly: `git tag vX.Y.Z`.
4. Push that branch, then the tag: `git push origin main` (or the version branch, e.g. `1.23.x`),
   `git push origin vX.Y.Z`.
5. Wait for the **Release** workflow to finish. It refuses a tag that does not match `modinfo.json`
   or is not on `main` or a `<major>.<minor>.x` branch, and it marks the release as a pre-release when the
   game version has a suffix such as `-pre.1`.
6. Download `bettermods_X.Y.Z.zip` from the new GitHub Release.
7. On the mod page's add-release form, upload the zip, tick the game version from `modinfo.json`'s
   `dependencies.game`, paste the GitHub Release notes as the changelog, and save. The DB reads the
   version from the zip and refuses one it already has.

**Before uploading a build that can update BetterMods itself,** check in the real game, on each game
version it is for. **None of this has been confirmed in the game yet:**

- updating and rolling back from the Mods screen, the restart notice, and the popup's **Quit game** and
  **Back**, including choosing the running version again;
- no new singleplayer world, server, join link, reload or reconnect until a restart, while an open
  world stays open - and a server redirect, especially on 1.23, where a mistake could crash the game;
- starting a world during an install, an install that waits for an open world, quitting before it
  finishes, and changing the choice while it waits;
- a version mismatch at startup, with both ways out;
- one-click install followed by a hooked start, also from 1.2.1, 1.2.2 and 1.3.2, and the recovery
  steps for older hooks;
- joining a server after a rollback with the newer copy still installed, and the workaround of moving
  its zip out of `Mods`;
- a failed profile switch at world start, and the new error messages;
- Export profile (main menu and in game: the file, the clipboard, the folder opening, the chat line)
  and Import profile (clipboard and file, the plan, the downloads switching on in the new profile
  only, the "not installed" list with its mod page links, and Install latest);
- profiles per game version: the move out of `bettermods.json` on first start (and
  `bettermods.v6.bak`), old profiles stamped with the running version, the sidebar (and the classic
  tabs) hiding another version's profiles (menu and in game) and the "Mods set by a 1.23 profile" notice, Import's
  **From another game version** and a file exported on another version (warning, copy, the release
  list and Install latest, the unmet-dependency count), the world-start **Copy for x.y**, profile
  files renamed with their profile, deleted to `.deleted`, and copied in by hand, and going back to
  an older BetterMods and forward again (its new profile merged in, no profile file overwritten) - on
  a data folder shared by a 1.22 and a 1.23 install too;
- Purge unused versions: a mod with several versions across two profiles and the live settings (only
  the unused ones listed, a version only a world last loaded with among them), a mod switched off in
  every profile and the live settings (the **Uninstall** question, every copy gone, no entry of it left,
  the list reloads without it), a duplicate copy of one version, the Recycle Bin on Windows,
  a version loaded this session (left alone, "in use - restart and retry"), the status line and
  reload afterwards with no result window, the corner note for "nothing to purge", and the red
  notification for a copy that could not be removed, opening the purge's log (Copy error, Open log
  file, Close);
- restoring a world's missing mods: start a world whose recorded version was purged (the offer lists
  it; not when a newer version is installed), **Download and play** (progress window, switched on in
  the world's profile, dependencies fixed, the world starts - with the profile prompt after it when the
  world is bound elsewhere), **Play anyway** (no second question about the same mod), Cancel, offline or
  a release not on the DB (red notification opening the log, Play anyway / Cancel, no start), and a
  version whose other version this session loaded (the restart note);
- early load of other mods on a hooked start: a folder and a zip mod that opt in (the zip unpacked into
  the game's own cache folder, then loaded again by the game at world load without
  `ModError.ChangedVersion`), a chain of two that depend on each other, the skip reasons in
  `client-main.log` and `bettermods-hook.log`, switching one off with and without `earlyUnload` (and
  the "Restart needed - mod turned off" notice), picking another version of one, and
  "Allow other mods to load early" switched off;
- BetterMods' own **Settings** (its card, main menu and in game): change and save each option, a number
  out of range, a bad site name, the diagnostics icon on the card after saving, "Always trust" and then
  the site removed again.

The description covers sharing profiles (Export / Import profile, in one Features line and one
Profiles bullet; the details - file format, folder, what is left out, the size cap - are in the README),
the required restart and its limits, waiting installs, startup mismatches,
one-click installs, older-hook recovery, rollback, BetterMods' shared version and on/off state, and
world checks that ignore BetterMods. It has one line on multiplayer after a rollback; the README has the details.
Profiles per game version and per-profile files get one Features phrase, two Profiles bullets
(hidden profiles and migration through Import; the `Profiles` folder, copying by hand, `.deleted`, the
`bettermods.v6.bak` backup and older versions not seeing moved profiles), one clause for **Copy for
1.22** in the worlds spoiler (the data and uninstall lines went with that section, see below). The README has the rest: file
naming, id and version repair, merging back what an older version wrote, which releases the
migration offers and the unmet-dependency count. To fit them, the Toolbar bullet no longer lists the
sort modes or "K shown", a few file names (`.bak`, `bettermods.json.corrupt`) are plain text instead
of code, and the "Not saving - config unreadable" sentence moved from Profiles into Safety (now
README-only, see below).
It leaves out error-message details, such as a failed
profile switch at world start: one chat message, and no changes to the world's profile or recorded
mods. Mixed results from switching all shown mods are fixes, so they go in the changelog, not the
description. The new tests do not affect the page.

**Browse mods online** (1.2.4) has one Features line and its own spoiler (list, detail, install, the
in-game queue), with a figure each for the list and a mod's page; the README has the details (every sort and filter, the profile picker, the queue
button). Network use named every request, browser lists, logos and pictures included, and said
pictures also load from GitHub (`github.com` attachments, `*.githubusercontent.com`) - that section is
now only in the README (see below). To make room,
the in-game dialog's menu-vs-game table became two bullets and repeated "BetterMods shares one
version" lines were cut. The browser's in-game comment code is not wired to any screen in 1.2.5, so
the page does not mention it; it also leaves out the browser's "Not installed" filter choice, which
in 1.2.5 shows every mod.

**The install queue** (1-click installs from the website, and the in-game browser's queued installs)
has no Features line or spoiler of its own: one clause on the **Browse mods online** Features line
("website 1-click buttons queue instead of leaving your world"), the browser spoiler's **In game**
bullet rewritten to cover both sources, the queue panel (untick, Clear, **Install selected** into the viewed
profile with dependencies, failures staying queued) and "Quitting clears it";
"browser and 1-click installs" in the in-game dialog's main-menu-only bullet (Network use's
**Install selected** and "lookups for the queue" are now README-only). The README's "The install queue and 1-click installs" section
has the rest (routing on the main menu, one entry per mod, skipping installed versions, the retry).
To fit it, the browser spoiler's intro no longer says the old button opened the website or names the
Installed mods line, its List bullet no longer lists the card's contents or the six sort orders by name
(the caption and the README do), Search no longer names summaries, and the Install bullet no longer
says the other profiles keep what they have.

**Purge unused versions** (the last entry of a compact row's `...` menu, main menu only) has no
Features line or spoiler: it is named in the "Compact rows" bullet's list of `...` actions, the
Installing bullet says old versions stay "until you purge them" (Safety, which said BetterMods deletes
old versions only when you purge, is now README-only, see below). The README's "Purge unused versions" section has
the rest (only mods in the `Mods` folder count - other copies are ignored, what counts as used,
duplicate copies, a mod switched off everywhere being uninstalled, in-use files, permanent delete off
Windows, the exclusions, the corner notifications and the log window a problem opens). It needed no
trim: the Installing bullet got shorter. A world no longer keeps a version from being purged; the page
never said it did, so only the README changed there. Purge no longer keeps a last copy (a mod switched
off in every profile and the game's settings is uninstalled); the page never promised one, so it is
unchanged.

**Restoring a world's missing mods** (the world-start offer to download what a world last loaded
with and is no longer installed) has one clause on the "Singleplayer worlds remember their mods"
Features line ("re-download missing ones", 26 bytes, no trim needed). The README's "Missing mods when
you start a world" section has the rest (what is not offered, the three buttons, which profile the
mods are switched on in, failures, the restart case, the order with the profile prompt).

**Early load for other mods** (`docs/EARLY-LOAD.md`) has one bullet in "Load at startup": mods can
opt in to start with BetterMods, a switch in **Settings** on the BetterMods card turns it
off, and a "Mod authors:" sentence links `docs/EARLY-LOAD.md` on GitHub
(`https://github.com/Seggr/BetterMods/blob/main/docs/EARLY-LOAD.md`). It does not name the
`modinfo.json` block or the rules; the README's "For mod authors: loading before a world" section
(steps and a minimal example) and `docs/EARLY-LOAD.md` (the full reference) have those, and the
README's data table names the switch.

**Starting from Steam** has one bullet in "Load at startup", which names the **Copy Steam launch options**
entry and links the README's "Starting from Steam" section, and that entry in the "Compact rows" bullet's
list of `...` actions. The README has the steps, the text to type without the button, what is not tested
(Linux, Steam Deck, macOS) and the limits.

**The mod manager layout** (1.2.7) replaced the profile tabs on the page: the hero and its caption,
the "Main menu" badge, the Features lines (Profiles sidebar, one row per mod, filter chips), the
Profiles bullets (sidebar, viewed vs active, toolbar, one new bullet for the chips and the status
bar, one for the classic layout on small windows), the in-game dialog's intro, and the "Mod rows"
spoiler (compact rows with badges and the `...` menu, classic cards in one bullet). Add Shortcut,
Open mod page and Fix dependencies now point at the `...` menu, the browser at **Find New Mods**,
the card look and **Queue install**. The `02` and `11-mod-list-toolbar.png` figures were dropped,
which paid for it; to fit the rest, the status bar bullet does not quote the line, and the in-game
intro does not mention Close.

**The config editor** (1.2.6) has one Features line: **Settings** in a mod's `...` menu edits its
ModConfig files, checked before saving, and "describe yours" links `docs/CONFIG-EDITOR.md` on GitHub
(`https://github.com/Seggr/BetterMods/blob/main/docs/CONFIG-EDITOR.md`). Everything else - Other
configs, the controls, how saving works, comments, read-only server settings, and the
`bettermods-config.json` format - is in the README's "Editing mod configs" section and in
`docs/CONFIG-EDITOR.md` (the full author reference, next to the JSON Schema
`docs/bettermods-config.schema.json`). To fit the line, the hero, `04` and `07` captions and the
"Compact rows" and "Classic cards" bullets were shortened.

**The BetterUIX layout and the dropped sections** (1.2.14): the page took the layout of BetterUIX's
mod page (see "Layout" in the notes above) - the badges first, the tagline as the first heading, and
every section, Installing and Features included, as a tab in one grid. **Network use**, **Known
limitations and FAQ**, **Where BetterMods keeps its data, and uninstalling**, **Credits**, **Safety**,
**Multiplayer**, **Bug reports** and **License** were dropped from the page; the README keeps all of
them ("Network use", "Known limitations", "Where BetterMods keeps its data", "Uninstalling", "Safety and
fallbacks", "Multiplayer", "Troubleshooting and bug reports", "License"; the credit line was page-only).
The Update bullet that pointed at Safety now reads "Every download is checked before it is installed."
The grid's leaner markup (no gradient toggles, no per-paragraph line-height) paid for the new section;
dropping the last four (about 4,300 bytes) put `15` back in Diagnostics.

**Diagnostics** (1.2.14) has one Features line and its own section: the Diagnostics button (`18`),
off by default and local only, turning it on, what a launch records, the folder, the 50 MB cap and
retention in one line, opening the report (the button, or **Open report** in the Mod Performance
window), the settings keys in one line, a one-line description of each report tab with figures `13`,
`14`, `15`, `17` and `16`, and the in-game Mod Performance window (Ticks, Startup, Systems). The README's
"Diagnostics" section has a little more (the button's tooltip states, the Mod Performance note on
Harmony patches); `docs/DIAGNOSTICS-FORMAT.md` is the full file format.

**The intro** (1.2.14) now names every main feature in one paragraph (profiles, versions and
updates, the mod DB browser, Fix dependencies, config files, playstyles, diagnostics), 387 bytes more.

The release notes are only a change summary, built by `.github/scripts/release-notes.sh` from the
commit subjects since the previous tag: `feat:` commits under **New**, `fix:` under **Fixed**, other
types under **Changes**, and `docs`, `ci`, `build`, `release`, `chore`, `test` and `style` commits
left out. A replayed copy of a commit that already shipped (same author time and subject, from
rebasing a version branch) is left out too. Write commit subjects as a player would read them; they
become the changelog.
