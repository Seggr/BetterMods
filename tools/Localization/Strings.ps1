#Requires -Version 7.4
<#
.SYNOPSIS
    Finds every text BetterMods translates and checks the language files against them.

.DESCRIPTION
    Run it as "pwsh tools\Localization\Strings.ps1" (a new process, so an edited TrKeys.cs is used).
    Rules for code and translators: src\Localization\README.md.

    no arguments      Reads all Tr.T/C/N calls in src, writes tools\Localization\out\template.json (all keys)
                      and prints one line per language. Exit code 1 when a call cannot be extracted, a text
                      is shown without Tr, a language file is wrong or not complete, the game word map is wrong, or a
                      language of the game's language selector has no file here.
    -Language <code>  The same for one language, with every problem listed, and writes out\<code>.missing.json:
                      the keys still to translate, texts empty, ready to fill in. Words the game translates
                      itself are left out. -All includes them. The language may have no file yet.
    -Merge <file>     With -Language: puts the filled-in texts of <file> into src\Localization\lang\<code>.json,
                      sorted in source order, then checks it.
    -Game <folder>    The game install to check the languages and src\Localization\game-keys.json against
                      (default: VINTAGE_STORY, else BetterMods.csproj's default; skipped when absent).

.EXAMPLE
    pwsh tools\Localization\Strings.ps1
    pwsh tools\Localization\Strings.ps1 -Language de
    pwsh tools\Localization\Strings.ps1 -Language de -Merge tools\Localization\out\de.missing.json
#>
[CmdletBinding()]
param(
    [string]$Language,
    [string]$Merge,
    [switch]$All,
    [string]$Game = $env:VINTAGE_STORY
)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$localization = Join-Path $root 'src/Localization'
$out = Join-Path $PSScriptRoot 'out'
$null = New-Item -ItemType Directory -Force $out

if (-not $Game -and [IO.File]::ReadAllText((Join-Path $root 'BetterMods.csproj')) -match '<VINTAGE_STORY Condition="[^"]*">([^<]+)</VINTAGE_STORY>') {
    $Game = $Matches[1].Trim()
}

if (-not ('BetterMods.Localization.TrKeys' -as [type])) {
    Add-Type -Path @(
        (Join-Path $PSScriptRoot 'TrKeys.cs')
        (Join-Path $localization 'TrCatalog.cs')
        (Join-Path $localization 'PluralRules.cs')
    ) -ReferencedAssemblies @(
        (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
        (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
        'System.Collections', 'System.Collections.Immutable', 'System.Linq', 'System.Memory', 'System.Runtime'
        'System.Text.Encodings.Web', 'System.Text.Json', 'System.Text.RegularExpressions'
    ) -CompilerOptions '-nowarn:CS1701,CS1702'
}

$Tr = [BetterMods.Localization.TrKeys]
$failed = $false

function Write-Problems([string]$Title, $Problems) {
    if (-not $Problems) { return }
    Write-Host $Title -ForegroundColor Red
    $Problems | ForEach-Object { Write-Host "  $_" }
}

if ($Language -and $Language -cnotin $Tr::Languages) { throw "Unknown language '$Language'. Known: $($Tr::Languages -join ' ')" }
if ($Merge -and -not $Language) { throw '-Merge needs -Language.' }

# ---- the source

$keys = $Tr::FromRepository($root)
if ($keys.Errors.Count) {
    $failed = $true
    Write-Problems 'Tr calls that are wrong:' $keys.Errors
}

# ---- the game's own words

$gameKeys = [System.Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
$map = [BetterMods.Localization.TrCatalog]::Parse([IO.File]::ReadAllText((Join-Path $localization 'game-keys.json')))
foreach ($entry in $map.Texts.GetEnumerator()) { $gameKeys[$entry.Key] = $entry.Value }

$gameLang = "$Game/assets/game/lang" # not Join-Path: it fails when the drive does not exist
$haveGame = Test-Path "$gameLang/en.json"

function Read-GameLang([string]$Code) {
    $result = [System.Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
    $file = Join-Path $gameLang "$Code.json"
    if (-not (Test-Path $file)) { return , $result }

    # Newtonsoft, like the game: its files have line breaks inside texts and other things strict JSON refuses.
    $json = [Newtonsoft.Json.Linq.JObject]::Parse([IO.File]::ReadAllText($file))
    foreach ($property in $json.Properties()) { $result[$property.Name] = [string]$property.Value }
    return , $result
}

if ($haveGame) {
    $english = Read-GameLang 'en'
    $wrong = foreach ($entry in $gameKeys.GetEnumerator()) {
        $text = ($entry.Key -split '\|\|', 2)[-1]
        if (-not $english.ContainsKey($entry.Value)) { "`"$($entry.Key)`": the game has no lang key '$($entry.Value)'" }
        elseif ($english[$entry.Value] -cne $text) { "`"$($entry.Key)`": the game's '$($entry.Value)' is `"$($english[$entry.Value])`"" }
    }
    if ($wrong) { $failed = $true; Write-Problems 'game-keys.json:' $wrong }

    # Every language a player can choose. Not with -Language: that is somebody working on one of them.
    if (-not $Language) {
        $selector = [Newtonsoft.Json.Linq.JArray]::Parse([IO.File]::ReadAllText((Join-Path $gameLang 'languages.json')))
        $noFile = foreach ($entry in $selector) {
            $code = $entry.GetValue('code').ToString()
            if ($code -ceq 'en') { continue }
            if ($code -cnotin $Tr::Languages) { "$($code): not in TrKeys.Languages; see 'Adding a language' in src\Localization\README.md" }
            elseif (-not (Test-Path (Join-Path $localization "lang/$code.json"))) { "$($code): no src\Localization\lang\$code.json; start with -Language $code" }
        }
        if ($noFile) { $failed = $true; Write-Problems "Languages the game offers ($Game) that BetterMods has no translation for:" $noFile }
    }
}
else {
    Write-Host "No game files at '$Game': its language list and game-keys.json are not checked and the game's words count as translated." -ForegroundColor Yellow
}

# Only when it changed: translators run this for several languages at once.
$template = $Tr::Template($keys.Keys, $gameKeys)
$templateFile = Join-Path $out 'template.json'
if (-not (Test-Path $templateFile) -or [IO.File]::ReadAllText($templateFile) -cne $template) { [IO.File]::WriteAllText($templateFile, $template) }

# ---- the languages

$incomplete = 0
foreach ($code in ($Language ? @($Language) : $Tr::Languages)) {
    $path = Join-Path $localization "lang/$code.json"
    $json = (Test-Path $path) ? [IO.File]::ReadAllText($path) : '{}'

    if ($Merge) {
        $json = $keys.Merge($json, [IO.File]::ReadAllText((Resolve-Path $Merge).Path))
        [IO.File]::WriteAllText($path, $json)
        Write-Host "Merged $Merge into $path"
    }

    $problems = $keys.Check($code, $json)
    if ($problems.Count) { $failed = $true }
    if ($problems.Count -and $problems[0].StartsWith('not a usable')) {
        Write-Host "$($code.PadRight(7)) $($problems[0])" -ForegroundColor Red
        continue
    }

    $gameWords = $haveGame ? (Read-GameLang $code) : $null
    $missing = $keys.Missing($json)
    $needed = @($missing | Where-Object { -not ($gameKeys.ContainsKey($_.Key) -and (-not $haveGame -or $gameWords.ContainsKey($gameKeys[$_.Key]))) })
    if ($needed.Count) { $failed = $true; $incomplete++ }
    $missing = $All ? @($missing) : $needed
    $tooLong = $keys.TooLong($json)

    $line = '{0} {1} of {2} missing, {3} wrong, {4} too long' -f $code.PadRight(7), $missing.Count, $keys.Keys.Count, $problems.Count, $tooLong.Count
    Write-Host $line -ForegroundColor ($problems.Count -or $needed.Count ? 'Red' : $missing.Count -or $tooLong.Count ? 'Yellow' : 'Green')

    if ($Language) {
        Write-Problems 'Wrong:' $problems
        Write-Problems 'Longer than the slot has room for (a warning):' $tooLong
        if ($code -ceq 'th') {
            $runs = [regex]::Matches($json, '[\u0E00-\u0E7F]{41,}') | ForEach-Object { "$($_.Length) characters: $($_.Value)" }
            Write-Problems 'Thai without a space, the game cannot break the line there (a warning):' $runs
        }
        $file = Join-Path $out "$code.missing.json"
        [IO.File]::WriteAllText($file, $Tr::Blank($code, [BetterMods.Localization.TrKey[]]$missing))
        Write-Host "Still to translate: $file"
    }
}

Write-Host "$($keys.Keys.Count) keys in $templateFile"
if ($incomplete) { Write-Host "Texts still to translate in $incomplete language(s): run with -Language <code>, fill in out\<code>.missing.json, -Merge it" -ForegroundColor Red }
if ($failed) {
    Write-Host 'Strings: FAIL' -ForegroundColor Red
    exit 1
}
Write-Host 'Strings: PASS' -ForegroundColor Green
exit 0
