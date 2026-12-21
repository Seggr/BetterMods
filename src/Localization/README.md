# Translations

At the main menu the game has only its own lang files loaded, so BetterMods carries its translations inside its dll:
`lang/<code>.json`, embedded, keyed by the English text. English has no file. Lookup order: the locale's file, the game's own
word (`game-keys.json`), the neighbour (es-es and es-419 for each other, pt-br for pt-pt), English.

## Code

| Call | For |
|---|---|
| `Tr.T("Could not load {0}", name)` | any text the player sees |
| `Tr.N(count, "{0} mod", "{0} mods", ...)` | a text with a count; `{0}` is the count, more arguments start at `{1}` |
| `Tr.C("verb", "Open")` | English that is ambiguous alone, two meanings in one word; the context never shows |
| `Tr.Both(() => Tr.T(...))` | a message that is logged AND shown: a `TrMessage` with `.English` (log) and `.Local` (screen) |
| `Tr.English(() => Summary(plan))` | a log line or file text from a method that builds translated text |
| `TrMessage.Raw(e.Message)` | text that is not ours, where a `TrMessage` is expected |

- **English output stays exactly as it was**, to the byte. Tests check many texts; do not change them to fit.
- Texts are plain literals (`"a" + "b"` is fine): no variables, constants, `$"..."` or `? :` inside the call. Write
  `x ? Tr.T("A") : Tr.T("B")`. The script and a test refuse the rest.
- One whole sentence per call, punctuation included. Never glue a sentence from translated pieces, and no `+ "s"`. Two counts in one
  sentence: build one part with its own `Tr.N` and pass it as an argument. Join lists with `", "` outside.
- Only `{0}`, `{1}`... Format numbers, dates and sizes first, the way the code does now, and pass the result. With arguments a real
  brace is `{{`; without arguments the text is taken as it is.
- Keep markup (`<font ...>`, `<strong>`) and leading or trailing spaces and line breaks outside the text where that is easy. Escape
  arguments for VTML as before.
- Ask at use time. No translated text in a `static`, `const`, default value or anything cached for the session: the language can change.
  Turn a `const` label into `static string Label => Tr.T("...")`.
- **Never compare, parse, sort by or switch on translated text**; compare state (an enum, a flag). Look for code that does before
  converting a label. Members other mods read by reflection keep their name, type and kind (field,
  property, const). BetterMods never depends on another mod for its translations.
- **Stays English**: log lines, anything written to a file, ids, keys and codes, exception texts, the diagnostics viewer and export,
  reports for mod authors, product and file names (BetterMods, `ModConfig`, `.vsplaystyle`).
- Files with logic only (no game types) may use `Tr`: it is pure and linked into the tests, where it returns English.
- A comment `// tr: ...` on the call's first line or alone on the line above goes to the translators. Say what a short label is, and for a
  slot that does not grow its room: `// tr: button; max 14` (characters, a warning only). Use the existing measuring and eliding
  helpers; do not change a layout. Report what cannot fit.
- `Tr.T("Open")` and the other words in `game-keys.json` show the game's own translation: check that the meaning is the same, else use
  `Tr.C`. Add a word there only when the game's English is exactly equal and its translations fit.

## Translators

- Use the words the game uses for the same thing (its lang files: mod, world, playstyle, main menu). Same tone as the game's menus: short
  and plain; the form of address the game uses in your language.
- Keep every `{0}`; move them where the grammar needs. Keep tags as they are and add no `<`, `>` or `&`. Keep line breaks (`\n`) and
  spaces at the ends. No emoji (nothing above U+FFFF).
- Keep names: BetterMods, Vintage Story, mod names, file and folder names, setting names in quotes such as `"basePlaystyle"`.
- A text naming a button ("Use Add Shortcut on...") uses your translation of that button.
- `max` in the template is the room in characters. A shorter word beats a cut one.
- Texts starting in lower case follow a colon in another message; keep them that way if your language does.
- A key `context||Text` translates only `Text`; the context explains it.
- Counted texts are an object with your language's forms; for whole numbers these are:

| Forms | Languages |
|---|---|
| `other` | ja ko vi zh-cn zh-tw |
| `one` `other` | de es-419 es-es fr hu is it pt-br tr |
| `one` `few` `other` | cs sk |
| `one` `few` `many` | be pl ru uk |

  `one` also covers 21, 31... in be ru uk is, and 0 in fr pt-br: keep `{0}` there. In the others `one` may say "a mod".

```json
{
  "Could not load {0}": "{0} konnte nicht geladen werden",
  "{0} mods": { "one": "{0} Mod", "other": "{0} Mods" }
}
```

## Script

    pwsh tools\Localization\Strings.ps1                                  all keys to tools\Localization\out\template.json, state of every language
    pwsh tools\Localization\Strings.ps1 -Language de                     problems of one, and out\de.missing.json to fill in
    pwsh tools\Localization\Strings.ps1 -Language de -Merge <file>       puts the filled-in texts into lang\de.json, sorted

Fill in `out\<code>.missing.json` (an empty text counts as missing), merge it, fix what the script calls wrong. `.\test.ps1 -Target Localization`
checks the same. When an English text changes, its key changes: rename it in the language files or it is reported as unknown.
