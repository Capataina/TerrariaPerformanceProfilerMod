using System;

namespace PerformanceProfiler.Data;

public readonly record struct ModUsageCounters(
    long ItemsHeldTicks,
    long EquippedTicks,
    long BiomeTicks,
    long ItemsCreated,
    long NpcsSpawned,
    long NpcsKilled,
    long BossesFought,
    long BuffsApplied,
    long UiTicks)
{
    /// <summary>Gameplay content interactions excluding passive HUD/UI layer ticks.</summary>
    public long ContentInteractions =>
        ItemsHeldTicks + EquippedTicks + BiomeTicks + ItemsCreated + NpcsKilled + BossesFought + BuffsApplied;

    /// <summary>Total engagement signal including QoL UI hooks (only applicable to Utility mods).</summary>
    public long TotalInteractions => ContentInteractions + UiTicks;

    public bool HasAnyEngagement => ContentInteractions > 0;
}

/// <summary>
/// Bounded fixed-size in-RAM per-mod engagement tracker (zero disk writes during gameplay).
/// Tracks both Content interaction (items, armor/accessories, biomes, NPCs, bosses, buffs)
/// and QoL/UI-hook touches (S11) so utility mods register real activity.
/// </summary>
public sealed class UsageTracker
{
    private long[] _itemsHeldTicks = Array.Empty<long>();
    private long[] _equippedTicks = Array.Empty<long>();
    private long[] _biomeTicks = Array.Empty<long>();
    private long[] _itemsCreated = Array.Empty<long>();
    private long[] _npcsSpawned = Array.Empty<long>();
    private long[] _npcsKilled = Array.Empty<long>();
    private long[] _bossesFought = Array.Empty<long>();
    private long[] _buffsApplied = Array.Empty<long>();
    private long[] _uiTicks = Array.Empty<long>();

    public int ModCount => _itemsHeldTicks.Length;

    public void Reset(int modCount)
    {
        int n = Math.Max(0, modCount);
        _itemsHeldTicks = new long[n];
        _equippedTicks = new long[n];
        _biomeTicks = new long[n];
        _itemsCreated = new long[n];
        _npcsSpawned = new long[n];
        _npcsKilled = new long[n];
        _bossesFought = new long[n];
        _buffsApplied = new long[n];
        _uiTicks = new long[n];
    }

    public void RecordHeldItemTick(int modId) { if ((uint)modId < (uint)_itemsHeldTicks.Length) _itemsHeldTicks[modId]++; }
    public void RecordEquippedTick(int modId) { if ((uint)modId < (uint)_equippedTicks.Length) _equippedTicks[modId]++; }
    public void RecordBiomeTick(int modId) { if ((uint)modId < (uint)_biomeTicks.Length) _biomeTicks[modId]++; }
    public void RecordItemCreated(int modId) { if ((uint)modId < (uint)_itemsCreated.Length) _itemsCreated[modId]++; }
    public void RecordNpcSpawned(int modId) { if ((uint)modId < (uint)_npcsSpawned.Length) _npcsSpawned[modId]++; }
    public void RecordNpcKilled(int modId) { if ((uint)modId < (uint)_npcsKilled.Length) _npcsKilled[modId]++; }
    public void RecordBossFought(int modId) { if ((uint)modId < (uint)_bossesFought.Length) _bossesFought[modId]++; }
    public void RecordBuffApplied(int modId) { if ((uint)modId < (uint)_buffsApplied.Length) _buffsApplied[modId]++; }
    public void RecordUiTick(int modId) { if ((uint)modId < (uint)_uiTicks.Length) _uiTicks[modId]++; }

    public ModUsageCounters Get(int modId)
    {
        if ((uint)modId >= (uint)_itemsHeldTicks.Length)
            return default;
        return new ModUsageCounters(
            _itemsHeldTicks[modId],
            _equippedTicks[modId],
            _biomeTicks[modId],
            _itemsCreated[modId],
            _npcsSpawned[modId],
            _npcsKilled[modId],
            _bossesFought[modId],
            _buffsApplied[modId],
            _uiTicks[modId]);
    }
}
