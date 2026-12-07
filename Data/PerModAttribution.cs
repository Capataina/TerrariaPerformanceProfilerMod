using System;
using System.Threading;
using PerformanceProfiler.Data.Primitives;

namespace PerformanceProfiler.Data;

/// <summary>
/// Hot-path flat attribution counters written on the 60 Hz game/draw thread
/// and harvested once per tick by <see cref="MetricCollector"/>.
/// Uses flat 1D arrays (zero jagged backend indirection, zero locks on hot path).
/// </summary>
public static class PerModAttribution
{
    public const int CategoryCount = 9;
    private const int InitialHookCapacity = 512;
    private const int MaxHookCapacity = 65536;

    /// <summary>True between PreUpdateEntities and PostUpdateEverything; false during Draw.</summary>
    public static volatile bool CurrentPhaseIsUpdate = true;

    private static int _modCount;
    private static int _hookCapacity = InitialHookCapacity;

    private static long[] _modTicksUpdate = Array.Empty<long>();
    private static long[] _modTicksDraw = Array.Empty<long>();
    private static long[] _modAllocBytes = Array.Empty<long>();
    private static long[] _modCalls = Array.Empty<long>();
    private static long[] _modUiCalls = Array.Empty<long>();

    private static long[] _catTicks = Array.Empty<long>();

    // Lazily claimed hook slots (only hooks that actually execute claim a slot).
    private static long[] _hookTicksUpdate = new long[InitialHookCapacity];
    private static long[] _hookTicksDraw = new long[InitialHookCapacity];
    private static long[] _hookAllocBytes = new long[InitialHookCapacity];
    private static long[] _hookCalls = new long[InitialHookCapacity];

    // Directed ModA -> ModB nested call counts & ticks (flattened modCount * modCount, capped at 256 mods).
    private static int _matrixDim;
    private static long[] _nestedCalls = Array.Empty<long>();
    private static long[] _nestedTicks = Array.Empty<long>();

    // Per-loader-slot tick call counters for the generic Door-1 overhead governor.
    private static long[] _loaderSlotCalls = new long[512];

    private static long _totalProbeCallsThisTick;

    public static int ModCount => _modCount;
    public static int MatrixDim => _matrixDim;
    public static long TotalProbeCallsThisTick => Volatile.Read(ref _totalProbeCallsThisTick);

    public static void Configure(int modCount)
    {
        _modCount = Math.Max(0, modCount);
        _modTicksUpdate = new long[_modCount];
        _modTicksDraw = new long[_modCount];
        _modAllocBytes = new long[_modCount];
        _modCalls = new long[_modCount];
        _modUiCalls = new long[_modCount];
        _catTicks = new long[_modCount * CategoryCount];

        _matrixDim = Math.Min(_modCount, 256);
        _nestedCalls = new long[_matrixDim * _matrixDim];
        _nestedTicks = new long[_matrixDim * _matrixDim];

        _hookCapacity = InitialHookCapacity;
        _hookTicksUpdate = new long[_hookCapacity];
        _hookTicksDraw = new long[_hookCapacity];
        _hookAllocBytes = new long[_hookCapacity];
        _hookCalls = new long[_hookCapacity];
        Array.Clear(_loaderSlotCalls);
        _totalProbeCallsThisTick = 0;
    }

    public static void EnsureHookCapacity(int requiredHookId)
    {
        if (requiredHookId < _hookCapacity || requiredHookId >= MaxHookCapacity)
            return;

        int nextCap = _hookCapacity;
        while (nextCap <= requiredHookId && nextCap < MaxHookCapacity)
            nextCap *= 2;
        if (nextCap > MaxHookCapacity)
            nextCap = MaxHookCapacity;

        Resize(ref _hookTicksUpdate, nextCap);
        Resize(ref _hookTicksDraw, nextCap);
        Resize(ref _hookAllocBytes, nextCap);
        Resize(ref _hookCalls, nextCap);
        _hookCapacity = nextCap;
    }

    private static void Resize(ref long[] arr, int newLen)
    {
        var next = new long[newLen];
        Array.Copy(arr, next, Math.Min(arr.Length, newLen));
        arr = next;
    }

