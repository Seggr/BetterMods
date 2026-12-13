# Config editor: describing your mod's config to BetterMods

BetterMods' config editor shows every value in a mod's `ModConfig` file, with a control guessed from
the JSON (see the README, "Editing mod configs"). That works with no help from you. A **declaration
file** makes it better: titles, help text, ranges, sliders, dropdowns, headings, a default to reset
to, and values to hide. You need no reference to BetterMods, and the game ignores the file.

## Where the file goes

Ship `bettermods-config.json` in your mod, in one of two places (the first one found wins):

1. the mod root, next to `modinfo.json`;
2. `assets/<modid>/config/bettermods-config.json`.

Folder and zip mods both work; BetterMods reads the file from the zip without unpacking it. A file
over 1 MB is refused. Of several installed copies of a mod, the first enabled one is read, else the
first one.

## A minimal example

For a `ModConfig\mymod.json` like

```json
{ "Enabled": true, "Radius": 8, "Mode": "Sparse", "Loot": { "Copper": 0.5 }, "Blocked": ["hudui", "openhand"] }
```

this declaration

```json
{
  "$schema": "https://raw.githubusercontent.com/Seggr/BetterMods/main/docs/bettermods-config.schema.json",
  "format": 1,
  "configs": [
    {
      "file": "mymod.json",
      "side": "client",
      "applies": "nextWorldLoad",
      "settings": [
        { "heading": "General" },
        { "path": "Enabled", "title": "Enable the mod", "default": true },
        { "path": "Radius", "title": "Search radius", "description": "In blocks.", "min": 1, "max": 32, "step": 1, "default": 8 },
        { "path": "Mode", "options": ["Off", "Sparse", "Dense"] },
        { "heading": "Loot" },
        { "path": "Loot.Copper", "title": "Copper chance", "min": 0, "max": 1, "step": 0.05 },
        { "path": "Blocked", "title": "Blocked dialogs", "control": "list" }
      ]
    }
  ]
}
```

gives a switch, a slider from 1 to 32, a dropdown, a second slider under a "Loot" heading and a
comma-separated list field. Every value the declaration does not mention would still be shown, under
**Other**.

## The format

A JSON Schema for editors is in [`bettermods-config.schema.json`](bettermods-config.schema.json)
(`$schema` is only an editor hint; BetterMods ignores it). Key names are matched exactly as written
here. Unknown fields are ignored.

**Top level**

| Field | |
|---|---|
| `format` | Required, `1`. A file without it, or with another number, is ignored. |
| `configs` | Required, a list: one entry per config file. |

**A `configs` entry**

| Field | |
|---|---|
| `file` | Required. The file name in `ModConfig`, without folders (`.json` is added when there is no extension). It is yours whatever it is called: no name matching is needed. If two mods declare the same file, the first keeps it. |
| `side` | `client`, `server` or `both` (default). In game on a multiplayer server, a `server` file is shown read-only ("Server setting: edit it on the server"): the server reads its own copy. |
| `applies` | `nextWorldLoad` (default) or `live`. After a save the editor says "Changes take effect the next time a world loads." - or "This mod applies the changes while it runs." for `live`, which means your mod re-reads the file itself while running. BetterMods does not reload anything. |
| `settings` | A list of headings and settings, shown in this order, before any undeclared values. |

**A heading:** `{ "heading": "Loot" }`. A heading with no visible setting under it is not shown.

**A setting**

| Field | |
|---|---|
| `path` | Required. Where the value is: dot-separated keys (`loot.rates.copper`); a key with dots or other special characters in brackets and quotes (`["key.with.dots"].enabled`, single quotes work too); list elements as `[n]` (`drops[0].chance`). A path that stops at a list edits the whole list. Keys match case-insensitively when there is no exact match, as the game reads configs. A path that is not in the file is skipped. |
| `title` | The label. Default: the last key of the path. |
| `description` | Help text, shown when the player hovers the setting's name. |
| `min`, `max` | Limits. Typed numbers outside them are refused on save. With both, a number gets a slider. `min` above `max` ignores both. |
| `step` | Slider increment, counted from `min`. Must be above 0. Typed numbers are not snapped. |
| `default` | The value your mod uses when the setting is absent. Shown in the hover text, and the row gets a **Reset** button that puts it back in the field (it is written on **Save**). |
| `options` | Makes a dropdown. Either a list of names (`["Off", "Sparse", "Dense"]`): text values store the name, number values store the 0-based index, and it cannot describe true/false. Or a list of `{ "value": ..., "label": "..." }` pairs: each value is converted to the type already in the file, and one that cannot be is left out (`label` defaults to the value). Options win over a switch for a true/false value. |
| `control` | Optional: `switch`, `slider`, `number`, `text`, `dropdown` or `list`. Without it the control is inferred (below). A control that does not fit the value falls back to the inferred one; a slider without both limits becomes a number field, a dropdown without usable options a plain field. |
| `hidden` | `true` hides the setting, and it is not shown under **Other** either. |

