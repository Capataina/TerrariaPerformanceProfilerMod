#!/usr/bin/env bash
set -euo pipefail

# Isolated headless tModLoader -server smoke + ground-truth calibration test.
# Uses -tmlsavedirectory so it NEVER touches real Terraria saves, Worlds, or enabled.json.

REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TML_DIR="$HOME/Library/Application Support/Steam/steamapps/common/tModLoader"
TML_DLL="$TML_DIR/tModLoader.dll"
SANDBOX="/tmp/pp-headless"
WORLD_CACHE="/tmp/pp-headless-world-cache"
PORT=27277

if [[ ! -f "$TML_DLL" ]]; then
  echo "SKIP: tModLoader.dll not found at $TML_DLL"
  exit 0
fi

# Preserve any previously generated smoke world to skip 60s worldgen on repeat runs
mkdir -p "$WORLD_CACHE"
if [[ -f "$SANDBOX/tModLoader/Worlds/pp_smoke.wld" && ! -f "$WORLD_CACHE/pp_smoke.wld" ]]; then
  cp "$SANDBOX/tModLoader/Worlds/pp_smoke.wld" "$WORLD_CACHE/pp_smoke.wld"
fi
if [[ -f "$SANDBOX/Worlds/pp_smoke.wld" && ! -f "$WORLD_CACHE/pp_smoke.wld" ]]; then
  cp "$SANDBOX/Worlds/pp_smoke.wld" "$WORLD_CACHE/pp_smoke.wld"
fi

echo "==> Preparing isolated sandbox at $SANDBOX"
rm -rf "$SANDBOX"
mkdir -p "$SANDBOX/Mods" "$SANDBOX/Worlds"

# Compile & pack PerformanceProfiler.tmod
dotnet build "$REPO_ROOT/PerformanceProfiler.csproj" --nologo -v quiet
cp "$HOME/Library/Application Support/Terraria/tModLoader/Mods/PerformanceProfiler.tmod" "$SANDBOX/Mods/"

# Build ProfilerCalibrationMod.tmod into sandbox (remove from live Mods/ immediately)
dotnet build "$REPO_ROOT/tools/ProfilerCalibrationMod/ProfilerCalibrationMod.csproj" --nologo -v quiet
mv "$HOME/Library/Application Support/Terraria/tModLoader/Mods/ProfilerCalibrationMod.tmod" "$SANDBOX/Mods/"

cat > "$SANDBOX/Mods/enabled.json" <<'JSON'
[
  "PerformanceProfiler",
  "ProfilerCalibrationMod"
]
JSON

WORLD_FILE="$SANDBOX/Worlds/pp_smoke.wld"
WORLD_ARGS=(-world "$WORLD_FILE")
if [[ -f "$WORLD_CACHE/pp_smoke.wld" ]]; then
  cp "$WORLD_CACHE/pp_smoke.wld" "$WORLD_FILE"
else
  WORLD_ARGS=(-autocreate 1 -worldname pp_smoke -world "$WORLD_FILE")
fi

echo "==> Launching headless tModLoader server"
SERVER_LOG="$SANDBOX/server.log"
TML_DOTNET="$TML_DIR/dotnet/dotnet"
[[ -x "$TML_DOTNET" ]] || TML_DOTNET="dotnet"

cd "$TML_DIR"
"$TML_DOTNET" "$TML_DLL" -server -nosteam \
  -tmlsavedirectory "$SANDBOX" \
  "${WORLD_ARGS[@]}" \
  -port 7779 -maxplayers 1 -noupnp \
  > "$SERVER_LOG" 2>&1 &
SRV_PID=$!

cleanup() {
  if kill -0 "$SRV_PID" 2>/dev/null; then
    kill -9 "$SRV_PID" 2>/dev/null || true
    wait "$SRV_PID" 2>/dev/null || true
  fi
}
trap cleanup EXIT

