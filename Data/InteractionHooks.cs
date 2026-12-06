using PerformanceProfiler.Profiling;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace PerformanceProfiler.Data;

/// <summary>
/// Ultra-lightweight in-RAM engagement hooks (zero allocations, zero disk writes).
/// Feeds UsageTracker so UnusedHeavyMod knows which Content mods the player actually touched.
/// </summary>
public sealed class ProfilerInteractionItem : GlobalItem
{
    public override void OnCreated(Item item, ItemCreationContext context)
    {
        if (item?.ModItem?.Mod is not null)
            ProfilerSystem.ActiveUsage?.RecordItemCreated(ModRoster.ResolveModId(item.ModItem.Mod.Name));
    }

    public override bool OnPickup(Item item, Player player)
    {
        if (item?.ModItem?.Mod is not null)
            ProfilerSystem.ActiveUsage?.RecordItemCreated(ModRoster.ResolveModId(item.ModItem.Mod.Name));
        return true;
    }
}

public sealed class ProfilerInteractionNpc : GlobalNPC
{
    public override void OnSpawn(NPC npc, IEntitySource source)
    {
        if (npc?.ModNPC?.Mod is not null)
            ProfilerSystem.ActiveUsage?.RecordNpcSpawned(ModRoster.ResolveModId(npc.ModNPC.Mod.Name));
    }

    public override void OnKill(NPC npc)
    {
        if (npc?.ModNPC?.Mod is not null)
            ProfilerSystem.ActiveUsage?.RecordNpcKilled(ModRoster.ResolveModId(npc.ModNPC.Mod.Name));
    }
}

public sealed class ProfilerInteractionBuff : GlobalBuff
{
    public override void Update(int type, Player player, ref int buffIndex)
    {
        ModBuff? mb = BuffLoader.GetBuff(type);
        if (mb?.Mod is not null)
            ProfilerSystem.ActiveUsage?.RecordBuffApplied(ModRoster.ResolveModId(mb.Mod.Name));
    }
}
