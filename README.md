# Performance Profiler for tModLoader

**Lightweight per-mod FPS, freeze, memory, dependency, and usage profiler for modded Terraria, served locally in your browser on `F9`.**

Performance Profiler pairs **what each mod costs** (Gameplay vs. Graphics frame time, memory churn, freezes, spikes, tML RAM, and library dependencies) with **how much you actually use it** across runs, giving players plain-English **"What You Should Do"** suggestions on which unused heavy mods to drop and which settings or libraries are slowing down their world.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3852367222
- **Website:** https://capataina.dev/performance-profiler
- **License:** MIT ([LICENSE](LICENSE))
- **Safety:** 100% read-only, loopback-only (`127.0.0.1`), zero telemetry, zero external runtime dependencies.
- **v1.0 Scope Note:** Built and tested solo on macOS; bug reports and feature requests from both players and mod developers are very welcome via [GitHub Issues](https://github.com/Capataina/TerrariaPerformanceProfilerMod/issues/new/choose).

---

## Install & Use

1. Subscribe on [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852367222) (or build locally from `ModSources/PerformanceProfiler`).
2. Enable **Performance Profiler** in tModLoader and reload.
3. Load any world and press **`F9`** (or click **Live Browser Dashboard** inside **Mod Configuration**).
4. **Reporting a bug or requesting a feature:** Click **Report Bug** in the dashboard top bar to export an opt-outable, zero-PII `.json` diagnostic bundle (or copy a 10-line summary) and attach it to a [GitHub Issue](https://github.com/Capataina/TerrariaPerformanceProfilerMod/issues/new/choose).

**4 Player-First Views (with Smooth Inline Multi-Open Drawers):**
- **Overview:** Actionable **"What You Should Do"** cards with explicit **`Do this:`** steps, 4 filled health cards (*Game Speed*, *Frame Budget Used*, *Freezes & Stutters*, *Memory Used*), full-session **Session History** (*FPS Over Time* / *Memory Over Time* with clickable freeze pins), **Biggest Lag Sources** (with `used by <Mod>` library attribution), and a spacious full-width **Freezes & Stutters Log**.
- **Mods:** One sortable matrix with plain status badges (*Safe to Remove*, *High Lag*, *Memory Stutter*, *In Use*, *QoL Helper*), multi-open inline mod drawers (top 5 hooks, Gameplay vs. Graphics split, engagement proof, dependencies, cross-session sparkline), a **Mod Dependency Tree** (*player mods on the left branching recursively into required libraries like SilkyUI / Daybreak / Luminance with unique stack cost & shared-library highlights*), and an interactive **Mod × Mod Conflict Heatmap**.
- **Insights:** Grouped plain-English recommendations (*Unused Mods You Can Remove*, *Mods Clashing Together & Recent Drops*, *Lag Spikes, Freezes & Memory*) with **`Do this:`** steps and inline proof + mod drawers.
- **Sessions:** Browse past runs (including crash-survived 60s checkpoints), compare any two modlists A/B (`+Added`, `-Removed`, `↑Updated`, FPS/frame deltas), and export a 1-file self-contained HTML report.
- **Sticky Inline Health & Report Bug Drawers (`self` & `Report Bug` pills):** Calibrated total self-cost (`ns/probe`), attribution parity check, process memory + reload guard, live **Overhead Governor** auto-paused hook log, plus an opt-outable, zero-PII `.json` diagnostic bundle & 10-line Steam/Discord summary exporter.

---

## Architecture & Data Pipeline

```text
tModLoader Frame
  └─► 1. Profiling/   ~116 central *Loader doorways + On.* detours (with orig() exclusion) + Mod.Call
                      (ProbeStack + lazy HookTable + generic OverheadGovernor: ~17 MB heap, ~0.25 ms/t self)
        └─► 2. Data/  Bounded in-RAM aggregates (~450 KB @ 12h: 60s tick ring, 30s 1s ring, 1-min buckets,
                      Top-50 stalls/spikes, Content vs. Utility UsageTracker, ModRoster dependency graph)
              ├─► 3. Insights/  9 detectors with plain-English Action recommendations + ModlistDiff + InteractionAnalyzer
              ├─► 4. Storage/   60s atomic sessions/*.json (cap 50 ~= 2.5 MB) + HtmlReportWriter + DiagnosticBundleBuilder
              └─► 5. Web/       Loopback HTTP (127.0.0.1:27277-27287) + 11 REST routes
                                serving single-file Vite/React/shadcn stone UI (Web/dist/index.html)
```

### Measurement Honesty & Known Scope
- **Generic `OverheadGovernor`:** Automatically tracks live per-tick call rates across both `*Loader` doorways and `On.*` detours (ignoring paused/alt-tab gaps) and physically calls `ILHook.Undo()` (0 ns residual cost) on runaway per-tile/lighting frequency storms or if calibrated probe overhead exceeds `0.50 ms/tick`, listing every shed hook openly in the Health panel.
- **`On.*` `orig(...)` vanilla subtraction:** `LoaderIlRewriter` brackets every `callvirt orig.Invoke(...)` inside `On.*` detours with a `ProbeStack.EnterOrig()` / `Leave()` vanilla sentinel so vanilla Terraria draw/update time is never billed to wrapping mods and never emits fake chained `On.*` interactions.
- **Self-cost & attribution parity:** Micro-calibrates actual `ns/probe` at startup, folds estimated probe traffic into `profilerSelfMs`, and flags an explicit **Attribution Over-Count** banner if `Σ nonSelfModMs > avgFrameMs × 1.15`.
- **Per-mod RAM:** Re-surfaces tModLoader's own `MemoryTracking.modMemoryUsageEstimates` alongside live process working set and managed heap slope.
- **Inline `IL.*` edits:** Mods that splice raw instructions directly into vanilla Terraria methods without calling a `*Loader` or `On.*` detour surface honestly in the **Vanilla / Unattributed** residual (`RealFrameMs − Σ ModMs`).
- **QoL / Utility guard & Content engagement:** Mods registering `0` content entries (e.g. `RecipeBrowser`, `BossChecklist`, `SilkyUIFramework`, `Luminance`) are classified `Utility` and never flagged *Safe to Remove*; passive HUD `UiTicks` never mask untouched `Content` mods.

---

## Key Architectural Decisions

- **Central `*Loader` doorways + generic `OverheadGovernor` over per-mod `ILHook`s:** Hooking every mod override (`62k–152k` hooks on large packs) consumed `1.8–4.5 GB` of MonoMod/Cecil scaffolding and pinned unloaded mod ALCs across reloads (`+640 MB/reload`). Intercepting ~116 hot `*Loader` doorways + `On.*` detours + `Mod.Call` with lazy `HookTable` slots and an automatic frequency/budget governor keeps heap delta at `~17 MB` and self-cost at `~0.25 ms/t` on 20-mod packs with zero hardcoded Terraria method names. *Revival condition:* none unless tModLoader removes `*Loader` dispatch.
- **Zero-alloc name-based delegate checks in `LoaderIlRewriter`:** Calling `Mono.Cecil.TypeReference.Resolve()` inside MonoMod `ILContext`s re-parses multi-megabyte assemblies (`+3.26 GB` heap, `22.5 s` load) and throws `AssemblyResolutionException` on in-memory mod assemblies. `IsDelegateType` matches `orig_*` / `hook_*` / `Action` / `Func` / `Delegate` strictly by name with zero resolution.
- **Atomic 60s `sessions/*.json` over LiteDB:** Replaced LiteDB (`~9k` LOC, 28 collections, 3× backup ring) with bounded in-RAM rings and 60s atomic `.tmp → move` JSON checkpoints capped at 50 files (`~2.5 MB` max).
- **Single-file Vite frontend (`Web/dist/index.html`) over C# string partials:** Real TypeScript + React + Tailwind (`shadcn stone`) workspace in `frontend/` (excluded from `.tmod` via `build.txt`), bundled into `Web/dist/index.html` and loaded via `Mod.GetFileBytes`.

---

## Development & Verification

Requires `.NET 8 SDK`, `node >= 20`, `pnpm`, and `just` (optional).

```sh
just compile    # Compile-check C# mod assembly without invoking tML or touching Mods/*.tmod
just ui-build   # Typecheck + build single-file Web/dist/index.html
just test       # Fast C# contract suite (<2s; verifies real tModLoader.dll IL if installed)
just ui-test    # Playwright multi-open, geometry & 1440px/2560px dark/light E2E suite
just smoke      # Isolated headless tModLoader -server + ProfilerCalibrationMod ground-truth run
just build      # Build & pack PerformanceProfiler.tmod (refuses if Terraria is running)
just verify     # Run full local gate (ui-build + test + ui-test + smoke)
```

### Architecture Laws
- **Never call `TypeReference.Resolve()` inside `LoaderIlRewriter`:** Always inspect Cecil `TypeReference.Name` / `FullName` directly (locked by `LoaderIlSafetyTests`).
- **Zero locks or disk I/O on the 60 Hz tick thread:** Game thread writes flat arrays and publishes immutable snapshots via `Volatile.Write`; JSON checkpoints run asynchronously every 60s.
- **Abort-clean instrumentation:** Every `*Loader` IL patch runs inside an isolated `try/catch`; shape mismatches on future tModLoader updates skip cleanly and surface in the Health drawer.
- **Never pack `frontend/` or `Tests/` into `.tmod`:** Enforced via `build.txt` `buildIgnore`.
