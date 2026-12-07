using System;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MethodBody = Mono.Cecil.Cil.MethodBody;

namespace PerformanceProfiler.Profiling;

public readonly record struct RewriteResult(
    int SitesInstrumented,
    int SitesSkipped,
    bool OuterFinallyAdded,
    string? Error);

/// <summary>
/// Pure Mono.Cecil IL rewriter for tModLoader central *Loader doorway methods
/// and fixed On.* / Mod.Call hooks.
///
/// Key invariants:
/// 1. Never nests try/finally inside ref-struct ReadOnlySpan/Enumerator loops.
///    Uses stack-neutral Enter/Leave pairs around each matched callvirt/delegate call
///    plus a single outer depth-watermark finally block (ProbeStack.UnwindTo).
/// 2. Expands all short-form branches before editing so inserted probes never
///    overflow sbyte branch offsets.
/// 3. Never touches arguments, byref parameters, or return values of any mod hook.
/// </summary>
public static class LoaderIlRewriter
{
    private static readonly HashSet<string> ModReceiverTypes = new(StringComparer.Ordinal)
    {
        "Terraria.ModLoader.ModSystem",
        "Terraria.ModLoader.ModPlayer",
        "Terraria.ModLoader.ModNPC",
        "Terraria.ModLoader.GlobalNPC",
        "Terraria.ModLoader.ModProjectile",
        "Terraria.ModLoader.GlobalProjectile",
        "Terraria.ModLoader.ModItem",
        "Terraria.ModLoader.GlobalItem",
        "Terraria.ModLoader.ModTile",
        "Terraria.ModLoader.GlobalTile",
        "Terraria.ModLoader.ModBlockType",
        "Terraria.ModLoader.ModTree",
        "Terraria.ModLoader.ModPalmTree",
        "Terraria.ModLoader.ModCactus",
        "Terraria.ModLoader.ModBuff",
        "Terraria.ModLoader.GlobalBuff"
    };

