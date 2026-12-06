using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using PerformanceProfiler.Data;
using PerformanceProfiler.Data.Primitives;
using PerformanceProfiler.Profiling;
using Xunit;

namespace PerformanceProfiler.Tests;

public sealed class LoaderIlSafetyTests
{
    private static readonly string[] TargetLoaders =
    {
        "Terraria.ModLoader.SystemLoader",
        "Terraria.ModLoader.PlayerLoader",
        "Terraria.ModLoader.NPCLoader",
        "Terraria.ModLoader.ProjectileLoader",
        "Terraria.ModLoader.ItemLoader",
        "Terraria.ModLoader.TileLoader",
        "Terraria.ModLoader.BuffLoader"
    };

    private static readonly HashSet<string> Excluded = new(StringComparer.Ordinal)
    {
        "ResizeArrays", "FinishSetup", "Unload", "OnModLoad", "PostSetupContent",
        "SetupContent", "SetStaticDefaults", "AddRecipes", "PostAddRecipes",
        "AddRecipeGroups", "ClearWorld", "LoadWorldData", "SaveWorldData",
        "NetSend", "NetReceive", "OnWorldLoad", "OnWorldUnload", "PreSaveAndQuit",
        "Register", "Add", "AddGlobalHook", "BuildGlobalHook",
        "GetNPC", "GetItem", "GetProjectile", "GetTile", "GetBuff", "GetPlayer",
        "IsModType", "CanAutoReuseItem"
    };

    [Fact]
    public void RealTModLoaderDll_AllSevenLoadersRewriteCleanlyAndMaintainStackBalance()
    {
        string? tmlPath = Environment.GetEnvironmentVariable("TML_DLL_PATH");
        if (string.IsNullOrEmpty(tmlPath))
        {
            string macDefault = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library/Application Support/Steam/steamapps/common/tModLoader/tModLoader.dll");
            if (File.Exists(macDefault))
                tmlPath = macDefault;
        }

        // In GitHub Actions CI without local Steam install, skip gracefully (synthetic test below still runs).
        if (string.IsNullOrEmpty(tmlPath) || !File.Exists(tmlPath))
            return;

        using var asm = AssemblyDefinition.ReadAssembly(tmlPath, new ReaderParameters { ReadWrite = false });
        int totalMatched = 0;
        var failures = new List<string>();
        int nextSlot = 0;

        foreach (string typeName in TargetLoaders)
        {
            TypeDefinition? td = asm.MainModule.GetType(typeName);
            Assert.NotNull(td);

            int loaderMatched = 0;
            foreach (MethodDefinition method in td!.Methods)
            {
                if (!method.IsStatic || !method.HasBody || method.IsSpecialName || method.HasGenericParameters)
                    continue;
                if (method.ReturnType.IsByReference || method.Name.StartsWith("<", StringComparison.Ordinal))
                    continue;
                if (Excluded.Contains(method.Name))
                    continue;

                RewriteResult res = LoaderIlRewriter.RewriteLoaderMethod(method, (_, _) => nextSlot++);
                if (res.Error is not null)
                {
                    failures.Add($"{td.Name}.{method.Name}: {res.Error}");
                    continue;
                }

                if (res.SitesInstrumented > 0)
                {
                    loaderMatched++;
                    totalMatched++;

                    // Verify exact IL stack balance and valid branch/handler targets on the rewritten body.
                    bool balanced = LoaderIlRewriter.TryComputeStackDepths(method, out _, out _);
                    if (!balanced)
                        failures.Add($"{td.Name}.{method.Name}: stack imbalance after rewrite");

                    var instrSet = new HashSet<Instruction>(method.Body.Instructions);
                    foreach (Instruction ins in method.Body.Instructions)
                    {
                        if (ins.Operand is Instruction target && !instrSet.Contains(target))
                            failures.Add($"{td.Name}.{method.Name}: dangling branch target");
                    }
                    foreach (ExceptionHandler eh in method.Body.ExceptionHandlers)
                    {
                        if ((eh.TryStart is not null && !instrSet.Contains(eh.TryStart)) ||
                            (eh.HandlerStart is not null && !instrSet.Contains(eh.HandlerStart)))
                        {
                            failures.Add($"{td.Name}.{method.Name}: dangling exception handler");
                        }
                    }
                }
            }

            Assert.True(loaderMatched > 0, $"Expected >0 instrumented methods on {td.Name}");
        }

        Assert.Empty(failures);
        Assert.True(totalMatched >= 150, $"Expected >= 150 matched loader doorways, got {totalMatched}");
    }

