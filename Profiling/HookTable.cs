using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using PerformanceProfiler.Data;
using PerformanceProfiler.Data.Primitives;

namespace PerformanceProfiler.Profiling;

public readonly record struct HookMetadata(
    int HookId,
    int ModId,
    HookCategory Category,
    string DisplayName,
    bool IsUiHook);

public readonly record struct LoaderSlotInfo(
    int SlotId,
    string LoaderName,
    string MethodName,
    HookCategory Category,
    bool IsUiHook);

/// <summary>
/// Maps runtime hook receivers (ModType instances or Delegates) plus their
/// loader doorway slot to a lazily claimed flat <c>hookId</c> in ~3 ns.
/// Dormant content (e.g. unspawned endgame bosses) claims zero slots and zero RAM.
/// </summary>
public static class HookTable
{
    private struct CacheEntry
    {
        public object? Key;       // Concrete Type (for ModType) or MethodBase (for Delegate)
        public int LoaderSlot;
        public int HookId;
        public int ModId;
        public HookCategory Category;
        public bool IsUiHook;
    }

    private static readonly object SlowLock = new();
    private static Func<Assembly, int>? _assemblyToModId;

    private static LoaderSlotInfo[] _loaderSlots = new LoaderSlotInfo[512];
    private static int _loaderSlotCount;

    private static HookMetadata[] _hooks = new HookMetadata[512];
    private static int _activeHookCount;

    private static CacheEntry[] _cache = new CacheEntry[4096];
    private static int _cacheMask = 4095;
    private static int _cacheCount;

    public static int ActiveHookCount => _activeHookCount;
    public static int LoaderSlotCount => _loaderSlotCount;

    public static void Reset(Func<Assembly, int> assemblyToModId)
    {
        lock (SlowLock)
        {
            _assemblyToModId = assemblyToModId;
            _loaderSlots = new LoaderSlotInfo[512];
            _loaderSlotCount = 0;
            _hooks = new HookMetadata[512];
            _activeHookCount = 0;
            _cache = new CacheEntry[4096];
            _cacheMask = 4095;
            _cacheCount = 0;
        }
    }

    public static int RegisterLoaderSlot(string loaderName, string methodName, HookCategory category, bool isUiHook)
    {
        lock (SlowLock)
        {
            if (_loaderSlotCount >= _loaderSlots.Length)
                Array.Resize(ref _loaderSlots, _loaderSlots.Length * 2);
            int id = _loaderSlotCount++;
            _loaderSlots[id] = new LoaderSlotInfo(id, loaderName, methodName, category, isUiHook);
            return id;
        }
    }

    /// <summary>Registers a fixed hook (used for On.* vanilla detours and Mod.Call overrides).</summary>
    public static int RegisterFixedHook(int modId, HookCategory category, string displayName, bool isUiHook = false)
    {
        lock (SlowLock)
        {
            int hookId = ClaimHookSlotLocked(modId, category, displayName, isUiHook);
            return hookId;
        }
    }

    public static HookMetadata GetHook(int hookId)
    {
        var arr = _hooks;
        return (uint)hookId < (uint)_activeHookCount && (uint)hookId < (uint)arr.Length
            ? arr[hookId]
            : default;
    }

    public static HookMetadata[] SnapshotHooks()
    {
        lock (SlowLock)
        {
            var copy = new HookMetadata[_activeHookCount];
            Array.Copy(_hooks, copy, _activeHookCount);
            return copy;
        }
    }

