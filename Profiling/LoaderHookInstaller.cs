using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using MonoMod.RuntimeDetour;
using PerformanceProfiler.Data.Primitives;
using Terraria.ModLoader;

namespace PerformanceProfiler.Profiling;

/// <summary>
/// Installs lightweight central ILHooks across tModLoader's 7 *Loader doorway classes
/// (~120-150 hot gameplay & rendering methods regardless of mod count), validates every
/// patch inside isolated try/catch blocks (abort-clean S29), and trims retained scaffolding.
/// </summary>
public static class LoaderHookInstaller
{
    private static readonly (Type LoaderType, HookCategory Category, HashSet<string> Methods)[] TargetLoaders =
    {
        (typeof(SystemLoader), HookCategory.Systems, new HashSet<string>(StringComparer.Ordinal)
        {
            "PreUpdateEntities", "PreUpdatePlayers", "PostUpdatePlayers", "PreUpdateNPCs", "PostUpdateNPCs",
            "PreUpdateGores", "PostUpdateGores", "PreUpdateProjectiles", "PostUpdateProjectiles",
            "PreUpdateItems", "PostUpdateItems", "PreUpdateDusts", "PostUpdateDusts",
            "PreUpdateTime", "PostUpdateTime", "PreUpdateWorld", "PostUpdateWorld",
            "PreUpdateInvasions", "PostUpdateInvasions", "PostUpdateEverything", "PostUpdateInput",
            "UpdateUI", "ModifyInterfaceLayers", "PostDrawInterface", "PostDrawTiles",
            "PreDrawMapIconOverlay", "PostDrawFullscreenMap", "ModifyScreenPosition",
            "ModifyTransformMatrix", "ModifyLightingBrightness", "ModifySunLightColor",
            "ResetNearbyTileEffects", "TileCountsAvailable"
        }),
        (typeof(PlayerLoader), HookCategory.Players, new HashSet<string>(StringComparer.Ordinal)
        {
            "ResetEffects", "ResetInfoAccessories", "UpdateDead", "UpdateBadLifeRegen",
            "UpdateLifeRegen", "NaturalLifeRegen", "PreUpdate", "SetControls",
            "PreUpdateBuffs", "PostUpdateBuffs", "UpdateEquips", "PostUpdateEquips",
            "UpdateVisibleAccessories", "UpdateVisibleVanityAccessories", "UpdateDyes",
            "PostUpdateMiscEffects", "PostUpdateRunSpeeds", "PreUpdateMovement", "PostUpdate",
            "FrameEffects", "PreItemCheck", "PostItemCheck", "ProcessTriggers",
            "ModifyHurt", "OnHurt", "OnHitNPC", "OnHitNPCWithItem", "OnHitNPCWithProj",
            "DrawEffects", "ModifyDrawInfo"
        }),
        (typeof(NPCLoader), HookCategory.Npcs, new HashSet<string>(StringComparer.Ordinal)
        {
            "PreAI", "NPCAI", "PostAI", "FindFrame", "CheckActive", "CheckDead", "HitEffect",
            "ModifyHitByItem", "ModifyHitByProjectile", "OnHitByItem", "OnHitByProjectile",
            "ModifyHitPlayer", "OnHitPlayer", "PreDraw", "PostDraw", "DrawBehind",
            "OnSpawn", "OnKill", "SpawnNPC", "EditSpawnRate", "EditSpawnPool"
        }),
        (typeof(ProjectileLoader), HookCategory.Projectiles, new HashSet<string>(StringComparer.Ordinal)
        {
            "PreAI", "ProjectileAI", "PostAI", "ShouldUpdatePosition", "TileCollideStyle",
            "OnTileCollide", "PreKill", "OnKill", "OnSpawn", "ModifyHitNPC", "OnHitNPC",
            "ModifyHitPlayer", "OnHitPlayer", "PreDraw", "PostDraw", "DrawBehind"
        }),
        (typeof(ItemLoader), HookCategory.Items, new HashSet<string>(StringComparer.Ordinal)
        {
            "HoldItem", "UpdateInventory", "UpdateEquip", "UpdateAccessory", "UpdateVanity",
            "Update", "PostUpdate", "UseItem", "UseAnimation", "Shoot", "ModifyShootStats",
            "ModifyWeaponDamage", "ModifyWeaponCrit", "ModifyWeaponKnockback",
            "UseSpeedMultiplier", "PreDrawInWorld", "PostDrawInWorld",
            "PreDrawInInventory", "PostDrawInInventory", "OnCreated", "OnPickup", "GrabRange"
        }),
        (typeof(TileLoader), HookCategory.World, new HashSet<string>(StringComparer.Ordinal)
        {
            "NearbyEffects", "RandomUpdate", "TileFrame", "PostTileFrame", "AnimateTiles",
            "SetAnimationFrame", "ModifyLight", "PreDraw", "PostDraw", "DrawEffects",
            "SpecialDraw", "EmitParticles", "FloorVisuals", "KillTile", "HitWire", "PreHitWire"
        }),
        (typeof(BuffLoader), HookCategory.Buffs, new HashSet<string>(StringComparer.Ordinal)
        {
            "Update", "ReApply", "PreDraw", "PostDraw"
        })
    };