## Controls and value types

Inferred when no control is declared:

| Value in the file | Control |
|---|---|
| `true` / `false` | switch |
| number, with `min` and `max` declared | slider |
| other number | number field |
| text | text field |
| a list of plain values - all text, all numbers, or all true/false | comma-separated list field (`a, b, c`, no brackets or quotes) |
| any other list, an object, `null` | JSON text field |

A text list can only use the list field when every item round-trips: an item that contains a comma or
a line break, is empty, or starts or ends with a space keeps the JSON field. An empty list takes its
item type from the declared `default`, else text.

**Types never change.** A saved value keeps the JSON type already in the file: an integer stays an
integer (a fractional number is refused, not rounded), a float stays a float, text stays text, and a
list or object field must stay a list or object. Numbers are typed with a dot as the decimal
separator, whatever the player's language.

## Undeclared values and files

- Values the declaration does not mention are shown under an **Other** heading (only when something
  was declared above it). Their objects are flattened: direct values first, then each nested object
  as a section headed by its path.
- A mod with no declaration still gets its files, all values inferred, with the note "This mod does
  not describe these settings; every value is shown as found in the file."
- If your mod uses ConfigLib, the `"file"` in your `assets/<domain>/config/configlib-patches.json`
  also claims that file for your mod. The card's **Settings** editor shows it as undeclared; your
  mod's tab in the Settings window (below) describes it from your ConfigLib `settings` instead.
- Otherwise a file is matched by name: the file name without `.json` equal to your mod id (ignoring
  case, then also ignoring `-`, `_`, `.` and spaces), then your mod id followed by `-` or `_` and
  more text (`mymod-client.json`), then your mod id followed by digits or by `config`, `settings` or
  `cfg` (`mymodconfig.json`, `mymod2.json`). A name that fits more than one mod equally is not
  matched. Unmatched files go to **Other configs**.
- Only files that exist are shown: until your mod has written its config (usually at the first world
  load), there is nothing to edit.

## Your mod's tab in the Settings window

Every installed mod with a config file BetterMods can find gets its own tab in the game's Settings
window (main menu and in game), after the vanilla tabs, holding the same editor. Which files a tab
shows, in this order of trust:

1. files your `bettermods-config.json` declares (your declaration describes them);
2. the `"file"` of your ConfigLib `configlib-patches.json`, described from its `settings` when you
   ship no declaration for it: `ingui` is the title, `comment` the hover help, `range` `min`/`max`/`step`
   the limits (a slider with both), `values` a dropdown, `default` the Reset value, `hide` hides it.
   `name ?? code` is the path, split on `/` (a whole number indexes a list). A setting with a
   `mapping`, or a path with ConfigLib's wildcard/range/condition parts (`-`, `1-3`, `..`, `@@`, `=`),
   is not described and shows under **Other** as found. An `ingui`/`comment` that is a lang key is
   translated when the game has the key loaded (in game), else the setting's key is the title;
3. guesses: a file matched by name (above), or any `.json` directly inside a `ModConfig` folder named
   after your mod id (`ModConfig/mymod/*.json`; not deeper). A tab holding only guesses is labelled
   `Name (?)` and says which files were guessed.

ConfigLib's YAML mode (`ModConfig/<domain>.yaml`, no `"file"`) is not read or edited: such a mod has
no tab unless it also has a JSON file. A mod with nothing found has no tab. Saving, `side` and
`applies` work exactly as in the card's editor; the tab's **Revert** drops unsaved edits.

## Checking your declaration

Every problem - a bad `format`, a `path` that does not parse or is not in the file, `min` above
`max`, unusable `options`, an unknown `control` or `side` - is skipped or falls back, and is written
to `client-main.log` as `[BetterMods] Config editor: ...`. Nothing in a declaration can stop the
editor from opening the file.
