using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MonoMod.RuntimeDetour;
using PerformanceProfiler.Data.Primitives;
using Terraria.ModLoader;

namespace PerformanceProfiler.Profiling;

/// <summary>
/// Instruments Door 2 (mod-registered On.* vanilla detours) and Door 3 (Mod.Call overrides).
/// Never calls DetourManager.GetDetourInfo on unhooked vanilla methods, never double-wraps,
/// skips multicast Delegate.Invoke stubs, and unsubscribes cleanly on Mod.Unload.
/// </summary>
public static class VanillaDetourHooks
{
    private static readonly object Sync = new();
    private static readonly List<ILHook> Installed = new();
    private static readonly HashSet<MethodBase> WrappedMethods = new();
    private static Assembly? _selfAssembly;
    private static OverheadGovernor? _governor;
    private static bool _subscribed;

    public static int OnDetourCount { get; private set; }
    public static int OrigSitesExcludedCount { get; private set; }
    public static int ModCallCount { get; private set; }

    public static void BeginWatching(Mod selfMod)
    {
        lock (Sync)
        {
            _selfAssembly = selfMod.Code;
            if (!_subscribed)
            {
                DetourManager.DetourApplied += OnDetourApplied;
                _subscribed = true;
            }
        }
    }

    public static void InstallExisting(Mod selfMod, OverheadGovernor? governor = null)
    {
        lock (Sync)
        {
            _selfAssembly = selfMod.Code;
            _governor = governor;
            InstallExistingOnDetoursLocked(selfMod);
            InstallModCallOverridesLocked(selfMod);
            TrimScaffolding.Trim(Installed);
        }
    }

    private static void InstallExistingOnDetoursLocked(Mod selfMod)
    {
        try
        {
            // Read MonoModHooks.assemblyDetours read-only (same approach as MonoModHooks.DumpOnHooks).
            FieldInfo? field = typeof(MonoModHooks).GetField(
                "assemblyDetours", BindingFlags.NonPublic | BindingFlags.Static);
            if (field?.GetValue(null) is not IDictionary asmDict)
                return;

            foreach (DictionaryEntry kv in asmDict)
            {
                if (kv.Key is not Assembly ownerAsm || ReferenceEquals(ownerAsm, _selfAssembly))
                    continue;
                int modId = ModRoster.ResolveModId(ownerAsm);
                if (modId < 0) continue;

                object? detourList = kv.Value;
                if (detourList is null) continue;

                FieldInfo? detoursField = detourList.GetType().GetField(
                    "detours", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (detoursField?.GetValue(detourList) is not IEnumerable detours)
                    continue;

                foreach (object? item in detours)
                {
                    if (item is DetourInfo info && info.IsApplied)
                        TryWrapDetourInfoLocked(info, modId, selfMod);
                }
            }
        }
        catch (Exception ex)
        {
            selfMod.Logger.Warn($"[PerformanceProfiler] On.* detour scan partial: {ex.Message}");
        }
    }

    private static void InstallModCallOverridesLocked(Mod selfMod)
    {
        foreach (Mod m in ModLoader.Mods)
        {
            if (m is null || ReferenceEquals(m, selfMod) || m.Name == "ModLoader")
                continue;
            int modId = ModRoster.ResolveModId(m.Name);
            if (modId < 0) continue;

            try
            {
                MethodInfo? callMethod = m.GetType().GetMethod(
                    nameof(Mod.Call),
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                    null,
                    new[] { typeof(object[]) },
                    null);
                if (callMethod is null || callMethod.GetMethodBody() is null)
                    continue;
                if (!WrappedMethods.Add(callMethod))
                    continue;

                string label = $"{m.Name}.Call";
                int hookId = HookTable.RegisterFixedHook(modId, HookCategory.CrossModCall, label);
                var ilHook = new ILHook(callMethod, il =>
                {
                    LoaderIlRewriter.RewriteFixedMethod(il.Method, modId, hookId, (int)HookCategory.CrossModCall, excludeOrigDelegate: false);
                }, applyByDefault: true);

                Installed.Add(ilHook);
                _governor?.RegisterFixedHook(hookId, label, "Mod.Call", () => { try { ilHook.Undo(); } catch { } });
                ModCallCount++;
            }
            catch (Exception ex)
            {
                selfMod.Logger.Warn($"[PerformanceProfiler] Skipped Mod.Call on {m.Name}: {ex.Message}");
            }
        }
    }

    private static void OnDetourApplied(DetourInfo info)
    {
        if (!ProbeStack.Enabled) return;
        lock (Sync)
        {
            MethodBase? entry = info.Entry;
            Assembly? asm = entry?.DeclaringType?.Assembly;
            if (asm is null || ReferenceEquals(asm, _selfAssembly))
                return;
            int modId = ModRoster.ResolveModId(asm);
            if (modId < 0) return;

            TryWrapDetourInfoLocked(info, modId, null);
        }
    }

    private static void TryWrapDetourInfoLocked(DetourInfo info, int modId, Mod? loggerMod)
    {
        try
        {
            MethodBase? entry = info.Entry;
            if (entry is null || entry.DeclaringType is null)
                return;
            // Skip multicast Delegate.Invoke stubs and dynamic/abstract methods.
            if (entry.Name == "Invoke" && typeof(Delegate).IsAssignableFrom(entry.DeclaringType))
                return;
            if (entry.IsGenericMethod || entry.IsGenericMethodDefinition || entry.GetMethodBody() is null)
                return;
            if (entry is MethodInfo mi && mi.ReturnType.IsByRef)
                return;
            if (!WrappedMethods.Add(entry))
                return;

            string targetName = info.Method?.Method?.Name ?? entry.Name;
            string targetType = info.Method?.Method?.DeclaringType?.Name ?? "Vanilla";
            string display = $"On.{targetType}.{targetName} ({entry.DeclaringType.Name})";
            int hookId = HookTable.RegisterFixedHook(modId, HookCategory.VanillaDetours, display);

            RewriteResult res = default;
            var ilHook = new ILHook(entry, il =>
            {
                res = LoaderIlRewriter.RewriteFixedMethod(il.Method, modId, hookId, (int)HookCategory.VanillaDetours, excludeOrigDelegate: true);
            }, applyByDefault: true);

            Installed.Add(ilHook);
            _governor?.RegisterFixedHook(hookId, display, "On.*", () => { try { ilHook.Undo(); } catch { } });
            OnDetourCount++;
            if (res.SitesInstrumented > 1)
                OrigSitesExcludedCount += res.SitesInstrumented - 1;
        }
        catch (Exception ex)
        {
            loggerMod?.Logger.Warn($"[PerformanceProfiler] Skipped On.* detour {info.Entry?.Name}: {ex.Message}");
        }
    }

    public static void Uninstall()
    {
        lock (Sync)
        {
            if (_subscribed)
            {
                DetourManager.DetourApplied -= OnDetourApplied;
                _subscribed = false;
            }
            for (int i = Installed.Count - 1; i >= 0; i--)
            {
                try { Installed[i].Dispose(); } catch { }
            }
            Installed.Clear();
            WrappedMethods.Clear();
            OnDetourCount = 0;
            OrigSitesExcludedCount = 0;
            ModCallCount = 0;
            _governor = null;
            _selfAssembly = null;
        }
    }
}
