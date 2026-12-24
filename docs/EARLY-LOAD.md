# Early load: run your mod's code at startup, through BetterMods' hook

Vintage Story runs no mod code before the first world loads. So a mod that changes the **main menu**
(a Harmony patch on a menu screen, say) does nothing on the first menu after a fresh launch, only
after the player has been in and out of a world.

BetterMods gets around this with an optional .NET startup hook (see the README, "Loading at
startup"). With this feature, **your mod can use the same hook**. On a launch through the hook,
BetterMods calls one static method of yours, at the same moment it installs its own patches. That is
before the main menu appears, so your menu patches work on the first screen.

You need no reference to BetterMods, and nothing changes for players without it. Without the hook,
or with BetterMods missing or switched off, your mod loads at world load as usual.

## Opting in

Add a `betterMods` block under `custom` in your `modinfo.json`:

```json
{
  "type": "code",
  "modid": "mymod",
  "name": "My Mod",
  "version": "1.0.0",
  "side": "client",
  "dependencies": { "game": "1.23.0-pre.1" },
  "custom": {
    "betterMods": {
      "earlyLoad": "MyMod.EarlyEntry.Load",
      "earlyUnload": "MyMod.EarlyEntry.Unload"
    }
  }
}
```

Why `custom`: the mod DB's upload validator rejects unknown top-level keys in `modinfo.json`, and
`custom` is the field it explicitly leaves alone. The game ignores it too. If `custom` already holds
other things, add `betterMods` next to them.

This form needs BetterMods 1.2.9 or later (1.3.7 on Vintage Story 1.23). Older BetterMods only read a
top-level `"betterMods": { ... }` block. That old form still works, but a mod with it will not upload
to the mod DB, and the log notes it on every hooked launch. If both are there, `custom.betterMods` wins
and the top-level block is ignored.

- `earlyLoad` (required): `Namespace.Type.Method`. A nested type is written `Outer+Inner`.
- `earlyUnload` (optional): the same form. See "Switching off" below.
- Key names are case-insensitive, like the rest of `modinfo.json`. The type and method names are
  not: they must match your code exactly.

Both methods must be **`public static`**, take **no parameters**, not be generic (nor sit in a
generic type), and live in your mod's **one root `.dll`**. The return value is ignored.

A `custom.betterMods` block that cannot be used - not an object, `earlyLoad` missing or not a
string, a value that is not `Namespace.Type.Method`, `earlyUnload` without `earlyLoad`, or a
malformed `earlyUnload` - means the mod is not early-loaded, and the log says why. If `earlyLoad` names no such method in your dll, the
same. If only `earlyUnload` names no such method, the mod is still early-loaded, but switching it off
during the session then needs a restart.

## When it runs

Once per game process, only on a launch through the startup hook: on the game's main thread, right
after BetterMods has installed its own patches, before the game has read its mod list and before the
main menu appears. Never at world load, and never once a world has loaded - by then the game loads
your mod itself.

Mods are early-loaded one after another: a mod's code dependencies first, otherwise in mod id order.
If a code dependency's `earlyLoad` fails, the mods that depend on it are skipped.

Your dll is loaded the way the game loads it (`Assembly.UnsafeLoadFrom`, from the path the game uses
later), so the game's own load at world load gets the same assembly. It stays loaded even if your
`earlyLoad` then turns out to be missing or throws - so for that session, another version of your mod
needs a restart, as for any code mod that already ran.

## The entry-point contract

At early-load time there is no world, no `ICoreAPI` and no `ModSystem`. Assets, translations (`Lang`)
and the game's mod list are not loaded yet either. The game is up far enough for `ClientSettings`,
`ScreenManager` and Harmony (the game's own `Lib\0Harmony.dll`).

1. **Be idempotent.** The same method is called again later, by you (step 2) and by BetterMods if the
   player switches the mod off and on again. **Harmony does not de-duplicate**: patching the same
   method twice with the same patch runs the patch twice per call (checked against the 0Harmony
   2.4.2 the game ships). So guard it.
2. **Call the same entry point from your `StartClientSide`.** Players without the hook, and every
   launch where BetterMods skipped you, still need your patches. With the guard, the second call
   does nothing.
3. **Patch, don't do.** Install patches and hooks; leave anything that needs the game's API to your
   mod system.
4. **No extra dlls, no library dependencies (v1).** Use only your own dll and the game's own
   assemblies (`VintagestoryAPI`, `VintagestoryLib`, `0Harmony`, `Newtonsoft.Json`, ...). Code that
   touches types from another mod's dll, the core mods' dlls included (`VSSurvivalMod`,
   `VSEssentials`, `VSCreativeMod`), loads that dll early. That is untested and may break the
   other mod.
5. **Never throw on purpose, and never `UnpatchAll()` without your own id.** An exception is caught
   and logged, and your mod then loads at world load as usual. But a half-applied patch set stays in
   place.
6. **Don't unpatch in `Dispose()`.** `Dispose()` runs on every return to the main menu, so your menu
   patches would be gone. If another mod's `UnpatchAll(null)` removes them, BetterMods does not
   re-apply yours (v1). Your next `StartClientSide` call does.

A complete example:

```csharp
using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace MyMod
{
    public static class EarlyEntry
    {
        public const string HarmonyId = "mymod";

        private static readonly object Gate = new object();
        private static bool patched;

        /// <summary>modinfo.json "earlyLoad". Also called from StartClientSide.</summary>
        public static void Load()
        {
            lock (Gate)
            {
                // Patched earlier in this process and still there: nothing to do.
                if (patched && Harmony.HasAnyPatches(HarmonyId)) return;

                new Harmony(HarmonyId).PatchAll(typeof(EarlyEntry).Assembly);
                patched = true;
            }
        }

        /// <summary>modinfo.json "earlyUnload": undo everything Load did.</summary>
        public static void Unload()
        {
            lock (Gate)
            {
                new Harmony(HarmonyId).UnpatchAll(HarmonyId); // ALWAYS pass your id
                patched = false;
            }
        }

        /// <summary>True when BetterMods ran Load at startup in this process.</summary>
        public static bool Preloaded =>
            AppContext.GetData("BetterMods.EarlyLoaded.mymod") is bool value && value;
    }

    public class MyModSystem : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            EarlyEntry.Load(); // a no-op when BetterMods already ran it
        }
    }
}
```

## Detecting that you were preloaded

For each mod whose `earlyLoad` ran without throwing, BetterMods sets
`AppContext.SetData("BetterMods.EarlyLoaded.<modid>", true)`. `<modid>` is written exactly as in
your `modinfo.json`. Read it with `AppContext.GetData(...) is bool b && b`. It stays `true` for the
whole process, even after an `earlyUnload`. It means "BetterMods ran your `earlyLoad` in this
process", not "your patches are in place now".

## Switching off during the session

Your code stays in effect when the player switches your mod off: the game honours "off" only at the
next world load, and only for mod systems. So BetterMods' restart notice covers it:

- **No `earlyUnload`:** switching the mod off shows "Restart needed - mod turned off".
- **With `earlyUnload`:** once the change reaches the game's settings (applying the profile, or the
  main-menu switch), BetterMods calls it, only while no world is loaded, and no notice appears. If it
  throws, the notice appears for the rest of the session. If the player switches the mod back on,
  BetterMods calls `earlyLoad` again.
- **Another version** of an early-loaded mod always needs a restart (the game cannot load a second
  dll with the same name), like any code mod that already ran this session.

## When BetterMods early-loads a mod (strict v1)

All of these must hold. Otherwise the mod is skipped with one logged reason and loads normally at
world load:

1. The player launched through the startup hook, BetterMods is switched on, and **"Allow other mods
   to load early"** is on (below). BetterMods also knows the running game version: if it cannot read
   it, nothing is early-loaded (it could not check any `game` dependency).
2. The mod is a folder or `.zip` with `modinfo.json` at its root, directly in one of the game's mod
   folders (`ClientSettings.ModPaths` plus `--addModPath`). Loose `.dll`/`.cs` mods are not supported,
   and neither is any copy whose name starts with `.` (1.22 loads those, 1.23 skips them).
3. It is not switched off (neither `modid@version` nor the bare `modid` is among the disabled mods).
   Exactly one enabled copy is strictly the newest; two enabled copies of the same version are skipped.
4. It is not on the game's blocklist (when that list has already loaded).
5. Its `type` is `code` and its `side` includes the client (`client` or `universal`).
6. Its `game` dependency (and any on `creative` / `survival`) is met by the running game version.
7. It has **exactly one `.dll` at its root**. No dll elsewhere (`native/` is fine), no `.cs` files
   (the game would compile those instead), and no `.ignore` file. A folder mod with more than 20,000
   files is not checked, so not early-loaded.
8. No other loaded mod, loose dll in a mod folder, or BetterMods itself has a dll with the same name.
9. Every dependency other than the game is installed, enabled and new enough, and is content-only,
   BetterMods itself, or a code mod that is itself early-loaded. Those load first, in dependency order.
10. The dll is loaded from **exactly the path the game will load it from later**: the folder's root,
    or for a zip the game's own unpack folder (`Cache\unpack\<zip name>_<hash>`). BetterMods unpacks
    it there if the game has not yet, the same way it does for itself. A zip larger than 32 MB, or
    one that unpacks to more than 128 MB or 1000 entries, is not unpacked early.

11. If it [declares a license](LICENSE-PROMPTS.md), the player has accepted it. Nothing can be asked this
    early, so it is early-loaded from the launch after that.

BetterMods itself is never early-loaded by this mechanism; the hook loads it directly.

## For players

- **The hook.** Early load only happens on a launch through BetterMods' startup hook. On Windows,
  click **Add Shortcut** in the `...` menu on BetterMods' row in the Mods screen (a button on its card
  in the classic layout) and start the game from the `Vintage Story (BetterMods)` shortcut. For Linux
  and macOS, see the README.
- **The switch.** "Allow other mods to load early" is on by default. To turn it off, open **Settings**
  on the BetterMods card (its `...` menu in the Mods screen); in `ModConfig\bettermods.json` it is
  `AllowEarlyLoad`. BetterMods then early-loads no other mod, and they load at world load as usual.
  The setting is read once per launch.
- **After updating BetterMods**, the first hooked launch still runs the old hook, which BetterMods
  replaces during that launch. If that old hook predates early load, other mods load early from the
  next launch on.
- **Logs.** Each early load, skip (with its reason), unload and failure is written to
  `client-main.log` (as `[BetterMods] Early load: ...`) and to `Logs\bettermods-hook.log`, and so is
  a note for each mod that still has a top-level `betterMods` block.
