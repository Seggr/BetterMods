#Requires -Version 7.4
<#
.SYNOPSIS
    Finds every text BetterMods translates and checks the language files against them.

.DESCRIPTION
    Run it as "pwsh tools\Localization\Strings.ps1" (a new process, so an edited TrKeys.cs is used).
    Rules for code and translators: src\Localization\README.md.

    no arguments      Reads all Tr.T/C/N calls in src, writes tools\Localization\out\template.json (all keys)
                      and prints one line per language. Exit code 1 when a call cannot be extracted, a language
                      file is wrong or the game word map is wrong. Missing translations never fail.
    -Language <code>  The same for one language, with every problem listed, and writes out\<code>.missing.json:
                      the keys still to translate, texts empty, ready to fill in. Words the game translates
                      itself are left out. -All includes them.
    -Merge <file>     With -Language: puts the filled-in texts of <file> into src\Localization\lang\<code>.json,
                      sorted in source order, then checks it.
    -Game <folder>    The game install to check src\Localization\game-keys.json against
                      (default: VINTAGE_STORY, else A:\Vintagestory-1.22.7; skipped when absent).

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
    [string]$Game = ($env:VINTAGE_STORY ? $env:VINTAGE_STORY : 'A:\Vintagestory-1.22.7')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$localization = Join-Path $root 'src/Localization'
$out = Join-Path $PSScriptRoot 'out'
$null = New-Item -ItemType Directory -Force $out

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

$gameLang = Join-Path $Game 'assets/game/lang'
$haveGame = Test-Path (Join-Path $gameLang 'en.json')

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
}
else {
    Write-Host "No game files at '$Game': game-keys.json is not checked and the game's words count as missing." -ForegroundColor Yellow
}

[IO.File]::WriteAllText((Join-Path $out 'template.json'), $Tr::Template($keys.Keys, $gameKeys))

# ---- the languages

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
    $missing = @($keys.Missing($json) | Where-Object {
        $All -or -not ($gameWords -and $gameKeys.ContainsKey($_.Key) -and $gameWords.ContainsKey($gameKeys[$_.Key]))
    })
    $tooLong = $keys.TooLong($json)

    $line = '{0} {1} of {2} missing, {3} wrong, {4} too long' -f $code.PadRight(7), $missing.Count, $keys.Keys.Count, $problems.Count, $tooLong.Count
    Write-Host $line -ForegroundColor ($problems.Count ? 'Red' : $missing.Count -or $tooLong.Count ? 'Yellow' : 'Green')

    if ($Language) {
        Write-Problems 'Wrong:' $problems
        Write-Problems 'Longer than the slot has room for (a warning):' $tooLong
        $file = Join-Path $out "$code.missing.json"
        [IO.File]::WriteAllText($file, $Tr::Blank($code, [BetterMods.Localization.TrKey[]]$missing))
        Write-Host "Still to translate: $file"
    }
}

Write-Host "$($keys.Keys.Count) keys in $(Join-Path $out 'template.json')"
if ($failed) {
    Write-Host 'Strings: FAIL' -ForegroundColor Red
    exit 1
}
Write-Host 'Strings: PASS' -ForegroundColor Green
exit 0
