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

Recommendation: **4** (the mod list toolbar shipped in 1.2.2 and 1.3.2) - it is **1** plus the toolbar (filter, switch all) - or
**3** if the listing should lead with what it does for the player. **5** leads with profile sharing (Export / Import profile).

## Fields

| Field | Value |
|---|---|
| Name | BetterMods |
| Mod id | `bettermods` (must match `modinfo.json`) |
| Side | Client |
| Tags | see below |
| Homepage / Wiki / Issues / Source / Donate | Fill in whichever exist - each one that is filled appears as a tab on the page. **Issues** and **Source** are the most useful (the description points bug reports at "the Issues tab, where linked"). Leave the rest empty rather than pointing them at placeholders. |
| Logo | `screenshots/logo-480x320.png`, uploaded as a screenshot and selected as the logo - see below |
| License | 0BSD. The mod DB has no licence field; the description ends with a License section, and every release zip carries `LICENSE` and `THIRD-PARTY-NOTICES.md`. If **Source** is linked, those files are visible there too. |

Suggested **tags** (use whichever of these the DB's tag list offers): `Utility`, `QoL`, `Client-side`,
`GUI`, `Mod management`. Avoid tags that imply gameplay or server content.

**Changelogs** belong to each release in the **Files** tab (one per uploaded zip), not in the
description. On every release, set the game version tags to the versions it actually supports:
each file is for the game version its branch builds against. The 1.2.x files (from `main`) are for 1.22 (`1.22.0`
through `1.22.7`); the 1.3.x files (from the `1.23.x` branch) are for `1.23.0-pre.1` and later 1.23 builds.

## Screenshots

The images are ready in `screenshots/` (PNG, native game pixels, cropped, no edits beyond cropping;
each well under the DB's 2 MB and 1920x1080 px limits; the hero shot is scaled 97.6% and the playstyles shot trimmed 2 px to fit 1080). The DB takes up to 12.

`description.html` already points at these files in the GitHub repo
(`https://raw.githubusercontent.com/Seggr/BetterMods/main/docs/moddb/screenshots/<file>`), so the
page shows them without any editing. Uploading them to the DB as well is still worthwhile: they
fill the gallery at the top of the page, and the logo has to be one of the uploads.
**Keep these files at these paths on `main`** - renaming or deleting one breaks its image on the
mod page.

| File | In `description.html` | Caption / what it shows |
|---|---|---|
| `logo-480x320.png` | - (select as **logo**) | Profile tabs (Testing / Playing / +) above four mod cards, two with update buttons. Downscaled from the hero screenshot to exactly 480x320. |
| `01-mods-screen.png` | figure 1 | Main-menu Mods screen: profile tabs above the mod list, mod cards with update buttons, the update status with Update all, and Apply Profile. |
| `02-rename-panel.png` | figure 2 | Right-clicking a tab opens the rename panel under it: name field, Delete, Enter saves, Esc cancels. |
| `03-version-dropdown.png` | figure 3 | Two installed versions of one mod: the version drop-down open under the version label, the one in use ticked. |
| `04-update-and-retracted.png` | figure 4 | Yellow update markers with Update to buttons: updates for an older game version show (1.22), an exact-version update does not, and a retracted release shows (Retracted). Two crops of one screenshot stacked (the two cards between them left out). |
| `05-tooltip.png` | figure 5 | Card tooltip: name, mod id, version and side on one line; authors; description; then dependencies, an update for an older game version and the retraction reason. |
| `06-world-list-tooltip.png` | figure 6 | Singleplayer world list: hovering a world shows, at the bottom of its tooltip, the BetterMods profile it is bound to and the mods it last loaded with. |
| `07-add-shortcut.png` | figure 7 | BetterMods' own card with the Add Shortcut button, greyed out once the shortcut exists. |
| `08-tooltip-update.png` | figure 8 | Tooltip of a mod with an update tagged for the exact game version: the green Update available line. |
| `09-saved-playstyles.png` | figure 9 | Create New World with Save and Delete playstyle, and a saved custom playstyle. |
| `10-version-dropdown-moddb.png` | figure 10 | Version drop-down of a mod on the mod DB: the version in use ticked, another installed version in white, every other release greyed out with a download symbol and its game version, then Show all. |

**Upload order:** `logo-480x320.png` first (then select it as the logo), then `01` to `10` in file
order, so the gallery opens on the hero shot. That is 11 of the 12 slots.

**Logo.** The DB wants **480x480** or **480x320**; `logo-480x320.png` is the 480x320 one (it matches
the listing cards). It is uploaded as a screenshot and counts toward the 12.

**BetterMods has no `modicon.png` yet**, so its own card (shots 01, 07 and the logo) shows the game's
generic tree-and-gear icon - the same one other icon-less mods get. Shots 01, 07 and the logo also
predate BetterMods updating itself: its card can now show an update button and the version drop-down.
No current shot shows its shared-state tooltip note, its restart notice, the **Restart the game** and
**Please wait** popups, or the new error messages. Making a proper `modicon.png`
(and retaking those three shots afterwards) is recommended; it would also make the logo far more
recognisable.

### Optional - add later

Not captured yet. When one exists, commit it as `11-...png` to `docs/moddb/screenshots/`,
push it, and add a figure for it in the section named (only one slot is left,
so pick the one that matters most; a figure costs about 600 bytes, see the size note below):

| Shot | What to capture | Section in `description.html` |
|---|---|---|
| In-game dialog | **In game**, the Mod Profiles dialog over a world (bind its key under Settings > Controls first - it has none by default): tabs, cards with switches, the notice line, Apply Profile / Close. | "The in-game Mod Profiles dialog" |
| Fix dependencies | A card with the yellow **Fix dependencies** button, hovered so the tooltip lists the dependency problems. | "Fix dependencies" |
| World-start prompt | Starting a singleplayer world with the wrong profile: headline, list of missing mods, and **Cancel / Play with ... / Switch to ...** (or **Copy for 1.22** for a world bound to a profile for another game version). | "Worlds remember their profile and mods" |
| BetterMods restart notice | The Mods screen after updating BetterMods, before restarting: the notice row under the tabs ("BetterMods updated - restart the game to use it. Don't load a world first."). | "Update checking and installing" |
| Restart popup | The main menu after BetterMods' version changed: the **Restart the game** popup with **Quit game** and **Back**. | "Update checking and installing" |
| BetterMods' shared state | BetterMods' own card, hovered so the tooltip shows that every profile shares its version and on/off switch. | "Profiles" |
| Open mod page question | The first-click question: **Cancel / Always trust mods.vintagestory.at / Open**. | "Open mod page and trusted links" |
| Mod list toolbar (1.3.2 / 1.2.2) | The toolbar between the tabs and the list with a filter typed in (e.g. `lib`): the filter box, the sort button, "K shown, N of M on" and the master checkbox part-ticked. | "Profiles" (the Toolbar bullet) |
| Export / Import profile | The Import profile plan: "Create the profile ...?" with the Download from the Mod DB list, Already installed, and Off in the new profile. Or the Export / Import buttons bottom left of the Mods screen. | "Profiles" (the Export / Import bullet) |
| Profiles from another game version | The Import profile chooser with its **From another game version** list, or the "Migrate profile" plan that follows ("Made for Vintage Story 1.23 - migrating to ..."). | "Profiles" (the Per game version bullet) |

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
6. Open the public page and check: the callout box at the top, every image showing, each spoiler
   opening, and the code blocks readable.

Notes for later edits:

- The editor strips `<script>`, `<style>` blocks, `<link>`, forms, `on*` attributes and most embeds.
  Keep styling inline, as the file does.
- **Do not add HTML comments** - the site turns them into visible text.
- The file is **64,788 bytes with LF** and **65,222 bytes with CRLF** line endings (most of it inline
  styling). The hard limit is 65,535 bytes, so **747** (LF) / **313** (CRLF) bytes are left. Check BOTH
  counts after every edit, and keep at least 300 bytes free with CRLF. Image alt texts are short
  because the captions hold the full description; keep them short. Anything new needs an equal trim elsewhere -
  measure the byte count (not characters) after every edit.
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
  `bettermods.v6.bak`), old profiles stamped with the running version, the tabs hiding another
  version's profiles (menu and in game) and the "Mods set by a 1.23 profile" notice, Import's
  **From another game version** and a file exported on another version (warning, copy, the release
  list and Install latest, the unmet-dependency count), the world-start **Copy for x.y**, profile
  files renamed with their profile, deleted to `.deleted`, and copied in by hand, and going back to
  an older BetterMods and forward again (its new profile merged in, no profile file overwritten) - on
  a data folder shared by a 1.22 and a 1.23 install too.

The description covers sharing profiles (Export / Import profile, in one Features line and one
Profiles bullet; the details - file format, folder, what is left out, the size cap - are in the README),
the required restart and its limits, waiting installs, startup mismatches,
one-click installs, older-hook recovery, rollback, BetterMods' shared version and on/off state, and
world checks that ignore BetterMods. It has one line on multiplayer after a rollback; the README has the details.
Profiles per game version and per-profile files get one Features phrase, two Profiles bullets
(hidden tabs and migration through Import; the `Profiles` folder, copying by hand, `.deleted`, the
`bettermods.v6.bak` backup and older versions not seeing moved profiles), one clause for **Copy for
1.22** in the worlds spoiler, and the data and uninstall lines. The README has the rest: file
naming, id and version repair, merging back what an older version wrote, which releases the
migration offers and the unmet-dependency count. To fit them, the Toolbar bullet no longer lists the
sort modes or "K shown", a few file names (`.bak`, `bettermods.json.corrupt`) are plain text instead
of code, and the "Not saving - config unreadable" sentence moved from Profiles into Safety.
It leaves out error-message details, such as a failed
profile switch at world start: one chat message, and no changes to the world's profile or recorded
mods. Mixed results from switching all shown mods are fixes, so they go in the changelog, not the
description. The new tests do not affect the page.

The release notes are only a change summary, built by `.github/scripts/release-notes.sh` from the
commit subjects since the previous tag: `feat:` commits under **New**, `fix:` under **Fixed**, other
types under **Changes**, and `docs`, `ci`, `build`, `release`, `chore`, `test` and `style` commits
left out. Write commit subjects as a player would read them; they become the changelog.
