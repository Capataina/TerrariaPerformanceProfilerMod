using System;

namespace PerformanceProfiler.Data.Primitives;

/// <summary>
/// Running mean/variance accumulator (Welford's algorithm) with zero heap allocations.
/// </summary>
public struct WelfordStat
{
    public long Count { get; private set; }
    public double Mean { get; private set; }
    public double M2 { get; private set; }
    public double Min { get; private set; }
    public double Max { get; private set; }

    public void Observe(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return;

        if (Count == 0)
        {
            Min = value;
            Max = value;
        }
        else
        {
            if (value < Min) Min = value;
            if (value > Max) Max = value;
        }

        Count++;
        double delta = value - Mean;
        Mean += delta / Count;
        double delta2 = value - Mean;
        M2 += delta * delta2;
    }

    public double Variance => Count > 1 ? M2 / (Count - 1) : 0.0;
    public double StdDev => Count > 1 ? Math.Sqrt(Variance) : 0.0;
}
