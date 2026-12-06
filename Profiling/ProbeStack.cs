using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using PerformanceProfiler.Data;
using PerformanceProfiler.Data.Primitives;

namespace PerformanceProfiler.Profiling;

/// <summary>
/// Thread-local exclusive call stack for timing, allocation bytes, and causal ModA -> ModB edges.
/// Supports stack-neutral Enter/Leave pairs plus outer depth-watermark UnwindTo on exceptions
/// so ref-struct *Loader loops never need nested try/finally blocks.
/// </summary>
public static class ProbeStack
{
    private struct Frame
    {
        public int ModId;
        public int HookId;
        public HookCategory Category;
        public bool IsUiHook;
        public bool Active;
        public bool SampledAlloc;
        public long StartTicks;
        public long StartAllocBytes;
        public long ChildTicks;
        public long ChildAllocBytes;
    }

    private const int InitialDepth = 64;

    [ThreadStatic]
    private static Frame[]? _frames;

    [ThreadStatic]
    private static int _depth;

    public static volatile bool Enabled;
    /// <summary>When false, probes skip GC.GetAllocatedBytesForCurrentThread() to save CLR overhead under Rosetta.</summary>
    public static volatile bool SampleAllocThisTick = true;
    /// <summary>Game/main thread ID; off-thread calls push inactive frames so PerModAttribution stays lock-free and race-free.</summary>
    public static volatile int MainThreadId;

    public static void BindCurrentThreadAsMain() => MainThreadId = Environment.CurrentManagedThreadId;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAttributionThread()
    {
        int mainId = MainThreadId;
        return mainId == 0 || Environment.CurrentManagedThreadId == mainId;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetDepth() => _depth;

    /// <summary>Called by IL-rewritten *Loader callvirt doorways.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EnterObject(object? receiver, int loaderSlot)
    {
        if (!Enabled || !IsAttributionThread())
        {
            PushInactive();
            return;
        }

        PerModAttribution.RecordLoaderSlotCall(loaderSlot);
        if (HookTable.TryResolveObject(receiver, loaderSlot, out int modId, out int hookId, out HookCategory cat, out bool isUi))
            PushActive(modId, hookId, cat, isUi);
        else
            PushInactive();
    }

    /// <summary>Called by IL-rewritten TileLoader / BuffLoader Delegate[] doorways.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EnterDelegate(Delegate? del, int loaderSlot)
    {
        if (!Enabled || !IsAttributionThread())
        {
            PushInactive();
            return;
        }

        PerModAttribution.RecordLoaderSlotCall(loaderSlot);
        if (HookTable.TryResolveDelegate(del, loaderSlot, out int modId, out int hookId, out HookCategory cat, out bool isUi))
            PushActive(modId, hookId, cat, isUi);
        else
            PushInactive();
    }

    /// <summary>Called by fixed On.* vanilla detours and Mod.Call overrides.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EnterFixed(int modId, int hookId, int categoryInt)
    {
        if (!Enabled || modId < 0 || !IsAttributionThread())
        {
            PushInactive();
            return;
        }

        PushActive(modId, hookId, (HookCategory)categoryInt, isUiHook: false);
    }

    /// <summary>
    /// Vanilla orig(...) sentinel pushed around On.* delegate invocations so vanilla execution
    /// time &amp; allocations are subtracted from the wrapping mod's exclusive cost and never
    /// create bogus ModA -> ModB nested edges through vanilla dispatchers.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void EnterOrig()
    {
        if (!Enabled || !IsAttributionThread())
        {
            PushInactive();
            return;
        }

        PushActive(modId: -1, hookId: -1, default, isUiHook: false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PushActive(int modId, int hookId, HookCategory cat, bool isUiHook)
    {
        Frame[] frames = _frames ??= new Frame[InitialDepth];
        int d = _depth;
        if (d >= frames.Length)
        {
            Array.Resize(ref frames, frames.Length * 2);
            _frames = frames;
        }

        bool sampleAlloc = SampleAllocThisTick;
        ref Frame f = ref frames[d];
        f.ModId = modId;
        f.HookId = hookId;
        f.Category = cat;
        f.IsUiHook = isUiHook;
        f.Active = true;
        f.SampledAlloc = sampleAlloc;
        f.ChildTicks = 0;
        f.ChildAllocBytes = 0;
        f.StartAllocBytes = sampleAlloc ? GC.GetAllocatedBytesForCurrentThread() : 0;
        f.StartTicks = Stopwatch.GetTimestamp();
        _depth = d + 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PushInactive()
    {
        Frame[] frames = _frames ??= new Frame[InitialDepth];
        int d = _depth;
        if (d >= frames.Length)
        {
            Array.Resize(ref frames, frames.Length * 2);
            _frames = frames;
        }

        frames[d].Active = false;
        _depth = d + 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Leave()
    {
        int d = _depth;
        if (d <= 0) return;

        d--;
        _depth = d;
        Frame[]? frames = _frames;
        if (frames is null) return;

        ref Frame f = ref frames[d];
        if (!f.Active) return;

        long elapsedTicks = Stopwatch.GetTimestamp() - f.StartTicks;
        long elapsedBytes = f.SampledAlloc ? GC.GetAllocatedBytesForCurrentThread() - f.StartAllocBytes : 0;
        if (elapsedTicks < 0) elapsedTicks = 0;
        if (elapsedBytes < 0) elapsedBytes = 0;

        if (f.ModId >= 0)
        {
            long exclusiveTicks = elapsedTicks - f.ChildTicks;
            long exclusiveBytes = elapsedBytes - f.ChildAllocBytes;
            if (exclusiveTicks < 0) exclusiveTicks = 0;
            if (exclusiveBytes < 0) exclusiveBytes = 0;

            PerModAttribution.Add(f.ModId, f.HookId, f.Category, exclusiveTicks, exclusiveBytes, f.IsUiHook);
        }

        // Credit inclusive time as child time on the nearest active parent frame & log ModA -> ModB edge
        // only when both sides are real mods (never across an EnterOrig vanilla sentinel).
        for (int p = d - 1; p >= 0; p--)
        {
            ref Frame parent = ref frames[p];
            if (!parent.Active) continue;

            parent.ChildTicks += elapsedTicks;
            parent.ChildAllocBytes += elapsedBytes;
            // Only record causal ModA -> ModB nested edges for explicit Mod.Call or direct *Loader -> mod calls.
            // Never blame an On.* vanilla detour wrapper as "calling" every other mod executing inside the game loop.
            bool causalEdge = f.Category == HookCategory.CrossModCall || parent.Category != HookCategory.VanillaDetours;
            if (causalEdge && f.ModId >= 0 && parent.ModId >= 0 && parent.ModId != f.ModId)
                PerModAttribution.RecordNestedCall(parent.ModId, f.ModId, elapsedTicks);
            break;
        }
    }

    /// <summary>
    /// Exception-path cleanup called from a loader method's single outer finally block.
    /// Fast-paths immediately when no exception escaped mid-call.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void UnwindTo(int savedDepth)
    {
        while (_depth > savedDepth)
            Leave();
    }

    public static void ResetThreadState()
    {
        _depth = 0;
    }
}
