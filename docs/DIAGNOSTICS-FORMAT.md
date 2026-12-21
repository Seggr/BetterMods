# BetterMods diagnostics file format (version 1)

This is the contract between the BetterMods diagnostics **recorder** (`src\Diagnostics\`) and anything
that reads its files - first of all the offline HTML viewer. It is meant to be complete: a reader can be
written from this document alone. The constants live in `src\Diagnostics\DiagnosticsFormat.cs`; keep the
two in step, and bump the format version for any change a version-1 reader would misread.

## Switching it on

**Settings** on the BetterMods card in the Mods screen, or by hand (with the game closed) in
`ModConfig\bettermods.json`, object `Diagnostics` (absent = all defaults):

| Key | Type | Default | Meaning |
|---|---|---|---|
| `Enabled` | bool | `false` | Record this launch. Read once at startup; a change takes effect at the next launch. |
| `MaxDiskMB` | int | `50` | Cap for the `sessions\` + `rollups\` folders together (clamped 5..10240; <= 0 = default). The viewer, the data bundle and `state.json` are NOT counted (see "Retention"). |
| `SlowCallMs` | int | `50` | A single tick / callback call at or above this is a slow call (clamped 1..60000). |
| `RecordHardware` | bool | `true` | Write `hardware` records (OS, CPU, cores, RAM, GPU). |

When `Enabled` is false nothing below is recorded. The main-menu Mods screen's **Diagnostics** button
asks to switch it on (it sets `Enabled` to `true` and saves; recording starts with the next launch) when it
is off and there is no Diagnostics folder; otherwise it opens the report (below).

## Folder layout

```
<VintagestoryData>\ModConfig\BetterMods\Diagnostics\
    sessions\<session>.p001.jsonl        the part being written (plain), one per running game
    sessions\<session>.p001.jsonl.gz     closed parts (gzip)
    sessions\<session>.p002.jsonl.gz     ...
    rollups\<session>.hourly.jsonl.gz    hourly rollup of one session
    state.json                           the recorder's own memory (last mod list / profile); NOT a data file
    diagnostics-viewer.html              the offline viewer (see below); NOT a data file
    diagnostics-data.js                  the data bundle the viewer loads (see "Data bundle"); NOT a data file
```

- The folder is under `ModConfig\BetterMods\`, which the config editor never lists.
- **The viewer**: the self-contained page embedded in `BetterMods.dll` (source
  `src\Diagnostics\Viewer\diagnostics-viewer.html`) is written to `diagnostics-viewer.html` here - only when
  its bytes differ - at every recording launch (writer thread, right after start-up maintenance) and before
  every open. It is opened in the default browser by "Open report" (in-game Mod Performance window) and by
  the **Diagnostics** button (main-menu Mods screen); both first regenerate the data bundle (background
  thread) and open the browser once it is written. A `file://` page cannot read its neighbours, so the
  bundle carries the data as a script the page loads with `<script src="diagnostics-data.js">`; picking
  or dropping this folder (or single files) in the page still works. Readers of the folder should only
  look at `sessions\` and `rollups\`; other files here are not data.
- **Session id**: `yyyyMMdd-HHmmss-xxxx` = UTC start time of the game launch + 4 lower-case hex digits.
  Ids sort chronologically as plain strings. One session = one game launch (process), across any number
  of worlds.
- **Parts**: a session's data is split into parts `p001`, `p002`, ... (3+ digits). A part is closed and
  gzipped when it would grow past 8 MiB uncompressed, and when the game exits. Read a session as the
  concatenation of its parts in part order (each part starts with its own `header` line).
- A **plain** `.jsonl` is a part still being written (the game is running), or one left by a crash
  (gzipped at the next launch). Readers may read it; its last line can be incomplete.
- Files ending in `.tmp` are in-progress writes: ignore them.
- A `.gz` can be truncated after a crash during compression; read as much as decompresses and stop.

## Lines

Every file is UTF-8 **JSON Lines**: one JSON object per line, `\n` separated. Every object has:

| Field | Type | Meaning |
|---|---|---|
| `type` | string | Record type (below). Readers MUST skip unknown types. |
| `t` | int64 | Unix time in milliseconds, UTC. Meaning per type (window start, call end, ...). |

General rules:

- Optional fields are **omitted** when unknown - never `null`. Readers must also ignore unknown fields.
- Strings use standard JSON escaping; non-ASCII and `<`, `>`, `&`, `'`, `+` are written as `\uXXXX`.
  Any JSON parser decodes them.
- Durations ending in `_ms` / `ms` are milliseconds (float, 3 decimals); `_us` are integer microseconds.
- Sizes ending in `_bytes` are integer bytes.
- The first line of every file is a `header`. Lines inside a part are in write order, which is NOT
  strictly `t` order (e.g. a `join` is written when the join finished but stamped with its start; a
  `tick` row is stamped with its minute's start). Sort by `t` when it matters.
- The last line of a plain or truncated file may be cut short: skip lines that do not parse.

### Dimensions used by several records

- **`mod`** (tick, slow, fail): the timing *group key*. A mod id in lower case, or one of the special keys
  `*base` (the base game's content mods: game, survival, creative, essentials, and any core mod),
  `*engine` (VintagestoryLib / VintagestoryAPI / the executables) and `*unknown` (code that maps to no mod,
  e.g. dynamic methods). Code is attributed by the assembly that declares the handler method; an assembly
  shared by two mods belongs to the first mod seen loading it. `join` and `world_join` use the real mod id
  (`game`, `survival`, ...) instead.
- **`ver`**: the mod's `modinfo` version. For `*base` / `*engine` it is the game version; absent for
  `*unknown` or when not known.
- **`side`**: `client` or `server` (the singleplayer integrated server; multiplayer servers are never seen).
- **`kind`**: `listener` (`GameTickListener`, entity/system tick listeners), `block_listener`
  (`GameTickListenerBlock`, block entity tick listeners), `delayed` (delayed callbacks: entity, block and
  single-block), and for `fail` only `phase` (a mod system's loader phase).

### Latency histograms (log2, microseconds)

Fields `n` (count), `sum_us`, `max_us`, `b` (bucket counts). With `prefix` for frame histograms
(`frame_n`, `frame_sum_us`, `frame_max_us`, `frame_b`).

- Bucket `0` holds durations of 0 us (under 1 us). Bucket `i >= 1` holds `2^(i-1) <= us < 2^i`, i.e.
  `i = floor(log2(us)) + 1`. There are at most 40 buckets; bucket 39 also takes everything larger.
- `b` is trimmed after the last non-zero bucket (it may be `[]` when `n` is 0). A missing index = 0.
- Bucket bounds: `i=1` 1 us, `i=10` 512..1023 us (~0.5-1 ms), `i=14` 8.2..16.4 ms, `i=15` 16.4..32.8 ms,
  `i=17` 65.5..131 ms, `i=20` 0.52..1.05 s.
- **Merging** (across rows, threads, minutes, hours): add `n`, `sum_us` and each bucket; `max_us` = the
  larger. This is exact.
- **Average** = `sum_us / n`. **Quantile estimate** for q: walk the buckets until the running count reaches
  `ceil(q * n)`; report that bucket's upper bound `2^i` us, capped at `max_us` (an upper-bound estimate).
- Durations are measured with `Stopwatch`, converted to whole microseconds (truncated).

## Record types in session files

### `header` - first line of every file

| Field | Type | Meaning |
|---|---|---|
| `t` | int64 | When the file was opened. |
| `format` | int | Format version: `1`. A reader should refuse a higher major version (or warn). |
| `kind` | string | `session` or `rollup`. |
| `session` | string | Session id. |
| `part` | int | Part number (session files only). |
| `resource` | object | The session resource, below. Identical in every part of a session. |

`resource`: `session` (string), `start` (int64 Unix ms of the launch), `game` (game version, e.g.
`1.22.7`), `bettermods` (BetterMods version), `dotnet` (runtime version), `profile` (object `{id, name}`,
the active mod profile at launch; optional), `settings` (object `{slow_call_ms, max_disk_mb,
record_hardware}`).

```json
{"type":"header","t":1797604853000,"format":1,"kind":"session","session":"20261218-144053-3fa2","part":1,"resource":{"session":"20261218-144053-3fa2","start":1797604853000,"game":"1.22.7","bettermods":"1.2.12","dotnet":"10.0.1","profile":{"id":"3b0c6f0e-6a55-4c33-9a8e-2d1f0c7b9e41","name":"Survival"},"settings":{"slow_call_ms":50,"max_disk_mb":50,"record_hardware":true}}}
```

### `hardware` - only when `RecordHardware` is on

Written at launch (without `gpu`) and again at the first world join of the session (with `gpu`, which only
the game's graphics context can tell). **The last `hardware` line of a session wins.** All fields optional:
`os` (OS description), `arch` (`x64`, `arm64`, ...), `cpu` (CPU name; Windows registry or Linux
`/proc/cpuinfo`), `cores` (logical processors), `ram_bytes` (total memory visible to .NET), `gpu`
(OpenGL renderer string).

```json
{"type":"hardware","t":1797604853010,"os":"Microsoft Windows 10.0.22621","arch":"x64","cpu":"AMD Ryzen 7 5800X 8-Core Processor","cores":16,"ram_bytes":34284339200,"gpu":"NVIDIA GeForce RTX 3070/PCIe/SSE2"}
```

### `tick` - per-mod tick time, one minute

One row per (`t`, `mod`, `ver`, `side`, `kind`) and thread. `t` is the start of a whole UTC minute; the
row covers calls that ENDED in `[t, t + 60000)`. Fields: `mod`, `ver` (optional), `side`, `kind`, and a
histogram (`n`, `sum_us`, `max_us`, `b`).

- **Rows are additive**: the same key can appear more than once for the same minute (a minute closed early
  at a world leave and continued, or written by two threads). Sum them (histogram merge rules).
- **When a minute is written**: the ticking thread closes its minute on its first call after the minute
  ends (within a tick while it ticks). When it has stopped calling - a paused singleplayer game (escape menu,
  lost focus) suspends the client's AND the server's tick listeners, a thread went idle or ended - the
  recorder's writer thread closes it about 2 s after the minute ended (checked every second). A world leave
  / a loader's dispose closes the minute early, and the exit writes every open minute. So a minute's rows are
  written within a few seconds of its end, and a minute with no calls has no rows.
- Tick time includes everything the handler does, including time spent in other mods it calls into.
- The recorder's own singleplayer-server sampler (`server_perf`) is NOT timed: `bettermods` is a client-only
  mod and never has `side: "server"` rows, consistent with `world_join` listing it as `client`.

```json
{"type":"tick","t":1797604920000,"mod":"carryon","ver":"1.10.3","side":"client","kind":"listener","n":13,"sum_us":54508,"max_us":52000,"b":[0,0,1,2,1,2,1,3,0,0,1,1,0,0,0,0,1]}
```

### `slow` - calls at or above `SlowCallMs`

`t` = when the call ended. Fields: `mod`, `ver` (opt), `side`, `kind`, `handler`
(`DeclaringType.FullName + "." + MethodName` of the mod's handler), `ms`, `count`.

Rate limit: at most one line per (`side`, `kind`, `handler`) per 10 s. Slow calls in between are folded
into the next line for that handler: `count` = number of slow calls the line stands for, `ms` = the
LARGEST of them. Folded calls nobody follows up are written within about a minute (and at exit) as a line
with `t` = the flush time. Total slow calls = sum of `count`. The `tick` histograms hold every call anyway.

```json
{"type":"slow","t":1797604961233,"mod":"carryon","ver":"1.10.3","side":"server","kind":"block_listener","handler":"CarryOn.Server.BlockEntityCarried.OnTick","ms":52.417,"count":1}
```

### `fail` - exceptions escaping a timed call

Only exceptions that escape the call are seen: a tick listener with its own error handler catches its own,
and a loader phase's exception is normally caught by the game (then only the `join` trace says `failed`).
Recording never changes how the exception propagates.

Fields: `mod`, `ver` (opt), `side`, `kind` (`listener`, `block_listener`, `delayed`, `phase`), `handler`
(for `phase`: `<system type>.<StartPre|Start|AssetsLoaded|AssetsFinalize|StartClientSide|StartServerSide|Dispose>`),
`ex` (exception type full name), `msg` (message, max 2000 chars; optional), `stack` (exception
`ToString()`, max 8000 chars; ONLY on the first line of a group), `first` (bool), `count`.

Group = (`side`, `kind`, `handler`, `ex`). The first occurrence in a session is written at once with
`first: true`, `count: 1` and `stack`. After that at most one line per group per 60 s, `first: false`,
`count` = occurrences since the group's previous line, `msg` = the latest message. Leftovers are flushed
within about a minute and at exit. Total = sum of `count`.

```json
{"type":"fail","t":1797604961500,"mod":"examplemod","ver":"0.4.1","side":"server","kind":"delayed","handler":"ExampleMod.Systems.Spawner.OnDelayedSpawn","ex":"System.NullReferenceException","msg":"Object reference not set to an instance of an object.","stack":"System.NullReferenceException: Object reference not set to an instance of an object.\n   at ExampleMod.Systems.Spawner.OnDelayedSpawn(Single dt) in Spawner.cs:line 88","first":true,"count":1}
{"type":"fail","t":1797605021500,"mod":"examplemod","ver":"0.4.1","side":"server","kind":"delayed","handler":"ExampleMod.Systems.Spawner.OnDelayedSpawn","ex":"System.NullReferenceException","msg":"Object reference not set to an instance of an object.","first":false,"count":57}
```

### `log` - game log lines

From the game loggers' `EntryAdded` event: the client logger (menu and worlds) and the singleplayer
server's. Fields: `src` (`client` / `server`), `lvl`, `msg` (formatted message, max 2000 chars), `trunc`
(`true` only when `msg` was cut), and for a collapsed line `count` (int, occurrences the line stands for;
absent = 1) and `first_t` (int64 Unix ms of the first of them; present only with `count`; `t` is the LAST).

- Levels recorded: `event`, `story_event`, `build`, `notification`, `warning`, `error`, `fatal`. Never
  `chat` and `audit` (player text / actions), `debug`, `verbose_debug`, `worldgen`.
- **Repeat collapsing.** Key = (`src`, `lvl`, exact `msg` after truncation). The first occurrence is written
  at once (no `count`). Further occurrences within **60 s** of the key's last written line are folded, not
  written. The next occurrence after those 60 s writes one line with `count` = the folded ones + itself,
  `first_t` = the first folded one, `t` = itself. Folded occurrences nobody follows up are written about a
  second after the 60 s have passed (and all of them at the exit), with `t` = the last folded occurrence. A
  line spammed every frame therefore costs about one line a minute. Total occurrences of a message = the
  sum of `count` (absent = 1) over its lines. Lines are not in `t` order (a collapsed line is written late).
- **Budgets, per source and per minute**: at most 300 DISTINCT info-level lines (`event`, `story_event`,
  `build`, `notification`) and, separately, 1000 distinct `warning` / `error` / `fatal` lines. Repeats never
  spend budget beyond one line per key per 60 s, and info chatter cannot use the warning/error budget.
  Distinct lines over a budget are dropped and counted in `perf.log_dropped` / `perf.log_dropped_lvl`.
- At most 2000 distinct messages are remembered for collapsing at once (idle ones are forgotten after 60 s);
  past that, new messages are written without collapsing (still within the budget).
- Lines logged by the recorder itself (and by its writer and bundle threads) are not recorded.
- A collapsed line, for example: `{"type":"log","t":1797604982105,"src":"client","lvl":"error","msg":"Missing
  mapping for texture code #metal ...","count":466,"first_t":1797604922300}`.

```json
{"type":"log","t":1797604922210,"src":"server","lvl":"warning","msg":"[examplemod] Could not find block code examplemod:crate-\u003coak\u003e"}
```

### `http` - BetterMods' own mod DB requests

`t` = request start. Fields: `method`, `host` (with `:port` when not default), `path` (never the query),
`status` (HTTP status; absent when no response), `ms` (time to the response HEADERS - body download not
included), `ok` (2xx), `err` (absent on a response; `canceled` or the exception type name otherwise).

```json
{"type":"http","t":1797604923001,"method":"GET","host":"mods.vintagestory.at","path":"/api/mod/carryon","status":200,"ms":183.442,"ok":true}
```

### `perf` - process counters, about every 60 s (also in the main menu)

Sampled on the recorder's writer thread, wall clock, also while the game is paused. `t` = sample time;
the interval is `[t - dur, t]`. Every "during the interval" field is the DIFFERENCE of a counter the .NET
runtime keeps for the whole process since it started (never a running total, never a rate); the rest are
point-in-time values at `t`. The whole process = the game client, the singleplayer server, every mod and
every thread.

| Field | Kind | Meaning |
|---|---|---|
| `dur` | ms | Interval length (wall clock). |
| `cpu_ms` | delta, float ms | Process CPU time (user + kernel, all threads: `Process.TotalProcessorTime`). Optional. Divide by `dur` for "cores busy on average". |
| `cpu_pct` | float 0..100 | `cpu_ms / (dur * logical cores) * 100`: % of the WHOLE machine, so one fully busy core of 28 is 3.57 %. Optional. |
| `ws_bytes` | at `t` | Working set (physical memory of the process). |
| `gc_heap_bytes` | at `t` | Managed heap size as of the LAST GC (`GC.GetGCMemoryInfo().HeapSizeBytes`), fragmentation included. |
| `alloc_bytes` | delta | Bytes allocated on the managed heap (`GC.GetTotalAllocatedBytes`). Optional. Explains the GC counts: gen0 collects whenever its budget (a few MB) is used up. |
| `gc0` / `gc1` / `gc2` | delta | GC count by generation, CUMULATIVE UPWARDS (`GC.CollectionCount(gen)` counts collections of that generation OR HIGHER): `gc0` = all GCs, `gc1` = gen1 + gen2 GCs, `gc2` = gen2 (full) GCs; `gc0 >= gc1 >= gc2`. Gen0-only GCs = `gc0 - gc1`. |
| `gc_pause_ms` | delta, float ms | Wall time the runtime held managed threads suspended for GC (`GC.GetTotalPauseDuration`). Can approach `dur` when the game churns a multi-GB heap (see below). |
| `tp_threads` / `tp_pending` | at `t` | Thread pool threads / queued work items. |
| `q_dropped` | delta | Records dropped because the recorder's queue was full. |
| `log_dropped` | delta | Distinct log lines over a per-minute budget (repeats are folded, not dropped - see `log`). |
| `log_dropped_lvl` | delta, object | `log_dropped` by level name (`{"error": 3, "notification": 120}`); only non-zero levels; absent when none. |
| `log_folded` | delta | Log occurrences folded into a later line's `count` (not lost). |
| `rate_dropped` | delta | Slow/fail occurrences of groups over the 2000-group limit. |

The final `perf` at exit covers a shorter interval. Reading GC numbers: the game is a desktop app with the
default WORKSTATION, concurrent GC (no GC setting in `Vintagestory.runtimeconfig.json`, 1.22.7); gen0/gen1
collections always stop every managed thread. A real 1.22.7 session with a 4-6 GB heap showed ~1,500
GCs/min and ~25 s/min of pause while a world loaded, and 7-8 full (gen2) GCs worth ~25 s right after a world
leave - the main menu itself forces up to 7 `GC.Collect()` while managed memory is over 300 MB
(`GuiScreenMainRight.ensureLOHCompacted`, verified live 1.22.7). Those are real pauses, not a unit error.

```json
{"type":"perf","t":1797604980000,"dur":60002,"cpu_pct":23.481,"cpu_ms":225400.5,"ws_bytes":3221225472,"gc_heap_bytes":1288490188,"alloc_bytes":5368709120,"gc0":14,"gc1":3,"gc2":0,"gc_pause_ms":41.25,"tp_threads":12,"tp_pending":0,"q_dropped":0,"log_dropped":5,"log_dropped_lvl":{"notification":5},"log_folded":466,"rate_dropped":0}
```

### `client_perf` - frames and world size, about every 60 s while in a world

Sampled on the client main thread, once per rendered frame. `t` = end of the window, `dur` = window length
(ms). Fields: `frames`, `fps` (= frames * 1000 / dur), `frame_avg_ms`, `frame_max_ms`, frame-time histogram
(`frame_n`, `frame_sum_us`, `frame_max_us`, `frame_b`), `chunks` (client loaded chunks; optional),
`entities` (client loaded entities; optional), `paused_ms` (frame time within the window during which the
game was paused - singleplayer escape menu or lost focus; optional). Windows do not line up with `perf`
windows.

- The first window of a world opens at the first frame AFTER the client's `LevelFinalize` (the world is
  playable; the loading screen is gone), so loading-screen time and the finalize frame's own hitch are not
  counted.
- Windows are about 60 s; the LAST window of a world is written at the world leave with whatever length it
  had (`dur` < 60000), when it had any frames. Sum `frames` and `dur` over windows for exact averages.
- While paused the game still renders (the escape menu) and the singleplayer server is suspended; use
  `paused_ms` to separate those frames.

```json
{"type":"client_perf","t":1797604981000,"dur":60011,"frames":3541,"fps":59.006,"frame_avg_ms":16.922,"frame_max_ms":95,"frame_n":3541,"frame_sum_us":59919500,"frame_max_us":95000,"frame_b":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,1012,2528,0,1],"chunks":2873,"entities":412,"paused_ms":0}
```

### `server_perf` - singleplayer server world size, about every 60 s while the server runs

Sampled on the server thread. Fields (optional): `chunks`, `entities`.

- The sampler is a server tick listener (every 5 s of server time) that samples on its first call and then
  whenever 60 s of WALL time have passed since its last sample. Server tick listeners run on the server's
  unpaused clock, and a paused singleplayer game suspends the server: then nothing runs on its thread (and
  the counts cannot change), so there are no rows while paused - the next one comes within 5 s of resuming
  when a minute or more has passed. Rows per world ~ minutes the server actually ran.
- Its own calls are not timed: they never appear in `tick` rows (`bettermods` has no server rows).

```json
{"type":"server_perf","t":1797604981500,"chunks":3510,"entities":688}
```

### `join` - a world join trace

Written when the client finished loading the world (`LevelFinalize`), or at the world leave when it never
did (`complete: false`). `t` = start of the first loader phase of the join (on either side).

| Field | Type | Meaning |
|---|---|---|
| `world` | string | Hashed world id (below); optional. |
| `sp` | bool | Singleplayer; optional (absent when incomplete). |
| `complete` | bool | Reached `LevelFinalize`. |
| `ms` | float | From the first phase start to `LevelFinalize` (or to the last phase end when incomplete). |
| `sides[]` | array | `side`, `start_ms` (offset from `t`), `ms` (wall span: last phase end - first phase start on that side), `mods[]`. |
| `mods[]` | array | `id` (real mod id), `ver` (opt), `start_ms` (its first phase start), `ms` (SUM of its phase durations - self time; phases of all mods interleave, so a wall span would be meaningless), `failed`, `phases[]`. |
| `phases[]` | array | `sys` (mod system type full name), `phase`, `start_ms`, `ms`, `failed` (the game caught an exception, or it escaped). |

`phase` values in load order: `start_pre`, `start`, `assets_loaded`, `assets_finalize`,
`start_server_side` / `start_client_side`. Dispose phases are not part of joins. Sides are ordered by
first start (in singleplayer the server comes first: it loads before the client connects). A join that
failed before the client finished may be merged into the next join's trace.

```json
{"type":"join","t":1797604890000,"world":"9f2c1a7be04d3c55","sp":true,"complete":true,"ms":5000,"sides":[{"side":"server","start_ms":0,"ms":120,"mods":[{"id":"game","ver":"1.22.7","start_ms":0,"ms":2,"failed":false,"phases":[{"sys":"Vintagestory.GameContent.Core","phase":"start_pre","start_ms":0,"ms":2,"failed":false}]},{"id":"carryon","ver":"1.10.3","start_ms":10,"ms":21,"failed":false,"phases":[{"sys":"CarryOn.CarrySystem","phase":"start_pre","start_ms":10,"ms":1,"failed":false},{"sys":"CarryOn.CarrySystem","phase":"start_server_side","start_ms":100,"ms":20,"failed":false}]}]},{"side":"client","start_ms":3000,"ms":25,"mods":[{"id":"carryon","ver":"1.10.3","start_ms":3000,"ms":25,"failed":true,"phases":[{"sys":"CarryOn.CarrySystem","phase":"start_client_side","start_ms":3000,"ms":25,"failed":true}]}]}]}
```

### `event` - custom events

Field `name` says which; the other fields are per name (all optional unless stated):

| `name` | Fields | When |
|---|---|---|
| `session_start` | - | Recording started (launch). |
| `session_end` | `reason` (`exit` / `crash`), `dropped` (records dropped this session) | Clean stop. Missing = the process died. |
| `crash` | `ex`, `msg`, `stack` | An unhandled .NET exception reached the process (best effort, then `session_end` with `crash`). |
| `world_join` | `world`, `sp`, `join_ms`, `profile` `{id, name}`, `mods[]` `{id, ver, side}` | Client finished loading a world. `mods` = the client's loaded mods plus, in singleplayer, the server's; `side` = `client` / `server` / `both` (which loader loaded it; BetterMods itself is `client`). Sorted by id. |
| `world_leave` | `world` | Leaving the world. |
| `profile_switch` | `from` `{id, name}`, `to` `{id, name}` | The active profile differs from the one at the previous recorded join (across launches). |
| `mod_enabled` | `mod`, `ver` | A mod loaded now that did not at the previous recorded join. |
| `mod_disabled` | `mod`, `ver` | A mod that loaded at the previous recorded join and does not now. |
| `mod_version_changed` | `mod`, `from_ver`, `to_ver` | Same mod, different version. |

The `profile_switch` / `mod_*` events come right after a `world_join`, stamped with its `t`, and compare
with the previous `world_join` ever recorded on this machine (`state.json`); the very first recorded join
produces none. Mod ids in these events are lower case.

```json
{"type":"event","t":1797604853010,"name":"session_start"}
{"type":"event","t":1797604895000,"name":"world_join","world":"9f2c1a7be04d3c55","sp":true,"join_ms":5000,"profile":{"id":"3b0c6f0e-6a55-4c33-9a8e-2d1f0c7b9e41","name":"Survival"},"mods":[{"id":"carryon","ver":"1.10.3","side":"both"},{"id":"game","ver":"1.22.7","side":"both"}]}
{"type":"event","t":1797604895000,"name":"profile_switch","from":{"id":"a","name":"Creative"},"to":{"id":"b","name":"Survival"}}
{"type":"event","t":1797604895000,"name":"mod_enabled","mod":"newmod","ver":"0.1.0"}
{"type":"event","t":1797604895000,"name":"mod_disabled","mod":"oldmod","ver":"2.0.0"}
{"type":"event","t":1797604895000,"name":"mod_version_changed","mod":"carryon","from_ver":"1.10.2","to_ver":"1.10.3"}
{"type":"event","t":1797605820000,"name":"world_leave","world":"9f2c1a7be04d3c55"}
{"type":"event","t":1797605880000,"name":"crash","ex":"System.InvalidOperationException","msg":"Collection was modified","stack":"System.InvalidOperationException: ..."}
{"type":"event","t":1797605880000,"name":"session_end","reason":"exit","dropped":0}
```

### World id hashing

`world` = the first 16 lower-case hex digits (64 bits) of SHA-256 over the UTF-8 bytes of the game's
savegame identifier (`IWorldAccessor.SavegameIdentifier`). The same world always has the same hash; the
name and path are never recorded.

## Rollup files

`rollups\<session>.hourly.jsonl.gz`, one per earlier session, written at the start of a later recording
launch (the current session is rolled up by the next one). Content, in order:

1. `header` with `kind: "rollup"`, no `part`, `t` = when the rollup was written, `resource` copied from the
   session's header.
2. Every `hardware`, `join` and `event` line of the session, verbatim, in file order.
3. `tick_hour` rows, then `perf_hour`, `client_perf_hour`, `server_perf_hour`, each by hour.

`slow`, `fail`, `log` and `http` are not rolled up (they live only as long as the session files).

All hourly rows have `t` = start of a whole UTC hour (`t - t % 3600000`) of the source rows' `t`.

### `tick_hour`

The session's `tick` rows of that hour merged per (`mod`, `ver`, `side`, `kind`), histogram rules; `rows` =
how many `tick` rows were merged. Two sessions can have rows for the same hour: merge them the same way.

```json
{"type":"tick_hour","t":1797602400000,"mod":"carryon","ver":"1.10.3","side":"client","kind":"listener","rows":1,"n":13,"sum_us":54508,"max_us":52000,"b":[0,0,1,2,1,2,1,3,0,0,1,1,0,0,0,0,1]}
```

### `perf_hour`

`samples` (perf rows merged), `cpu_pct_avg` / `cpu_pct_max` (over samples that had `cpu_pct`; both absent
when none), `ws_bytes_max`, `gc_heap_bytes_max`, `gc0`/`gc1`/`gc2` (sums), `gc_pause_ms` (sum),
`tp_pending_max`, `q_dropped` / `log_dropped` / `rate_dropped` (sums), `cpu_ms` / `alloc_bytes` (sums over
the samples that had them; absent when none did - files of builds before these fields).

```json
{"type":"perf_hour","t":1797602400000,"samples":1,"cpu_pct_avg":23.481,"cpu_pct_max":23.481,"ws_bytes_max":3221225472,"gc_heap_bytes_max":1288490188,"gc0":14,"gc1":3,"gc2":0,"gc_pause_ms":41.25,"tp_pending_max":0,"q_dropped":0,"log_dropped":0,"rate_dropped":0}
```

### `client_perf_hour`

`samples`, `dur` (sum, ms), `frames` (sum), `fps` (= frames * 1000 / dur), `frame_max_ms` (max), merged
frame histogram (`frame_n`, `frame_sum_us`, `frame_max_us`, `frame_b`), `chunks_max`, `entities_max`
(optional), `paused_ms` (sum over the samples that had it; optional).

```json
{"type":"client_perf_hour","t":1797602400000,"samples":1,"dur":60011,"frames":3541,"fps":59.006,"frame_max_ms":95,"frame_n":3541,"frame_sum_us":59919500,"frame_max_us":95000,"frame_b":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,1012,2528,0,1],"chunks_max":2873,"entities_max":412}
```

### `server_perf_hour`

`samples`, `chunks_max`, `entities_max` (optional).

```json
{"type":"server_perf_hour","t":1797602400000,"samples":1,"chunks_max":3510,"entities_max":688}
```

## Retention

Run at the start of every recording launch, after every part rotation, and whenever the running size
estimate passes the cap:

1. Session parts of sessions that STARTED more than **7 days** ago are deleted - only once the session has a
   rollup.
2. Rollups of sessions that started more than **365 days** ago are deleted.
3. While `sessions\` + `rollups\` together exceed `MaxDiskMB`, the oldest files go first (by session start;
   a session's parts before its rollup).

Never deleted: the current session's files, and those of a session another running game still writes. If
the current session alone exceeds the cap, recording stops for this launch (logged once). Recording also
stops for the launch on any write error (disk full included).

**What the cap counts**: only `sessions\` and `rollups\`. `diagnostics-viewer.html` (the page, a fixed size),
`diagnostics-data.js` and `state.json` are derived or tiny and are NOT counted and never deleted by
retention. The bundle is at most 64 MiB, and never more than about 4/3 of what `sessions\` + `rollups\` hold
(it is their gzip bytes as base64), so the folder as a whole stays under about `2.4 x MaxDiskMB` plus the
page - with the default 50 MB cap, about 120 MB at worst.

## Data bundle (`diagnostics-data.js`)

The viewer page cannot list or read files next to it (`file://`), so the data comes to it as a script it
loads with `<script src="diagnostics-data.js">`. Contract (format 1):

```
window.BETTERMODS_DIAG = {"format":1,"folder":"<absolute folder path>","generated":<unix ms>,"files":[
{"path":"rollups/<id>.hourly.jsonl.gz","bytes":<gz size>,"b64":"<base64 of the gzip bytes>"},
{"path":"sessions/<id>.pNNN.jsonl.gz","bytes":<gz size>,"b64":"..."},
...
],"truncated":<bool>};
```

- One statement, one object. Object key order is not significant (`truncated` is written last). Strings are
  JSON with the default `System.Text.Json` escaping, so `<`, `>`, `&`, `'`, `+`, U+2028/U+2029 and all
  non-ASCII appear as `\uXXXX` (no `</script>` can occur); base64 needs no escaping. ASCII only.
- `folder` = the Diagnostics folder's absolute path (to show the player where the data is). `generated` =
  when the bundle was written.
- `files[]`: every entry is GZIP, path relative to the folder with forward slashes. A part still being
  written (plain `.jsonl`) is compressed on the fly and listed under its `.jsonl.gz` name - its last line
  can be cut, as with a plain part. `bytes` = length of the gzip bytes (the decoded `b64`). Read each file
  exactly like the file on disk (header first, JSON lines).
- **Order**: all rollups first, then session parts; each group newest first (session id descending, then
  part number descending).
- **Limit**: files are taken in that order while the total base64 stays within **64 MiB** (about 48 MiB of
  gzip, typically several hundred MB of JSON lines - with the default 50 MB cap everything fits). The first
  file that would not fit ends the list; `truncated` is then `true` (also when a file vanished - rotated or
  deleted by retention - between listing and reading). Truncation therefore drops the OLDEST session parts
  first; rollups go only when they alone exceed the limit.
- When it is written (background thread, via `diagnostics-data.js.tmp` and a replace, so a page loading it
  never sees half a file): at the start of every recording launch (after the rollups of earlier sessions),
  after every part rotation, at the exit (after the last part is gzipped; bounded to 3 s, else the previous
  bundle stays), and before the report opens ("Open report", the Mods screen's Diagnostics button - the live
  part is flushed first, so the last seconds are included). Without recording, opening the report still
  bundles whatever the folder holds.
- The page should fall back to picking/dropping the folder when `window.BETTERMODS_DIAG` is missing or its
  `format` is unknown.

## Guarantees and limits (for interpreting the data)

- Recording never blocks a game thread: records go through a bounded queue (20000); when it is full they are
  dropped and counted (`perf.q_dropped`, `session_end.dropped`). The writer flushes about every 5 s, so a
  hard crash can lose the last seconds.
- Times measure the handler call only (from the tick dispatcher / delayed callback wrapper), on the thread
  that ran it. Client and singleplayer server times are separate (`side`).
- Delayed callbacks registered while recording are wrapped; with recording on from launch that is all of
  them.
- Not covered: renderers, network handlers, entity/block behaviours, worker threads, multiplayer servers.
- A paused singleplayer game (escape menu, or lost focus with "pause on lost focus") suspends the server and
  stops tick listeners on both sides: `tick` minutes then have few or no rows, `server_perf` has none,
  `client_perf` keeps coming (with `paused_ms`), `perf` keeps coming.

## Versioning

`header.format` is the format version (`1`). Additive changes - new record types, new optional fields, new
`event` names, new `kind` values - do NOT bump it; readers must skip what they do not know. A change that
alters the meaning or units of an existing field, or the bucket scheme, bumps it. A reader should process
files of the versions it knows and skip (or warn about) others, per file.
