using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MonoMod.RuntimeDetour;

namespace PerformanceProfiler.Profiling;

/// <summary>
/// Disposes MonoMod's retained ILContext snapshots after installing ILHooks so
/// Mono.Cecil graphs don't linger in managed memory (keeps SourceCloneIl intact).
/// </summary>
internal static class TrimScaffolding
{
    public static int Trim(IReadOnlyList<ILHook> hooks)
    {
        int trimmed = 0;
        try
        {
            FieldInfo? stateField = typeof(ILHook).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo? hookField = typeof(ILHook).GetField("hook", BindingFlags.NonPublic | BindingFlags.Instance);
            if (stateField is null || hookField is null)
                return 0;

            FieldInfo? noConfigField = null;
            FieldInfo? entryHookField = null;
            FieldInfo? lastCtxField = null;
            FieldInfo? curCtxField = null;

            for (int i = 0; i < hooks.Count; i++)
            {
                ILHook h = hooks[i];
                object? state = stateField.GetValue(h);
                object? hook = hookField.GetValue(h);
                if (state is null || hook is null) continue;

                noConfigField ??= state.GetType().GetField("noConfigIlhooks", BindingFlags.NonPublic | BindingFlags.Instance);
                if (noConfigField?.GetValue(state) is not IEnumerable list) continue;

                foreach (object? entry in list)
                {
                    if (entry is null) continue;
                    if (entryHookField is null)
                    {
                        Type et = entry.GetType();
                        entryHookField = et.GetField("Hook", BindingFlags.Public | BindingFlags.Instance);
                        lastCtxField = et.GetField("LastContext", BindingFlags.Public | BindingFlags.Instance);
                        curCtxField = et.GetField("CurrentContext", BindingFlags.Public | BindingFlags.Instance);
                    }

                    if (entryHookField is null || lastCtxField is null || curCtxField is null)
                        break;

                    if (!ReferenceEquals(entryHookField.GetValue(entry), hook))
                        continue;

                    object? last = lastCtxField.GetValue(entry);
                    object? cur = curCtxField.GetValue(entry);
                    if (last is null || !ReferenceEquals(last, cur))
                        break;

                    (last as IDisposable)?.Dispose();
                    lastCtxField.SetValue(entry, null);
                    curCtxField.SetValue(entry, null);
                    trimmed++;
                    break;
                }
            }
        }
        catch
        {
            // Non-fatal: trimming is a memory optimization only.
        }

        return trimmed;
    }
}