    public static void Add(int modId, int hookId, HookCategory category, long exclusiveTicks, long exclusiveBytes, bool isUiHook)
    {
        if ((uint)modId >= (uint)_modCount)
            return;

        long ticks = exclusiveTicks > 0 ? exclusiveTicks : 0;
        long bytes = exclusiveBytes > 0 ? exclusiveBytes : 0;

        if (CurrentPhaseIsUpdate)
            _modTicksUpdate[modId] += ticks;
        else
            _modTicksDraw[modId] += ticks;

        _modAllocBytes[modId] += bytes;
        _modCalls[modId]++;
        if (isUiHook)
            _modUiCalls[modId]++;

        int catIdx = modId * CategoryCount + (int)category;
        if ((uint)catIdx < (uint)_catTicks.Length)
            _catTicks[catIdx] += ticks;

        long[] hUp = _hookTicksUpdate;
        if ((uint)hookId < (uint)hUp.Length)
        {
            if (CurrentPhaseIsUpdate)
                hUp[hookId] += ticks;
            else
                _hookTicksDraw[hookId] += ticks;
            _hookAllocBytes[hookId] += bytes;
            _hookCalls[hookId]++;
        }

        _totalProbeCallsThisTick++;
    }

    public static void RecordLoaderSlotCall(int loaderSlot)
    {
        long[] arr = _loaderSlotCalls;
        if ((uint)loaderSlot < (uint)arr.Length)
            arr[loaderSlot]++;
    }

    public static void HarvestLoaderSlotCalls(long[] dst)
    {
        int len = Math.Min(_loaderSlotCalls.Length, dst.Length);
        Array.Copy(_loaderSlotCalls, dst, len);
        Array.Clear(_loaderSlotCalls, 0, len);
    }

    public static void RecordNestedCall(int callerModId, int calleeModId, long ticks)
    {
        int dim = _matrixDim;
        if (callerModId == calleeModId || (uint)callerModId >= (uint)dim || (uint)calleeModId >= (uint)dim)
            return;

        int idx = callerModId * dim + calleeModId;
        _nestedCalls[idx]++;
        if (ticks > 0)
            _nestedTicks[idx] += ticks;
    }

    public static void HarvestAndClear(
        long[] dstModUpdate,
        long[] dstModDraw,
        long[] dstModBytes,
        long[] dstModCalls,
        long[] dstModUiCalls,
        long[] dstHookTicks,
        long[] dstHookCalls,
        int activeHookCount,
        out long probeCalls)
    {
        int mods = Math.Min(_modCount, dstModUpdate.Length);
        Array.Copy(_modTicksUpdate, dstModUpdate, mods);
        Array.Copy(_modTicksDraw, dstModDraw, mods);
        Array.Copy(_modAllocBytes, dstModBytes, mods);
        Array.Copy(_modCalls, dstModCalls, mods);
        Array.Copy(_modUiCalls, dstModUiCalls, mods);

        Array.Clear(_modTicksUpdate, 0, mods);
        Array.Clear(_modTicksDraw, 0, mods);
        Array.Clear(_modAllocBytes, 0, mods);
        Array.Clear(_modCalls, 0, mods);
        Array.Clear(_modUiCalls, 0, mods);

        int hooks = Math.Min(activeHookCount, Math.Min(_hookTicksUpdate.Length, dstHookTicks.Length));
        for (int i = 0; i < hooks; i++)
        {
            dstHookTicks[i] = _hookTicksUpdate[i] + _hookTicksDraw[i];
            dstHookCalls[i] = _hookCalls[i];
            _hookTicksUpdate[i] = 0;
            _hookTicksDraw[i] = 0;
            _hookAllocBytes[i] = 0;
            _hookCalls[i] = 0;
        }

        probeCalls = _totalProbeCallsThisTick;
        _totalProbeCallsThisTick = 0;
    }

    public static void HarvestNestedMatrix(long[] dstCalls, long[] dstTicks)
    {
        int len = Math.Min(_nestedCalls.Length, Math.Min(dstCalls.Length, dstTicks.Length));
        if (len == 0) return;
        Array.Copy(_nestedCalls, dstCalls, len);
        Array.Copy(_nestedTicks, dstTicks, len);
        Array.Clear(_nestedCalls, 0, len);
        Array.Clear(_nestedTicks, 0, len);
    }

    public static void Clear()
    {
        Array.Clear(_modTicksUpdate);
        Array.Clear(_modTicksDraw);
        Array.Clear(_modAllocBytes);
        Array.Clear(_modCalls);
        Array.Clear(_modUiCalls);
        Array.Clear(_catTicks);
        Array.Clear(_loaderSlotCalls);
        Array.Clear(_hookTicksUpdate);
        Array.Clear(_hookTicksDraw);
        Array.Clear(_hookAllocBytes);
        Array.Clear(_hookCalls);
        Array.Clear(_nestedCalls);
        Array.Clear(_nestedTicks);
        _totalProbeCallsThisTick = 0;
    }
}