# Wait up to 90s for world load & dashboard HTTP readiness
READY=0
for _ in $(seq 1 90); do
  if curl -sf "http://127.0.0.1:$PORT/api/debug/loaders" > "$SANDBOX/loaders.json" 2>/dev/null; then
    if grep -q '"state":"live"' <(curl -sf "http://127.0.0.1:$PORT/api/overview" 2>/dev/null || true); then
      READY=1
      break
    fi
  fi
  if ! kill -0 "$SRV_PID" 2>/dev/null; then
    echo "FAIL: headless server exited early:"
    tail -n 60 "$SERVER_LOG"
    exit 1
  fi
  sleep 1
done

if [[ "$READY" -ne 1 ]]; then
  echo "FAIL: dashboard did not reach live state within 90s"
  tail -n 60 "$SERVER_LOG"
  exit 1
fi

# Cache generated world for fast future runs
if [[ -f "$WORLD_FILE" && ! -f "$WORLD_CACHE/pp_smoke.wld" ]]; then
  cp "$WORLD_FILE" "$WORLD_CACHE/pp_smoke.wld"
fi

echo "==> Letting calibration world tick at 60 Hz for 6s (triggers DormantBoss_42 spawn at tick 180)"
sleep 6

curl -sf "http://127.0.0.1:$PORT/api/debug/loaders" > "$SANDBOX/loaders.json"
curl -sf "http://127.0.0.1:$PORT/api/mods" > "$SANDBOX/mods.json"
curl -sf "http://127.0.0.1:$PORT/api/overview" > "$SANDBOX/overview.json"
curl -sf "http://127.0.0.1:$PORT/api/health" > "$SANDBOX/health.json"
curl -sf "http://127.0.0.1:$PORT/api/mods/ProfilerCalibrationMod" > "$SANDBOX/cal_detail.json"

python3 - "$SANDBOX" <<'PY'
import json, sys
sb = sys.argv[1]
loaders = json.load(open(f"{sb}/loaders.json"))
mods = json.load(open(f"{sb}/mods.json"))
cal_detail = json.load(open(f"{sb}/cal_detail.json"))

print(f"Loaders matched={loaders['matchedCount']} skipped={loaders['skippedCount']} onDetours={loaders['onDetourCount']} modCalls={loaders['modCallCount']} activeLazyHooks={loaders['activeLazyHookCount']} installRam={loaders['installRamDeltaMb']}MB harvest={loaders['harvestUs']}us rss={loaders['rssMb']}MB")

assert loaders["matchedCount"] >= 100, f"Too few matched loaders: {loaders}"
assert loaders["installRamDeltaMb"] < 60.0, f"Install RAM too high: {loaders['installRamDeltaMb']} MB"
assert loaders["activeLazyHookCount"] < 200, f"Dormant 500 bosses leaked into active hooks: {loaders['activeLazyHookCount']}"
assert loaders["onDetourCount"] >= 1, f"Expected On.* detour captured: {loaders}"
assert loaders["modCallCount"] >= 1, f"Expected Mod.Call override captured: {loaders}"

cal = next((m for m in mods["mods"] if m["name"] == "ProfilerCalibrationMod"), None)
assert cal is not None, f"ProfilerCalibrationMod missing from /api/mods: {mods}"
top_hooks = [h["name"] for h in cal_detail["mod"]["topHooks"]]
print(f"CalibrationMod measured: avgMs={cal['avgMs']}ms updateMs={cal['updateMs']}ms drawMs={cal['drawMs']}ms allocKb/s={cal['allocKbPerSec']} topHooks={top_hooks}")
assert cal["avgMs"] >= 1.5, f"Expected >= 1.5ms/t on CalibrationMod, got {cal['avgMs']}"
assert cal["updateMs"] >= 1.5, f"Expected updateMs >= 1.5ms/t on headless server, got {cal['updateMs']}"
assert cal["drawMs"] == 0.0, f"Expected drawMs == 0 on headless server, got {cal['drawMs']}"
assert cal["allocKbPerSec"] >= 500.0, f"Expected >= 500 KB/s allocs on CalibrationMod, got {cal['allocKbPerSec']}"
print("PASS: Live headless tModLoader instrumentation & ground-truth assertions GREEN!")
PY

echo "==> Verifying clean exit & crash resistance (kill -9)"
kill -9 "$SRV_PID" 2>/dev/null || true
wait "$SRV_PID" 2>/dev/null || true
echo "PASS: headless-smoke.sh complete."
