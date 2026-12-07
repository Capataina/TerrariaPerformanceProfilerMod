using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PerformanceProfiler.Profiling;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ModLoader;

namespace PerformanceProfiler.Data;

public readonly record struct ContextSnapshot(
    string PrimaryBiome,
    string? ActiveBoss,
    int ActiveBossModId,
    string? ActiveEvent,
    string? ActiveSubworld,
    int ActiveEntityCount,
    int ActiveModBiomeModId)
{
    public string Label
    {
        get
        {
            if (!string.IsNullOrEmpty(ActiveBoss)) return $"Boss ({ActiveBoss})";
            if (!string.IsNullOrEmpty(ActiveEvent)) return ActiveEvent!;
            if (!string.IsNullOrEmpty(ActiveSubworld)) return $"{ActiveSubworld} · {PrimaryBiome}";
            return $"{PrimaryBiome} · {(Main.dayTime ? "Day" : "Night")}";
        }
    }
}

/// <summary>
/// Samples world/player context (biomes via Player.modBiomeFlags BitArray to avoid
/// InModBiome bounds crashes, multi-segment boss dedup via npc.realLife, soft-ref SubworldLibrary)
/// and updates active held-item / equipped-gear / biome engagement ticks in UsageTracker.
/// </summary>
public sealed class ContextTracker
{
    private (string Name, Func<Player, bool> Getter)[] _vanillaZones = Array.Empty<(string, Func<Player, bool>)>();
    private (int BitIndex, string Label, int ModId)[] _modBiomes = Array.Empty<(int, string, int)>();
    private FieldInfo? _modBiomeFlagsField;

    private MethodInfo? _swAnyActive;
    private PropertyInfo? _swCurrent;
    private PropertyInfo? _swFullName;

    private int _lastBossNpcType = -1;

    // Vanilla Player.Zone* flags that describe raw depth/candle/utility states rather than named biomes.
    private static readonly HashSet<string> NonBiomeZoneNames = new(StringComparer.Ordinal)
    {
        "DirtLayerHeight", "RockLayerHeight", "OverworldHeight", "SkyHeight",
        "NormalSpace", "NormalUnderground", "NormalCaverns",
        "PeaceCandle", "WaterCandle", "ShadowCandle",
        "OldOneArmy", "TowerNebula", "TowerSolar", "TowerStardust", "TowerVortex",
        "Forest", "Purity"
    };

    private static string HumanizeZoneName(string raw)
    {
        return raw switch
        {
            "Corrupt" => "Corruption",
            "Glowshroom" => "Glowing Mushroom",
            "UnderworldHeight" => "Underworld",
            "LihzhardTemple" => "Jungle Temple",
            "UndergroundDesert" => "Underground Desert",
            _ => string.Concat(raw.Select((ch, i) => i > 0 && char.IsUpper(ch) && !char.IsUpper(raw[i - 1]) ? $" {ch}" : ch.ToString()))
        };
    }

    public void Initialize()
    {
        try
        {
            _vanillaZones = typeof(Player)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.Name.StartsWith("Zone", StringComparison.Ordinal)
                            && p.PropertyType == typeof(bool)
                            && p.GetMethod is not null
                            && p.GetIndexParameters().Length == 0
                            && !NonBiomeZoneNames.Contains(p.Name.Substring(4)))
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => (HumanizeZoneName(p.Name.Substring(4)), (Func<Player, bool>)Delegate.CreateDelegate(typeof(Func<Player, bool>), p.GetMethod!)))
                .ToArray();

            _modBiomeFlagsField = typeof(Player).GetField(
                "modBiomeFlags", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            var modBiomes = new List<(int, string, int)>();
            foreach (ModBiome mb in ModContent.GetContent<ModBiome>())
            {
                if (mb?.Mod is null) continue;
                int modId = ModRoster.ResolveModId(mb.Mod.Name);
                string label = mb.DisplayName?.Value ?? mb.Name;
                modBiomes.Add((mb.Type, label, modId));
            }
            _modBiomes = modBiomes.ToArray();
        }
        catch
        {
            _vanillaZones = Array.Empty<(string, Func<Player, bool>)>();
            _modBiomes = Array.Empty<(int, string, int)>();
        }

        try
        {
            Type? swSystem = Type.GetType("SubworldLibrary.SubworldSystem, SubworldLibrary", throwOnError: false);
            _swAnyActive = swSystem?.GetMethod("AnyActive", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            _swCurrent = swSystem?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
            Type? swType = Type.GetType("SubworldLibrary.Subworld, SubworldLibrary", throwOnError: false);
            _swFullName = swType?.GetProperty("FullName", BindingFlags.Public | BindingFlags.Instance);
        }
        catch { }
    }

