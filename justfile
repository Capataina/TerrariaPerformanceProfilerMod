set shell := ["bash", "-euo", "pipefail", "-c"]

# Build single-file frontend bundle into Web/dist/index.html
ui-build:
    cd frontend && pnpm build

# Run fast C# contract tests (<3s) including live tModLoader.dll IL verification
test:
    dotnet test Tests/PerformanceProfiler.Tests.csproj --nologo

# Compile-check C# mod assembly without invoking tModLoader or touching Mods/*.tmod
compile:
    dotnet build PerformanceProfiler.csproj -p:BuildMod=false --nologo

# Compile & pack PerformanceProfiler.tmod (refuses if Terraria is currently open)
build: ui-build
    @if pgrep -f "tModLoader.dll" >/dev/null 2>&1; then \
      echo "ERROR: tModLoader is currently running; close Terraria before overwriting Mods/PerformanceProfiler.tmod"; \
      exit 1; \
    fi
    dotnet build PerformanceProfiler.csproj --nologo

# Run isolated headless tModLoader -server smoke + ground-truth calibration mod (~25s)
smoke:
    bash tools/headless-smoke.sh

# Run Playwright E2E reactiveness + visual geometry suite
ui-test:
    cd frontend && pnpm test:e2e

# Full local verification gate
verify: ui-build test ui-test smoke
