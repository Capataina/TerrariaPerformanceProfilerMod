using System;
using System.Diagnostics;

namespace PerformanceProfiler.Data.Primitives;

public static class Time
{
    public static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
    public static readonly double TicksToUs = 1_000_000.0 / Stopwatch.Frequency;

    public static long NowTicks() => Stopwatch.GetTimestamp();
    public static double TicksToMilliseconds(long ticks) => ticks * TicksToMs;
}