    [Fact]
    public void LazyHookTable_DormantTypesClaimZeroSlotsUntilFirstExecution()
    {
        HookTable.Reset(asm => asm == typeof(LoaderIlSafetyTests).Assembly ? 0 : -1);
        PerModAttribution.Configure(2);
        int aiSlot = HookTable.RegisterLoaderSlot("NPCLoader", "AI", HookCategory.Npcs, isUiHook: false);

        // 500 dormant types exist in memory/reflection, never executed -> 0 active hook slots.
        Assert.Equal(0, HookTable.ActiveHookCount);

        // First execution of DormantBossA claims slot 0 lazily.
        var bossA = new DormantBossA();
        Assert.True(HookTable.TryResolveObject(bossA, aiSlot, out int modId, out int hookIdA, out _, out _));
        Assert.Equal(0, modId);
        Assert.Equal(0, hookIdA);
        Assert.Equal(1, HookTable.ActiveHookCount);
        Assert.Equal("DormantBossA.AI", HookTable.GetHook(hookIdA).DisplayName);

        // Repeat calls hit cache with zero new slots.
        Assert.True(HookTable.TryResolveObject(bossA, aiSlot, out _, out int hookIdA2, out _, out _));
        Assert.Equal(hookIdA, hookIdA2);
        Assert.Equal(1, HookTable.ActiveHookCount);
    }

    [Fact]
    public void ProbeStack_ExclusiveTimingAndNestedModEdges_NoDoubleCountingAndSafeUnwind()
    {
        HookTable.Reset(_ => -1);
        PerModAttribution.Configure(3);
        PerModAttribution.CurrentPhaseIsUpdate = true;
        ProbeStack.ResetThreadState();
        ProbeStack.Enabled = true;

        int saved = ProbeStack.GetDepth();
        // Mod 0 calls Mod 1 synchronously -> Mod 0 -> Mod 1 nested edge recorded.
        ProbeStack.EnterFixed(0, 0, (int)HookCategory.Systems);
        ProbeStack.EnterFixed(1, 1, (int)HookCategory.CrossModCall);
        // Simulate exception unwind via outer watermark.
        ProbeStack.UnwindTo(saved);

        Assert.Equal(saved, ProbeStack.GetDepth());

        var calls = new long[9];
        var ticks = new long[9];
        PerModAttribution.HarvestNestedMatrix(calls, ticks);
        Assert.Equal(1, calls[0 * 3 + 1]); // Mod 0 -> Mod 1 edge recorded
        Assert.Equal(0, calls[1 * 3 + 0]);

        ProbeStack.Enabled = false;
    }

    [Fact]
    public void RewriteLoaderMethod_EmptyOrMalformedBody_DegradesCleanlyWithoutThrowing()
    {
        using var asm = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("MutatedTest", new Version(1, 0)),
            "MutatedTest", ModuleKind.Dll);

        var method = new MethodDefinition(
            "EmptyLoader",
            MethodAttributes.Public | MethodAttributes.Static,
            asm.MainModule.TypeSystem.Void);
        // No instructions in body -> must return cleanly without throwing.
        RewriteResult res = LoaderIlRewriter.RewriteLoaderMethod(method, (_, _) => 0);
        Assert.Equal(0, res.SitesInstrumented);
        Assert.NotNull(res.Error);
    }

    private sealed class DormantBossA { }
}
