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

        // VanillaDetours (On.*) wrapper calling another mod's loader hook must NEVER log a bogus Mod 0 -> Mod 2 edge.
        ProbeStack.EnterFixed(0, 0, (int)HookCategory.VanillaDetours);
        ProbeStack.EnterFixed(2, 2, (int)HookCategory.Systems);
        ProbeStack.Leave();
        ProbeStack.Leave();
        PerModAttribution.HarvestNestedMatrix(calls, ticks);
        Assert.Equal(0, calls[0 * 3 + 2]);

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

    [Fact]
    public void RewriteFixedMethod_ExcludesOrigDelegate_AndPreventsVanillaBillingOrBogusEdges()
    {
        using var asm = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("OnDetourTest", new Version(1, 0)),
            "OnDetourTest", ModuleKind.Dll);
        ModuleDefinition mod = asm.MainModule;

        TypeReference origDelType = mod.ImportReference(typeof(Action<int>));
        MethodReference invokeRef = mod.ImportReference(typeof(Action<int>).GetMethod("Invoke")!);

        var hostType = new TypeDefinition("TestNs", "TestDetourHost", TypeAttributes.Public | TypeAttributes.Class, mod.TypeSystem.Object);
        mod.Types.Add(hostType);
        var detour = new MethodDefinition(
            "Hook_Main_DoDraw",
            MethodAttributes.Public | MethodAttributes.Static,
            mod.TypeSystem.Void);
        hostType.Methods.Add(detour);
        detour.Parameters.Add(new ParameterDefinition("orig", ParameterAttributes.None, origDelType));
        detour.Parameters.Add(new ParameterDefinition("val", ParameterAttributes.None, mod.TypeSystem.Int32));

        ILProcessor il = detour.Body.GetILProcessor();
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldarg_1));
        il.Append(il.Create(OpCodes.Callvirt, invokeRef));
        il.Append(il.Create(OpCodes.Ret));

        RewriteResult res = LoaderIlRewriter.RewriteFixedMethod(detour, modId: 0, hookId: 0, (int)HookCategory.VanillaDetours, excludeOrigDelegate: true);
        Assert.Null(res.Error);
        Assert.Equal(2, res.SitesInstrumented); // 1 method wrapper + 1 orig() site
        Assert.True(LoaderIlRewriter.TryComputeStackDepths(detour, out _, out _));

        // Verify EnterOrig immediately precedes callvirt Action<int>::Invoke and Leave follows it.
        var instrs = detour.Body.Instructions;
        int callIdx = instrs.ToList().FindIndex(i => i.OpCode == OpCodes.Callvirt && i.Operand is MethodReference mr && mr.Name == "Invoke");
        Assert.True(callIdx > 0);
        Assert.Equal(nameof(ProbeStack.EnterOrig), ((MethodReference)instrs[callIdx - 1].Operand).Name);
        Assert.Equal(nameof(ProbeStack.Leave), ((MethodReference)instrs[callIdx + 1].Operand).Name);

        // Runtime execution check: Mod 0 wraps a 10ms vanilla orig() that invokes Mod 1 for 1ms.
        // Mod 0 must NOT be billed vanilla's 10ms, and Mod 0 -> Mod 1 must NOT record a bogus nested edge.
        HookTable.Reset(_ => -1);
        PerModAttribution.Configure(2);
        PerModAttribution.CurrentPhaseIsUpdate = false;
        ProbeStack.ResetThreadState();
        ProbeStack.SampleAllocThisTick = true;
        ProbeStack.Enabled = true;

        int saved = ProbeStack.GetDepth();
        ProbeStack.EnterFixed(0, 0, (int)HookCategory.VanillaDetours);
        ProbeStack.EnterOrig();
        BusyWaitMs(8.0);
        ProbeStack.EnterFixed(1, 1, (int)HookCategory.Systems);
        BusyWaitMs(1.5);
        ProbeStack.Leave(); // Mod 1
        ProbeStack.Leave(); // Vanilla orig sentinel
        ProbeStack.UnwindTo(saved);
        ProbeStack.Enabled = false;

        var modUp = new long[2];
        var modDraw = new long[2];
        var modBytes = new long[2];
        var modCalls = new long[2];
        var modUi = new long[2];
        var hTicks = new long[4];
        var hCalls = new long[4];
        PerModAttribution.HarvestAndClear(modUp, modDraw, modBytes, modCalls, modUi, hTicks, hCalls, 2, out _);

        double mod0Ms = modDraw[0] * Time.TicksToMs;
        double mod1Ms = modDraw[1] * Time.TicksToMs;
        Assert.True(mod0Ms < 2.0, $"Expected Mod 0 exclusive time < 2.0 ms (orig excluded), got {mod0Ms:0.00} ms");
        Assert.True(mod1Ms >= 1.0, $"Expected Mod 1 inside orig() to keep its >=1.0 ms, got {mod1Ms:0.00} ms");

        var nestedCalls = new long[4];
        var nestedTicks = new long[4];
        PerModAttribution.HarvestNestedMatrix(nestedCalls, nestedTicks);
        Assert.Equal(0, nestedCalls[0 * 2 + 1]); // Zero bogus Mod 0 -> Mod 1 edge across orig()
    }

    [Fact]
    public void OverheadGovernor_AutoPausesRunawayOnDetoursAndLoaderDoors_AndEnforcesTotalBudget()
    {
        var gov = new OverheadGovernor();
        bool onDetourUndone = false;
        bool loaderUndone = false;
        bool budgetUndone = false;

        gov.RegisterFixedHook(0, "On.TileDrawing.DrawSingleTile", "On.*", () => onDetourUndone = true);
        gov.RegisterFixedHook(1, "On.Main.Update", "On.*", () => budgetUndone = true);
        gov.RegisterLoaderSlotHook(0, "TileLoader.PreDraw", () => loaderUndone = true);

        var hookCalls = new long[4];
        var slotCalls = new long[4];

        // 1. Sustained high-frequency On.* detour (>350/tick for 3 ticks) & *Loader (>1200/tick for 3 ticks) -> both auto-undo.
        hookCalls[0] = 450;
        slotCalls[0] = 1500;
        Assert.Equal(0, gov.EvaluateTick(hookCalls, slotCalls, totalProbeCalls: 1950, measuredNsPerProbe: 100));
        Assert.Equal(0, gov.EvaluateTick(hookCalls, slotCalls, totalProbeCalls: 1950, measuredNsPerProbe: 100));
        Assert.Equal(2, gov.EvaluateTick(hookCalls, slotCalls, totalProbeCalls: 1950, measuredNsPerProbe: 100));
        Assert.True(onDetourUndone);
        Assert.True(loaderUndone);
        Assert.False(budgetUndone);

        // 2. Total observer budget exceeded (>0.50 ms/tick for 5 ticks) sheds top remaining active hook (>=100 calls/tick).
        hookCalls[0] = 0;
        slotCalls[0] = 0;
        hookCalls[1] = 200;
        for (int t = 0; t < 4; t++)
            Assert.Equal(0, gov.EvaluateTick(hookCalls, slotCalls, totalProbeCalls: 3000, measuredNsPerProbe: 250));
        Assert.Equal(1, gov.EvaluateTick(hookCalls, slotCalls, totalProbeCalls: 3000, measuredNsPerProbe: 250));
        Assert.True(budgetUndone);
        Assert.Equal(3, gov.SnapshotPaused().Length);
    }

    [Fact]
    public void IsDelegateType_MatchesOrigDelegatesFromUnresolvableAssemblies_WithoutCallingResolve()
    {
        using var asm = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("UnresolvableHost", new Version(1, 0)),
            "UnresolvableHost", ModuleKind.Dll);
        ModuleDefinition mod = asm.MainModule;

        // Reference a completely non-existent mod assembly — calling Resolve() would throw AssemblyResolutionException!
        var fakeScope = new AssemblyNameReference("NonExistentModAsm", new Version(1, 0, 0, 0));
        var onMainRef = new TypeReference("Terraria", "On_Main", mod, fakeScope);
        var origDoDrawRef = new TypeReference("", "orig_DoDraw", mod, fakeScope) { DeclaringType = onMainRef };

        Assert.True(LoaderIlRewriter.IsDelegateType(origDoDrawRef));

        // Verify RewriteFixedMethod wraps callvirt orig_DoDraw::Invoke cleanly with 0 exceptions.
        var hostType = new TypeDefinition("TestNs", "ModHookHost", TypeAttributes.Public | TypeAttributes.Class, mod.TypeSystem.Object);
        mod.Types.Add(hostType);
        var detour = new MethodDefinition("On_Main_DoDraw", MethodAttributes.Public | MethodAttributes.Static, mod.TypeSystem.Void);
        detour.Parameters.Add(new ParameterDefinition("orig", ParameterAttributes.None, origDoDrawRef));
        hostType.Methods.Add(detour);

        var invokeRef = new MethodReference("Invoke", mod.TypeSystem.Void, origDoDrawRef) { HasThis = true };
        ILProcessor il = detour.Body.GetILProcessor();
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Callvirt, invokeRef));
        il.Append(il.Create(OpCodes.Ret));

        RewriteResult res = LoaderIlRewriter.RewriteFixedMethod(detour, 0, 0, (int)HookCategory.VanillaDetours, excludeOrigDelegate: true);
        Assert.Null(res.Error);
        Assert.Equal(2, res.SitesInstrumented); // 1 outer + 1 orig_DoDraw::Invoke
        Assert.True(LoaderIlRewriter.TryComputeStackDepths(detour, out _, out _));
    }

    private static void BusyWaitMs(double ms)
    {
        long target = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(ms * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        while (System.Diagnostics.Stopwatch.GetTimestamp() < target) { }
    }

    private sealed class DormantBossA { }
}