    /// <summary>
    /// Hot-path ~3 ns lookup for a ModType/GlobalType receiver passing through a *Loader doorway.
    /// Returns false if receiver is null or belongs to an unprofiled assembly (e.g. vanilla/tML).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryResolveObject(
        object? receiver,
        int loaderSlot,
        out int modId,
        out int hookId,
        out HookCategory category,
        out bool isUiHook)
    {
        if (receiver is null)
        {
            modId = -1; hookId = -1; category = default; isUiHook = false;
            return false;
        }

        Type type = receiver.GetType();
        return TryResolveKey(type, type.Assembly, type.Name, loaderSlot, out modId, out hookId, out category, out isUiHook);
    }

    /// <summary>
    /// Hot-path lookup for Delegate[] invocations in TileLoader / BuffLoader.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryResolveDelegate(
        Delegate? del,
        int loaderSlot,
        out int modId,
        out int hookId,
        out HookCategory category,
        out bool isUiHook)
    {
        if (del is null)
        {
            modId = -1; hookId = -1; category = default; isUiHook = false;
            return false;
        }

        MethodInfo method = del.Method;
        Type? decl = method.DeclaringType;
        if (decl is null)
        {
            modId = -1; hookId = -1; category = default; isUiHook = false;
            return false;
        }

        return TryResolveKey(method, decl.Assembly, decl.Name, loaderSlot, out modId, out hookId, out category, out isUiHook);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryResolveKey(
        object key,
        Assembly asm,
        string typeName,
        int loaderSlot,
        out int modId,
        out int hookId,
        out HookCategory category,
        out bool isUiHook)
    {
        CacheEntry[] table = _cache;
        int mask = table.Length - 1;
        int hash = unchecked(RuntimeHelpers.GetHashCode(key) ^ (loaderSlot * 16777619));
        int idx = hash & mask;

        // Open-addressed linear probe (typically hits on probe 0).
        for (int probe = 0; probe < 8; probe++)
        {
            ref readonly CacheEntry e = ref table[(idx + probe) & mask];
            if (ReferenceEquals(e.Key, key) && e.LoaderSlot == loaderSlot)
            {
                modId = e.ModId;
                hookId = e.HookId;
                category = e.Category;
                isUiHook = e.IsUiHook;
                return modId >= 0;
            }
            if (e.Key is null)
                break;
        }

        return ResolveSlow(key, asm, typeName, loaderSlot, out modId, out hookId, out category, out isUiHook);
    }

    private static bool ResolveSlow(
        object key,
        Assembly asm,
        string typeName,
        int loaderSlot,
        out int modId,
        out int hookId,
        out HookCategory category,
        out bool isUiHook)
    {
        lock (SlowLock)
        {
            // Double-check under lock.
            if (TryFindLocked(key, loaderSlot, out CacheEntry existing))
            {
                modId = existing.ModId;
                hookId = existing.HookId;
                category = existing.Category;
                isUiHook = existing.IsUiHook;
                return modId >= 0;
            }

            int resolvedMod = _assemblyToModId?.Invoke(asm) ?? -1;
            LoaderSlotInfo slotInfo = (uint)loaderSlot < (uint)_loaderSlotCount
                ? _loaderSlots[loaderSlot]
                : new LoaderSlotInfo(loaderSlot, "Loader", "Hook", HookCategory.Systems, false);

            category = slotInfo.Category;
            isUiHook = slotInfo.IsUiHook;
            modId = resolvedMod;

            if (resolvedMod >= 0)
            {
                string displayName = $"{typeName}.{slotInfo.MethodName}";
                hookId = ClaimHookSlotLocked(resolvedMod, category, displayName, isUiHook);
            }
            else
            {
                // Negative-cache unprofiled/vanilla types so we don't re-hit slow path.
                hookId = -1;
            }

            InsertLocked(new CacheEntry
            {
                Key = key,
                LoaderSlot = loaderSlot,
                HookId = hookId,
                ModId = modId,
                Category = category,
                IsUiHook = isUiHook
            });

            return modId >= 0;
        }
    }

    private static int ClaimHookSlotLocked(int modId, HookCategory category, string displayName, bool isUiHook)
    {
        int hookId = _activeHookCount;
        if (hookId >= _hooks.Length)
            Array.Resize(ref _hooks, _hooks.Length * 2);

        _hooks[hookId] = new HookMetadata(hookId, modId, category, displayName, isUiHook);
        PerModAttribution.EnsureHookCapacity(hookId);
        _activeHookCount = hookId + 1;
        return hookId;
    }

    private static bool TryFindLocked(object key, int loaderSlot, out CacheEntry found)
    {
        CacheEntry[] table = _cache;
        int mask = _cacheMask;
        int idx = unchecked(RuntimeHelpers.GetHashCode(key) ^ (loaderSlot * 16777619)) & mask;
        for (int i = 0; i < table.Length; i++)
        {
            CacheEntry e = table[(idx + i) & mask];
            if (e.Key is null) break;
            if (ReferenceEquals(e.Key, key) && e.LoaderSlot == loaderSlot)
            {
                found = e;
                return true;
            }
        }
        found = default;
        return false;
    }

    private static void InsertLocked(in CacheEntry entry)
    {
        if ((_cacheCount + 1) * 2 >= _cache.Length)
            RehashLocked(_cache.Length * 2);

        PlaceInto(_cache, _cacheMask, entry);
        _cacheCount++;
    }

    private static void RehashLocked(int newSize)
    {
        var next = new CacheEntry[newSize];
        int nextMask = newSize - 1;
        for (int i = 0; i < _cache.Length; i++)
        {
            if (_cache[i].Key is not null)
                PlaceInto(next, nextMask, _cache[i]);
        }
        _cache = next;
        _cacheMask = nextMask;
    }

    private static void PlaceInto(CacheEntry[] table, int mask, in CacheEntry entry)
    {
        int idx = unchecked(RuntimeHelpers.GetHashCode(entry.Key!) ^ (entry.LoaderSlot * 16777619)) & mask;
        for (int i = 0; i < table.Length; i++)
        {
            int pos = (idx + i) & mask;
            if (table[pos].Key is null)
            {
                table[pos] = entry;
                return;
            }
        }
    }
}
