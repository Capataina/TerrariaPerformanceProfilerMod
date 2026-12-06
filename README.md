# Performance Profiler for tModLoader

**Always-on per-mod CPU, allocation, stall, and engagement intelligence for modded Terraria — served locally in your browser on `F9`.**

Instead of dumping raw profiling graphs, Performance Profiler pairs **what each mod costs** (Update vs. Draw CPU, GC allocation churn, spikes, freezes, and tML RAM estimates) with **how much you actually interact with it** across sessions, so you can see which mods are slowing down your world and which unused heavy mods are safe to cut.

- **Website:** https://capataina.dev/performance-profiler
- **License:** MIT ([LICENSE](LICENSE))
- **Safety:** 100% read-only, loopback-only (`127.0.0.1`), zero telemetry, zero external runtime dependencies.

---

## Install & Use

1. Subscribe on Steam Workshop (or build locally from `ModSources/PerformanceProfiler`).
2. Enable **Performance Profiler** in tModLoader and reload.
3. Load any world and press **`F9`** — or click **Live Browser Dashboard** inside **ModConfig**.

**4 Dashboard Views (+ Slide-Over Drawers):**
- **Overview:** Update/Render FPS, Update/Draw frame time, cause-split stalls (`GC`, `Freeze`, ignoring alt-tabs), process memory slope, top 3 findings, and interactive session timeline with clickable stall pins.
- **Mods:** One canonical sortable matrix (CPU Update/Draw bar, Allocs/s, tML RAM, lifetime usage, status tag) + Mod × Mod co-spikes & nested calls. Click any mod for its **Mod Drawer** (top 5 hooks, exact engagement counts, idle vs. boss cost, cross-session sparkline).
- **Insights:** Grouped actionable findings (*Unused Overhead*, *Mod Interactions & Regressions*, *Lag, GC & Memory*) with expandable statistical evidence.
- **Sessions:** Browse past runs (including crash-survived 60s checkpoints), compare any two modlists A/B (`+Added`, `-Removed`, `↑Updated`, FPS/frame deltas), and export a 1-file self-contained HTML report.

---

## Architecture & Data Pipeline

```text
tModLoader Frame
  └─► 1. Profiling/   ~120 central *Loader doorways + On.* detours + Mod.Call
                      (stack-neutral ProbeStack + lazy HookTable: ~12 MB heap, 0 reload leak)
        └─► 2. Data/  Bounded in-RAM aggregates (~450 KB @ 12h: 60s tick ring, 1-min buckets,
                      Top-50 stalls/spikes, UsageTracker + QoL archetype guard)
              ├─► 3. Insights/  9 focused detectors + ModlistDiff + InteractionAnalyzer
              ├─► 4. Storage/   60s atomic sessions/*.json (cap 50 ~= 2.5 MB) + HtmlReportWriter
              └─► 5. Web/       Loopback HTTP (127.0.0.1:27277-27287) + 10 REST routes
                                serving single-file Vite/React/shadcn stone UI (Web/dist/index.html)
```

### Measurement Honesty & Known Scope
- **Per-mod RAM:** Re-surfaces tModLoader's own `MemoryTracking.modMemoryUsageEstimates` alongside live process working set and managed heap slope — the profiler does not independently walk native/managed object graphs per mod.
- **Inline `IL.*` edits:** Mods that splice raw instructions directly into vanilla Terraria methods without calling a `*Loader` or `On.*` detour have no function boundary to wrap; their time surfaces honestly in the **Vanilla / Unattributed** residual (`RealFrameMs − Σ ModMs`).
- **QoL / Utility guard:** Mods registering `0` content entries (e.g. `RecipeBrowser`, `BossChecklist`, `Nitrate`, libraries) are classified `Utility` and never flagged as *"Unused — Drop?"*.
- **Single-player focus:** Terraria pauses when unfocused in single-player; OS/alt-tab gaps are filtered automatically via CPU-delta + focus checks so they never pollute stall counts.

---

## Key Architectural Decisions

- **Central `*Loader` doorways over per-mod `ILHook`s:** Hooking every mod override (`62k–152k` hooks on large packs) consumed `1.8–4.5 GB` of MonoMod/Cecil scaffolding and pinned unloaded mod ALCs across reloads (`+640 MB/reload`). Intercepting tModLoader's ~120 hot `*Loader` doorways + mod-registered `On.*` detours + `Mod.Call` preserves `Mod → Category → Concrete Hook` granularity via lazy `HookTable` slots at constant `~12 MB` heap delta (`~1.7 MB` in tML's tracker) and zero reload leak. *Revival condition:* none unless tModLoader removes `*Loader` dispatch entirely.
- **Atomic 60s `sessions/*.json` over LiteDB:** Replaced LiteDB (`~9k` LOC, 28 collections, 3× backup ring, NDJSON redo journal, 2-level rollups) with bounded in-RAM rings and 60s atomic `.tmp → move` JSON checkpoints capped at 50 files (`~2.5 MB` max). Zero external DLLs, crash-safe, and readable in `~15 ms`.
- **Single-file Vite frontend (`Web/dist/index.html`) over C# string partials:** Replaced 55 C# `@"..."` asset files with a real TypeScript + React + Tailwind (`shadcn stone`) workspace in `frontend/` (excluded from `.tmod` via `build.txt`), bundled into `Web/dist/index.html` and loaded via `Mod.GetFileBytes`.

---

## Development & Verification

Requires `.NET 8 SDK`, `node >= 20`, `pnpm`, and `just` (optional).

```sh
just ui-build   # Typecheck + build single-file Web/dist/index.html
just test       # Fast C# contract suite (<2s; verifies real tModLoader.dll IL if installed)
just ui-test    # Playwright reactiveness + 1440px/2560px dark & light E2E suite
just smoke      # Isolated headless tModLoader -server + ProfilerCalibrationMod ground-truth run
just build      # Build & pack PerformanceProfiler.tmod (refuses if Terraria is running)
just verify     # Run full local gate (ui-build + test + ui-test + smoke)
```

### Architecture Laws
- **Zero locks or disk I/O on the 60 Hz tick thread:** Game thread writes flat arrays and publishes immutable snapshots via `Volatile.Write`; JSON checkpoints run asynchronously every 60s.
- **Abort-clean instrumentation:** Every `*Loader` IL patch runs inside an isolated `try/catch`; shape mismatches on future tModLoader updates skip cleanly and surface in the Health Drawer without crashing the game.
- **Never pack `frontend/` or `Tests/` into `.tmod`:** Enforced via `build.txt` `buildIgnore`.