    // UI/input hooks used as QoL engagement signal (S11) so RecipeBrowser/BossChecklist register activity.
    private static readonly HashSet<string> UiHookNames = new(StringComparer.Ordinal)
    {
        "ModifyInterfaceLayers", "PostDrawInterface", "UpdateUI", "ProcessTriggers",
        "PostDrawFullscreenMap", "ModifyTransformMatrix", "DrawInterface"
    };

    private static readonly List<ILHook> InstalledHooks = new();

    public static int InstalledCount => InstalledHooks.Count;

    public static (List<string> Matched, List<string> Skipped) InstallAll(Mod mod, OverheadGovernor? governor = null)
    {
        Uninstall();
        var matched = new List<string>();
        var skipped = new List<string>();

        foreach (var (loaderType, category, allowNames) in TargetLoaders)
        {
            MethodInfo[] methods = loaderType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);

            foreach (MethodInfo method in methods)
            {
                if (!allowNames.Contains(method.Name) || !ShouldInstrumentMethod(method))
                    continue;

                string label = $"{loaderType.Name}.{method.Name}";
                bool isUi = UiHookNames.Contains(method.Name);

                try
                {
                    RewriteResult result = default;
                    var allocatedSlots = new List<int>(2);
                    var hook = new ILHook(method, il =>
                    {
                        result = LoaderIlRewriter.RewriteLoaderMethod(il.Method, (callee, _) =>
                        {
                            int slot = HookTable.RegisterLoaderSlot(loaderType.Name, callee.Name, category, isUi || UiHookNames.Contains(callee.Name));
                            allocatedSlots.Add(slot);
                            return slot;
                        });
                    }, applyByDefault: true);

                    if (result.SitesInstrumented > 0 && result.Error is null)
                    {
                        InstalledHooks.Add(hook);
                        matched.Add(label);
                        if (governor is not null && allocatedSlots.Count > 0)
                        {
                            int undone = 0;
                            Action undoOnce = () =>
                            {
                                if (Interlocked.Exchange(ref undone, 1) == 0)
                                {
                                    try { hook.Undo(); } catch { }
                                }
                            };
                            for (int s = 0; s < allocatedSlots.Count; s++)
                                governor.RegisterLoaderSlotHook(allocatedSlots[s], label, undoOnce);
                        }
                    }
                    else
                    {
                        hook.Dispose();
                        if (result.Error is not null || result.SitesSkipped > 0)
                            skipped.Add($"{label} ({result.Error ?? "skipped-site"})");
                    }
                }
                catch (Exception ex)
                {
                    skipped.Add($"{label} ({ex.GetType().Name}: {ex.Message})");
                    mod.Logger.Warn($"[PerformanceProfiler] Skipped loader {label}: {ex.Message}");
                }
            }
        }

        TrimScaffolding.Trim(InstalledHooks);
        return (matched, skipped);
    }

    public static bool ShouldInstrumentMethod(MethodInfo method)
    {
        if (method.IsSpecialName || method.IsGenericMethod || method.IsGenericMethodDefinition)
            return false;
        if (method.ReturnType.IsByRef)
            return false;
        if (method.GetMethodBody() is null)
            return false;
        return true;
    }

    public static void Uninstall()
    {
        for (int i = InstalledHooks.Count - 1; i >= 0; i--)
        {
            try { InstalledHooks[i].Dispose(); } catch { }
        }
        InstalledHooks.Clear();
    }
}