    private static readonly MethodInfo EnterObjectMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.EnterObject), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo EnterDelegateMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.EnterDelegate), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo EnterFixedMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.EnterFixed), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo EnterOrigMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.EnterOrig), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo LeaveMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.Leave), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo GetDepthMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.GetDepth), BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo UnwindToMethod =
        typeof(ProbeStack).GetMethod(nameof(ProbeStack.UnwindTo), BindingFlags.Public | BindingFlags.Static)!;

    /// <summary>
    /// Returns true if <paramref name="callee"/> is a hook invocation site inside a *Loader
    /// method (either a ModType/GlobalType virtual hook or a TileLoader/BuffLoader Delegate.Invoke).
    /// </summary>
    public static bool TryClassifyCallSite(MethodReference callee, out bool isDelegateInvoke)
    {
        isDelegateInvoke = false;
        if (!callee.HasThis)
            return false;

        string name = callee.Name;
        if (name.StartsWith("get_", StringComparison.Ordinal) ||
            name.StartsWith("set_", StringComparison.Ordinal) ||
            name == ".ctor" || name == "ToString" || name == "Equals" || name == "GetHashCode")
        {
            return false;
        }

        string declFull = callee.DeclaringType.FullName;
        if (ModReceiverTypes.Contains(declFull))
            return true;

        if (name == "Invoke" && IsDelegateType(callee.DeclaringType))
        {
            isDelegateInvoke = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Fast, allocation-free delegate check by type name only.
    /// NEVER calls <c>typeRef.Resolve()</c>: resolving external mod/tML assemblies inside
    /// MonoMod ILContexts re-parses multi-megabyte Cecil metadata graphs (+3 GB RAM &amp; 20s load)
    /// and throws AssemblyResolutionException for in-memory mod assemblies.
    /// </summary>
    public static bool IsDelegateType(TypeReference typeRef)
    {
        string name = typeRef.Name;
        if (name.StartsWith("orig_", StringComparison.Ordinal) ||
            name.StartsWith("hook_", StringComparison.Ordinal))
        {
            return true;
        }

        string fn = typeRef.FullName;
        return fn.StartsWith("System.Action", StringComparison.Ordinal) ||
               fn.StartsWith("System.Func", StringComparison.Ordinal) ||
               fn.Contains("/Delegate", StringComparison.Ordinal) ||
               fn.Contains("Delegate", StringComparison.Ordinal);
    }

    /// <summary>
    /// Rewrites a *Loader method body, wrapping every matched Mod*/Global* callvirt
    /// or Delegate.Invoke site with ProbeStack.EnterObject/EnterDelegate + Leave.
    /// </summary>
    public static RewriteResult RewriteLoaderMethod(
        MethodDefinition method,
        Func<MethodReference, bool, int> allocateSlot)
    {
        if (!method.HasBody || method.Body.Instructions.Count == 0)
            return new RewriteResult(0, 0, false, "No method body");

        try
        {
            MethodBody body = method.Body;
            ExpandShortBranches(body);

            // Identify candidate call sites before mutating instructions.
            var candidates = new List<(Instruction CallInstr, MethodReference Callee, bool IsDelegate)>();
            foreach (Instruction ins in body.Instructions)
            {
                if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
                    ins.Operand is MethodReference mr &&
                    TryClassifyCallSite(mr, out bool isDel))
                {
                    candidates.Add((ins, mr, isDel));
                }
            }

            if (candidates.Count == 0)
                return new RewriteResult(0, 0, false, null);

            // Compute exact stack depths & branch targets on the original unmutated body.
            var branchTargets = CollectBranchTargets(body);
            if (!TryComputeStackDepths(method, out int[] stackBefore, out int[] stackAfter))
                return new RewriteResult(0, candidates.Count, false, "Stack depth analysis failed");

            var instrToIndex = new Dictionary<Instruction, int>(body.Instructions.Count);
            for (int i = 0; i < body.Instructions.Count; i++)
                instrToIndex[body.Instructions[i]] = i;

            // Plan edits before mutating so indices remain valid.
            var plans = new List<SitePlan>(candidates.Count);
            int skipped = 0;

            foreach (var (callInstr, callee, isDel) in candidates)
            {
                int callIdx = instrToIndex[callInstr];
                int argCount = callee.Parameters.Count;
                if (argCount == 0)
                {
                    plans.Add(new SitePlan(callInstr, null, callee, isDel, SiteMode.ZeroArgDup));
                    continue;
                }

                // Prefer receiver-producer capture: zero arg spilling, 100% byref-safe.
                int recvDepth = stackBefore[callIdx] - (argCount + 1);
                int prodIdx = FindReceiverProducerInBlock(body, callIdx, recvDepth, stackBefore, stackAfter, branchTargets);
                if (prodIdx >= 0)
                {
                    plans.Add(new SitePlan(callInstr, body.Instructions[prodIdx], callee, isDel, SiteMode.CaptureAfterProducer));
                    continue;
                }

                // Fallback: spill non-byref arguments only if no byref parameter exists.
                bool hasByRef = false;
                for (int p = 0; p < argCount; p++)
                {
                    if (callee.Parameters[p].ParameterType.IsByReference)
                    {
                        hasByRef = true;
                        break;
                    }
                }

                if (!hasByRef)
                    plans.Add(new SitePlan(callInstr, null, callee, isDel, SiteMode.SpillArgs));
                else
                    skipped++;
            }

            if (plans.Count == 0)
                return new RewriteResult(0, skipped, false, null);

            ModuleDefinition module = method.Module;
            MethodReference enterObjRef = module.ImportReference(EnterObjectMethod);
            MethodReference enterDelRef = module.ImportReference(EnterDelegateMethod);
            MethodReference leaveRef = module.ImportReference(LeaveMethod);
            TypeReference objType = module.ImportReference(typeof(object));

            body.InitLocals = true;

            ILProcessor il = body.GetILProcessor();

            foreach (SitePlan plan in plans)
            {
                int slotId = allocateSlot(plan.Callee, plan.IsDelegate);
                MethodReference enterRef = plan.IsDelegate ? enterDelRef : enterObjRef;

                if (plan.Mode == SiteMode.ZeroArgDup)
                {
                    Instruction dup = il.Create(OpCodes.Dup);
                    Instruction ldc = il.Create(OpCodes.Ldc_I4, slotId);
                    Instruction enter = il.Create(OpCodes.Call, enterRef);
                    Instruction leave = il.Create(OpCodes.Call, leaveRef);

                    InsertBeforeRetargetingBranches(body, il, plan.CallInstr, new[] { dup, ldc, enter });
                    il.InsertAfter(plan.CallInstr, leave);
                }
                else if (plan.Mode == SiteMode.CaptureAfterProducer)
                {
                    // Dedicated receiver local per site so nested calls in argument expressions never clobber outer receiver.
                    VariableDefinition siteRecvLocal = CreateLocal(body, objType);
                    Instruction dup = il.Create(OpCodes.Dup);
                    Instruction stRecv = il.Create(OpCodes.Stloc, siteRecvLocal);
                    il.InsertAfter(plan.ReceiverProducer!, dup);
                    il.InsertAfter(dup, stRecv);

                    Instruction ldRecv = il.Create(OpCodes.Ldloc, siteRecvLocal);
                    Instruction ldc = il.Create(OpCodes.Ldc_I4, slotId);
                    Instruction enter = il.Create(OpCodes.Call, enterRef);
                    Instruction leave = il.Create(OpCodes.Call, leaveRef);

                    InsertBeforeRetargetingBranches(body, il, plan.CallInstr, new[] { ldRecv, ldc, enter });
                    il.InsertAfter(plan.CallInstr, leave);
                }
                else // SpillArgs (no byref)
                {
                    int argCount = plan.Callee.Parameters.Count;
                    var argLocals = new VariableDefinition[argCount];
                    var prefix = new List<Instruction>(argCount * 2 + 3);
                    for (int p = argCount - 1; p >= 0; p--)
                    {
                        TypeReference pType = ResolveParamType(module, plan.Callee, plan.Callee.Parameters[p].ParameterType);
                        argLocals[p] = CreateLocal(body, pType);
                        prefix.Add(il.Create(OpCodes.Stloc, argLocals[p]));
                    }
                    prefix.Add(il.Create(OpCodes.Dup));
                    prefix.Add(il.Create(OpCodes.Ldc_I4, slotId));
                    prefix.Add(il.Create(OpCodes.Call, enterRef));
                    for (int p = 0; p < argCount; p++)
                        prefix.Add(il.Create(OpCodes.Ldloc, argLocals[p]));

                    InsertBeforeRetargetingBranches(body, il, plan.CallInstr, prefix);
                    il.InsertAfter(plan.CallInstr, il.Create(OpCodes.Call, leaveRef));
                }
            }

            bool addedFinally = WrapWithOuterDepthFinally(method);
            return new RewriteResult(plans.Count, skipped, addedFinally, null);
        }
        catch (Exception ex)
        {
            return new RewriteResult(0, 0, false, ex.Message);
        }
    }

    /// <summary>
    /// Wraps an entire fixed method (On.* vanilla detour or Mod.Call override)
    /// with ProbeStack.EnterFixed(modId, hookId, category) + outer depth-watermark finally
    /// { ProbeStack.UnwindTo(savedDepth); }. When <paramref name="excludeOrigDelegate"/> is true,
    /// every invocation of parameter 0's orig_* delegate is bracketed with EnterOrig/Leave so
    /// vanilla Terraria execution is subtracted from the wrapping mod's exclusive cost.
    /// </summary>
    public static RewriteResult RewriteFixedMethod(
        MethodDefinition method,
        int modId,
        int hookId,
        int categoryInt,
        bool excludeOrigDelegate = false)
    {
        if (!method.HasBody || method.Body.Instructions.Count == 0)
            return new RewriteResult(0, 0, false, "No method body");
        if (method.ReturnType.IsByReference)
            return new RewriteResult(0, 1, false, "ByRef return skipped");

        try
        {
            MethodBody body = method.Body;
            ExpandShortBranches(body);
            body.InitLocals = true;

            ModuleDefinition module = method.Module;
            MethodReference enterRef = module.ImportReference(EnterFixedMethod);
            MethodReference enterOrigRef = module.ImportReference(EnterOrigMethod);
            MethodReference leaveRef = module.ImportReference(LeaveMethod);
            MethodReference getDepthRef = module.ImportReference(GetDepthMethod);
            MethodReference unwindRef = module.ImportReference(UnwindToMethod);
            ILProcessor il = body.GetILProcessor();

            // Optionally bracket every callvirt/call to parameter 0's orig_* delegate with EnterOrig/Leave.
            int origSites = 0;
            if (excludeOrigDelegate && method.Parameters.Count > 0 && IsDelegateType(method.Parameters[0].ParameterType))
            {
                TypeReference origParamType = method.Parameters[0].ParameterType;
                string origTypeName = origParamType.FullName;
                string origShortName = origParamType.Name;
                var origCalls = new List<Instruction>();
                foreach (Instruction ins in body.Instructions)
                {
                    if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
                        ins.Operand is MethodReference mr &&
                        mr.Name == "Invoke" &&
                        (string.Equals(mr.DeclaringType.FullName, origTypeName, StringComparison.Ordinal) ||
                         string.Equals(mr.DeclaringType.Name, origShortName, StringComparison.Ordinal)))
                    {
                        origCalls.Add(ins);
                    }
                }

                foreach (Instruction callIns in origCalls)
                {
                    if (callIns.Previous?.OpCode == OpCodes.Tail)
                        il.Remove(callIns.Previous);

                    Instruction enterOrig = il.Create(OpCodes.Call, enterOrigRef);
                    Instruction leaveOrig = il.Create(OpCodes.Call, leaveRef);
                    InsertBeforeRetargetingBranches(body, il, callIns, new[] { enterOrig });
                    il.InsertAfter(callIns, leaveOrig);
                    origSites++;
                }
            }

            VariableDefinition savedDepth = CreateLocal(body, module.ImportReference(typeof(int)));
            Instruction firstOriginal = body.Instructions[0];
            Instruction callDepth = il.Create(OpCodes.Call, getDepthRef);
            Instruction stDepth = il.Create(OpCodes.Stloc, savedDepth);
            Instruction ldcMod = il.Create(OpCodes.Ldc_I4, modId);
            Instruction ldcHook = il.Create(OpCodes.Ldc_I4, hookId);
            Instruction ldcCat = il.Create(OpCodes.Ldc_I4, categoryInt);
            Instruction enter = il.Create(OpCodes.Call, enterRef);

            il.InsertBefore(firstOriginal, callDepth);
            il.InsertAfter(callDepth, stDepth);
            il.InsertAfter(stDepth, ldcMod);
            il.InsertAfter(ldcMod, ldcHook);
            il.InsertAfter(ldcHook, ldcCat);
            il.InsertAfter(ldcCat, enter);

            bool hasReturn = method.ReturnType.FullName != "System.Void";
            VariableDefinition? retLocal = hasReturn ? CreateLocal(body, method.ReturnType) : null;

            Instruction handlerStart = il.Create(OpCodes.Ldloc, savedDepth);
            Instruction callUnwind = il.Create(OpCodes.Call, unwindRef);
            Instruction endFinally = il.Create(OpCodes.Endfinally);
            Instruction afterHandler = hasReturn ? il.Create(OpCodes.Ldloc, retLocal!) : il.Create(OpCodes.Ret);

            RewriteReturnsToLeave(body, il, firstOriginal, retLocal, afterHandler);

            il.Append(handlerStart);
            il.Append(callUnwind);
            il.Append(endFinally);
            il.Append(afterHandler);
            if (hasReturn)
                il.Append(il.Create(OpCodes.Ret));

            body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
            {
                TryStart = firstOriginal,
                TryEnd = handlerStart,
                HandlerStart = handlerStart,
                HandlerEnd = afterHandler
            });

            return new RewriteResult(1 + origSites, 0, true, null);
        }
        catch (Exception ex)
        {
            return new RewriteResult(0, 1, false, ex.Message);
        }
    }

    private static bool WrapWithOuterDepthFinally(MethodDefinition method)
    {
        if (method.ReturnType.IsByReference)
            return false;

        MethodBody body = method.Body;
        ModuleDefinition module = method.Module;
        MethodReference getDepthRef = module.ImportReference(GetDepthMethod);
        MethodReference unwindRef = module.ImportReference(UnwindToMethod);

        ILProcessor il = body.GetILProcessor();
        VariableDefinition savedDepth = CreateLocal(body, module.ImportReference(typeof(int)));
        bool hasReturn = method.ReturnType.FullName != "System.Void";
        VariableDefinition? retLocal = hasReturn ? CreateLocal(body, method.ReturnType) : null;

        Instruction firstOriginal = body.Instructions[0];
        Instruction callDepth = il.Create(OpCodes.Call, getDepthRef);
        Instruction stDepth = il.Create(OpCodes.Stloc, savedDepth);
        il.InsertBefore(firstOriginal, callDepth);
        il.InsertAfter(callDepth, stDepth);

        Instruction handlerStart = il.Create(OpCodes.Ldloc, savedDepth);
        Instruction callUnwind = il.Create(OpCodes.Call, unwindRef);
        Instruction endFinally = il.Create(OpCodes.Endfinally);
        Instruction afterHandler = hasReturn ? il.Create(OpCodes.Ldloc, retLocal!) : il.Create(OpCodes.Ret);

        RewriteReturnsToLeave(body, il, firstOriginal, retLocal, afterHandler);

        il.Append(handlerStart);
        il.Append(callUnwind);
        il.Append(endFinally);
        il.Append(afterHandler);
        if (hasReturn)
            il.Append(il.Create(OpCodes.Ret));

        body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
        {
            TryStart = firstOriginal,
            TryEnd = handlerStart,
            HandlerStart = handlerStart,
            HandlerEnd = afterHandler
        });
        return true;
    }

    private static void RewriteReturnsToLeave(
        MethodBody body,
        ILProcessor il,
        Instruction firstOriginal,
        VariableDefinition? retLocal,
        Instruction leaveTarget)
    {
        var rets = new List<Instruction>();
        bool seenFirst = false;
        foreach (Instruction ins in body.Instructions)
        {
            if (ReferenceEquals(ins, firstOriginal)) seenFirst = true;
            if (seenFirst && ins.OpCode == OpCodes.Ret)
                rets.Add(ins);
        }

        foreach (Instruction ret in rets)
        {
            if (retLocal is not null)
            {
                // Transform ret in-place to stloc retLocal (preserving branch targets to ret), then append leave.
                ret.OpCode = OpCodes.Stloc;
                ret.Operand = retLocal;
                il.InsertAfter(ret, il.Create(OpCodes.Leave, leaveTarget));
            }
            else
            {
                ret.OpCode = OpCodes.Leave;
                ret.Operand = leaveTarget;
            }
        }
    }

    private static VariableDefinition CreateLocal(MethodBody body, TypeReference type)
    {
        var v = new VariableDefinition(type);
        body.Variables.Add(v);
        return v;
    }

    private static TypeReference ResolveParamType(ModuleDefinition module, MethodReference callee, TypeReference paramType)
    {
        if (paramType is GenericParameter gp && callee.DeclaringType is GenericInstanceType git && gp.Type == GenericParameterType.Type)
            return git.GenericArguments[gp.Position];
        return paramType;
    }

    private static void InsertBeforeRetargetingBranches(
        MethodBody body,
        ILProcessor il,
        Instruction target,
        IReadOnlyList<Instruction> prefix)
    {
        if (prefix.Count == 0) return;

        Instruction first = prefix[0];
        il.InsertBefore(target, first);
        Instruction prev = first;
        for (int i = 1; i < prefix.Count; i++)
        {
            il.InsertAfter(prev, prefix[i]);
            prev = prefix[i];
        }

        // Retarget any branch or exception handler pointing at target so it enters at first.
        foreach (Instruction ins in body.Instructions)
        {
            if (ReferenceEquals(ins.Operand, target))
            {
                ins.Operand = first;
            }
            else if (ins.Operand is Instruction[] switchTargets)
            {
                for (int s = 0; s < switchTargets.Length; s++)
                {
                    if (ReferenceEquals(switchTargets[s], target))
                        switchTargets[s] = first;
                }
            }
        }

        foreach (ExceptionHandler eh in body.ExceptionHandlers)
        {
            if (ReferenceEquals(eh.TryStart, target)) eh.TryStart = first;
            if (ReferenceEquals(eh.TryEnd, target)) eh.TryEnd = first;
            if (ReferenceEquals(eh.HandlerStart, target)) eh.HandlerStart = first;
            if (ReferenceEquals(eh.HandlerEnd, target)) eh.HandlerEnd = first;
            if (ReferenceEquals(eh.FilterStart, target)) eh.FilterStart = first;
        }
    }

    private static int FindReceiverProducerInBlock(
        MethodBody body,
        int callIdx,
        int recvDepth,
        int[] stackBefore,
        int[] stackAfter,
        HashSet<Instruction> branchTargets)
    {
        if (recvDepth < 0) return -1;

        for (int i = callIdx - 1; i >= 0; i--)
        {
            // If an instruction after i (including callIdx) is jumped to from elsewhere,
            // a capture after i would be bypassed along that edge.
            if (branchTargets.Contains(body.Instructions[i + 1]))
                return -1;

            Instruction ins = body.Instructions[i];
            FlowControl fc = ins.OpCode.FlowControl;
            if (fc is FlowControl.Branch or FlowControl.Cond_Branch or FlowControl.Return or FlowControl.Throw)
                return -1;

            if (stackBefore[i] == recvDepth && stackAfter[i] == recvDepth + 1)
                return i;

            if (stackBefore[i] < recvDepth)
                return -1;
        }

        return -1;
    }

    private static HashSet<Instruction> CollectBranchTargets(MethodBody body)
    {
        var targets = new HashSet<Instruction>();
        foreach (Instruction ins in body.Instructions)
        {
            if (ins.Operand is Instruction t)
                targets.Add(t);
            else if (ins.Operand is Instruction[] arr)
                foreach (Instruction st in arr) targets.Add(st);
        }
        foreach (ExceptionHandler eh in body.ExceptionHandlers)
        {
            if (eh.TryStart is not null) targets.Add(eh.TryStart);
            if (eh.TryEnd is not null) targets.Add(eh.TryEnd);
            if (eh.HandlerStart is not null) targets.Add(eh.HandlerStart);
            if (eh.HandlerEnd is not null) targets.Add(eh.HandlerEnd);
            if (eh.FilterStart is not null) targets.Add(eh.FilterStart);
        }
        return targets;
    }

    /// <summary>
    /// Forward CFG worklist computing exact IL evaluation stack depth before/after each instruction.
    /// </summary>
    public static bool TryComputeStackDepths(MethodDefinition method, out int[] before, out int[] after)
    {
        var instrs = method.Body.Instructions;
        int n = instrs.Count;
        before = new int[n];
        after = new int[n];
        Array.Fill(before, -1);

        var idxMap = new Dictionary<Instruction, int>(n);
        for (int i = 0; i < n; i++)
            idxMap[instrs[i]] = i;

        var queue = new Queue<int>();
        before[0] = 0;
        queue.Enqueue(0);

        foreach (ExceptionHandler eh in method.Body.ExceptionHandlers)
        {
            if (eh.HandlerStart is not null && idxMap.TryGetValue(eh.HandlerStart, out int hIdx))
            {
                int entryDepth = eh.HandlerType is ExceptionHandlerType.Catch or ExceptionHandlerType.Filter ? 1 : 0;
                if (before[hIdx] < 0)
                {
                    before[hIdx] = entryDepth;
                    queue.Enqueue(hIdx);
                }
            }
            if (eh.FilterStart is not null && idxMap.TryGetValue(eh.FilterStart, out int fIdx))
            {
                if (before[fIdx] < 0)
                {
                    before[fIdx] = 1;
                    queue.Enqueue(fIdx);
                }
            }
        }

        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int cur = before[i];
            Instruction ins = instrs[i];
            int pop = ComputePopCount(method, ins, cur);
            int push = ComputePushCount(ins);
            int nextDepth = cur - pop + push;
            if (nextDepth < 0)
                return false;
            after[i] = nextDepth;

            FlowControl fc = ins.OpCode.FlowControl;
            if (fc == FlowControl.Branch)
            {
                int targetDepth = ins.OpCode == OpCodes.Leave || ins.OpCode == OpCodes.Leave_S ? 0 : nextDepth;
                if (ins.Operand is Instruction t && idxMap.TryGetValue(t, out int tIdx))
                    Enqueue(tIdx, targetDepth, before, queue);
            }
            else if (fc == FlowControl.Cond_Branch)
            {
                if (i + 1 < n) Enqueue(i + 1, nextDepth, before, queue);
                if (ins.Operand is Instruction t && idxMap.TryGetValue(t, out int tIdx))
                    Enqueue(tIdx, nextDepth, before, queue);
                else if (ins.Operand is Instruction[] sw)
                    foreach (Instruction st in sw)
                        if (idxMap.TryGetValue(st, out int sIdx)) Enqueue(sIdx, nextDepth, before, queue);
            }
            else if (fc is FlowControl.Next or FlowControl.Call or FlowControl.Break or FlowControl.Meta)
            {
                if (i + 1 < n) Enqueue(i + 1, nextDepth, before, queue);
            }
        }

        return true;
    }

    private static void Enqueue(int idx, int depth, int[] before, Queue<int> queue)
    {
        if (before[idx] < 0)
        {
            before[idx] = depth;
            queue.Enqueue(idx);
        }
    }

    private static int ComputePopCount(MethodDefinition method, Instruction ins, int currentDepth)
    {
        return ins.OpCode.StackBehaviourPop switch
        {
            StackBehaviour.Pop0 => 0,
            StackBehaviour.Pop1 or StackBehaviour.Popi or StackBehaviour.Popref => 1,
            StackBehaviour.Pop1_pop1 or StackBehaviour.Popi_pop1 or StackBehaviour.Popi_popi
                or StackBehaviour.Popi_popi8 or StackBehaviour.Popi_popr4 or StackBehaviour.Popi_popr8
                or StackBehaviour.Popref_pop1 or StackBehaviour.Popref_popi => 2,
            StackBehaviour.Popi_popi_popi or StackBehaviour.Popref_popi_popi or StackBehaviour.Popref_popi_popi8
                or StackBehaviour.Popref_popi_popr4 or StackBehaviour.Popref_popi_popr8
                or StackBehaviour.Popref_popi_popref => 3,
            StackBehaviour.PopAll => currentDepth,
            StackBehaviour.Varpop => ComputeVarPop(method, ins),
            _ => 0
        };
    }

    private static int ComputeVarPop(MethodDefinition method, Instruction ins)
    {
        if (ins.OpCode == OpCodes.Ret)
            return method.ReturnType.FullName == "System.Void" ? 0 : 1;

        if (ins.Operand is IMethodSignature sig)
        {
            int count = sig.Parameters.Count;
            if (sig.HasThis && ins.OpCode != OpCodes.Newobj)
                count++;
            if (ins.OpCode == OpCodes.Calli)
                count++;
            return count;
        }
        return 0;
    }

    private static int ComputePushCount(Instruction ins)
    {
        return ins.OpCode.StackBehaviourPush switch
        {
            StackBehaviour.Push0 => 0,
            StackBehaviour.Push1 or StackBehaviour.Pushi or StackBehaviour.Pushi8
                or StackBehaviour.Pushr4 or StackBehaviour.Pushr8 or StackBehaviour.Pushref => 1,
            StackBehaviour.Push1_push1 => 2,
            StackBehaviour.Varpush => ins.Operand is IMethodSignature sig && sig.ReturnType.FullName != "System.Void" ? 1 : 0,
            _ => 0
        };
    }

    /// <summary>Expands all short-form branch instructions to 32-bit offsets so edits never overflow.</summary>
    public static void ExpandShortBranches(MethodBody body)
    {
        foreach (Instruction ins in body.Instructions)
        {
            ins.OpCode = ins.OpCode.Code switch
            {
                Code.Br_S => OpCodes.Br,
                Code.Brfalse_S => OpCodes.Brfalse,
                Code.Brtrue_S => OpCodes.Brtrue,
                Code.Beq_S => OpCodes.Beq,
                Code.Bge_S => OpCodes.Bge,
                Code.Bgt_S => OpCodes.Bgt,
                Code.Ble_S => OpCodes.Ble,
                Code.Blt_S => OpCodes.Blt,
                Code.Bne_Un_S => OpCodes.Bne_Un,
                Code.Bge_Un_S => OpCodes.Bge_Un,
                Code.Bgt_Un_S => OpCodes.Bgt_Un,
                Code.Ble_Un_S => OpCodes.Ble_Un,
                Code.Blt_Un_S => OpCodes.Blt_Un,
                Code.Leave_S => OpCodes.Leave,
                _ => ins.OpCode
            };
        }
    }

    private enum SiteMode { ZeroArgDup, CaptureAfterProducer, SpillArgs }

    private readonly record struct SitePlan(
        Instruction CallInstr,
        Instruction? ReceiverProducer,
        MethodReference Callee,
        bool IsDelegate,
        SiteMode Mode);
}
