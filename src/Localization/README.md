# Translations

At the main menu the game has only its own lang files loaded, so BetterMods carries its translations inside its dll:
`lang/<code>.json`, embedded, keyed by the English text. English has no file. Lookup order: the locale's file, the game's own
word (`game-keys.json`), the neighbour (es-es and es-419 for each other, pt-br for pt-pt), English.

**Every language of the game's language selector (`assets\game\lang\languages.json`, all supported game versions together) must
have a complete file.** A new or changed text goes into all of them in the same change; when the game adds a language, so do we
(see "Adding a language").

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
- Every text a player sees goes through `Tr`, buttons and tooltips too. The check finds only literals that stand in the screen call itself.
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
- No invisible characters: zero-width spaces and joiners, direction marks, soft hyphens. BetterMods drops them from some texts,
  the game may draw a box for them in others.
- Arabic: plain letters (U+0600 to U+06FF) in reading order, like the game's own `ar.json`; no presentation forms. The game draws them
  unjoined and left to right, ours like its own; that is not ours to fix (another mod can, at the drawing).
- Thai: lines break only at spaces. Put a normal space between phrases, at most about 40 characters apart. A longer run can lose a
  letter where the game cuts it.
- Counted texts are an object with your language's forms; for whole numbers these are:

| Forms | Languages |
|---|---|
| `other` | ja ko th vi zh-cn zh-tw |
| `one` `other` | bg da de eo es-419 es-es fi fr hu is it nl no pt-br pt-pt sv-se tr |
| `one` `few` `other` | cs lt sk sr |
| `one` `few` `many` | be pl ru uk |
| `zero` `one` `two` `few` `many` `other` | ar |

  `one` also covers 21, 31... in be is lt ru sr uk, and 0 in fr pt-br: keep `{0}` there. In the others `one` may say "a mod", and so
  may `zero` and `two` in ar. ar: `few` is 3 to 10, 103 to 110..., `many` 11 to 99, 111..., `other` 100 to 102, 200... lt: `few` is 2 to 9, 22 to
  29..., `other` 0, 10 to 20, 30...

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
checks the same. Words the game has itself are left out of the file; to use another word than the game's, add its key.
The script and the tests fail for a language with a missing text, for a text that stands in a screen call without `Tr` (`TrKeys.ScreenCalls`
lists the calls; add new ones there) and for a selector language without a file. For the last one the script reads the installed
game's `languages.json` (skipped without a game install), the tests have a fixed list. When an English text changes, its key changes: rename it in the language files or it is reported as unknown.

## Adding a language

1. `TrKeys.Languages` in `tools\Localization\TrKeys.cs`, and the list in `LocalizationFilesTests`.
2. `PluralRules.cs`: its CLDR cardinal rule for whole numbers, unless it is `one` = exactly 1, `other` = the rest. Add it to
   `PluralRulesTests` and to the table above.
3. `MonospaceFontRules.cs`, when Consolas and Menlo lack its letters. All other text uses the game's font for the language.
4. `Strings.ps1 -Language <code>` writes the fill-in file, also when the language has no file yet; `-Merge` creates `lang\<code>.json`.
   It is embedded by itself.
5. The list of languages in the repository's `README.md`.