    public ContextSnapshot SampleAndTrackUsage(UsageTracker usage)
    {
        if (Main.dedServ)
        {
            SampleBossAndEntities(out string? srvBoss, out int srvBossMod, out int srvEntities, usage);
            return new ContextSnapshot("Server", srvBoss, srvBossMod, SampleEvent(), SampleSubworld(), srvEntities, -1);
        }

        string biome = "Forest";
        int activeModBiomeMod = -1;

        try
        {
            Player? player = Main.LocalPlayer;
            if (player is not null && player.active)
            {
                // Track held item & equipped armor/accessories (zero alloc).
                Item? held = player.HeldItem;
                if (held?.ModItem?.Mod is not null)
                    usage.RecordHeldItemTick(ModRoster.ResolveModId(held.ModItem.Mod.Name));

                Item[] armor = player.armor;
                int maxArmor = Math.Min(armor.Length, 10);
                for (int i = 0; i < maxArmor; i++)
                {
                    Item eq = armor[i];
                    if (eq?.ModItem?.Mod is not null)
                        usage.RecordEquippedTick(ModRoster.ResolveModId(eq.ModItem.Mod.Name));
                }

                // Sample ALL active modded biomes for engagement (keep first match for display label).
                if (_modBiomeFlagsField?.GetValue(player) is BitArray flags)
                {
                    for (int i = 0; i < _modBiomes.Length; i++)
                    {
                        var (bit, label, modId) = _modBiomes[i];
                        if ((uint)bit < (uint)flags.Length && flags[bit])
                        {
                            if (activeModBiomeMod < 0)
                            {
                                biome = label;
                                activeModBiomeMod = modId;
                            }
                            if (modId >= 0) usage.RecordBiomeTick(modId);
                        }
                    }
                }

                if (activeModBiomeMod < 0)
                {
                    bool matchedBiome = false;
                    for (int i = 0; i < _vanillaZones.Length; i++)
                    {
                        if (_vanillaZones[i].Getter(player))
                        {
                            biome = _vanillaZones[i].Name;
                            matchedBiome = true;
                            break;
                        }
                    }

                    if (!matchedBiome)
                    {
                        if (player.ZoneSkyHeight) biome = "Space";
                        else if (player.ZoneUnderworldHeight) biome = "Underworld";
                        else if (player.ZoneRockLayerHeight) biome = "Cavern";
                        else if (player.ZoneDirtLayerHeight) biome = "Underground";
                        else biome = "Forest";
                    }
                }
            }
        }
        catch { }

        SampleBossAndEntities(out string? bossName, out int bossModId, out int entityCount, usage);
        return new ContextSnapshot(biome, bossName, bossModId, SampleEvent(), SampleSubworld(), entityCount, activeModBiomeMod);
    }

    private void SampleBossAndEntities(out string? bossName, out int bossModId, out int entityCount, UsageTracker usage)
    {
        bossName = null;
        bossModId = -1;
        int npcCount = 0;
        int projCount = 0;
        int bossType = -1;

        try
        {
            NPC[] npcs = Main.npc;
            bool[] countsAsBoss = NPCID.Sets.ShouldBeCountedAsBoss;
            for (int i = 0; i < npcs.Length; i++)
            {
                NPC npc = npcs[i];
                if (!npc.active) continue;
                npcCount++;
                int head = npc.realLife >= 0 ? npc.realLife : i;
                if (head != i) continue;
                int type = npc.type;
                bool isBoss = npc.boss || (type >= 0 && type < countsAsBoss.Length && countsAsBoss[type]);
                if (isBoss && bossName is null)
                {
                    bossType = type;
                    bossName = Lang.GetNPCNameValue(type);
                    if (string.IsNullOrWhiteSpace(bossName)) bossName = $"Boss #{type}";
                    if (npc.ModNPC?.Mod is not null)
                        bossModId = ModRoster.ResolveModId(npc.ModNPC.Mod.Name);
                }
            }

            Projectile[] projs = Main.projectile;
            for (int i = 0; i < projs.Length; i++)
                if (projs[i].active) projCount++;
        }
        catch { }

        if (bossType >= 0 && bossType != _lastBossNpcType && bossModId >= 0)
            usage.RecordBossFought(bossModId);
        _lastBossNpcType = bossType;
        entityCount = npcCount + projCount;
    }

    private static string? SampleEvent()
    {
        try
        {
            if (DD2Event.Ongoing) return "Old One's Army";
            if (Main.invasionType > 0) return $"Invasion #{Main.invasionType}";
            if (Main.eclipse) return "Solar Eclipse";
            if (Main.bloodMoon) return "Blood Moon";
            if (Main.pumpkinMoon) return "Pumpkin Moon";
            if (Main.snowMoon) return "Frost Moon";
        }
        catch { }
        return null;
    }

    private string? SampleSubworld()
    {
        if (_swAnyActive is null || _swCurrent is null || _swFullName is null) return null;
        try
        {
            if (_swAnyActive.Invoke(null, null) is bool any && any)
            {
                object? cur = _swCurrent.GetValue(null);
                if (cur is not null && _swFullName.GetValue(cur) is string full && full.Length > 0)
                    return full;
            }
        }
        catch { }
        return null;
    }
}
