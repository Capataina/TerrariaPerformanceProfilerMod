using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using PerformanceProfiler.Data.Primitives;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace PerformanceProfiler.Profiling;

public sealed record ModContentInventory(
    int Items,
    int Npcs,
    int Bosses,
    int Biomes,
    int Tiles,
    int Buffs,
    int Projectiles,
    int Mounts,
    int Accessories)
{
    public int Total => Items + Npcs + Bosses + Biomes + Tiles + Buffs + Projectiles + Mounts + Accessories;
}

public sealed record ProfiledModInfo(
    int ModId,
    string Name,
    string DisplayName,
    string Version,
    ModArchetype Archetype,
    bool IsSelf,
    ModContentInventory Inventory,
    string[] DependsOn,
    string[] RequiredBy);

/// <summary>
/// Discovers loaded tModLoader mods at PostSetupContent, builds the fast Assembly -> modId lookup,
/// inventories registered content, classifies Content vs Utility (QoL guard S11), and computes
/// version-independent & version-aware modlist fingerprints.
/// </summary>
public static class ModRoster
{
    private static ProfiledModInfo[] _mods = Array.Empty<ProfiledModInfo>();
    private static readonly Dictionary<Assembly, int> AssemblyToMod = new();
    private static readonly Dictionary<string, int> NameToMod = new(StringComparer.Ordinal);

    public static ProfiledModInfo[] Mods => _mods;
    public static int Count => _mods.Length;
    public static int SelfModId { get; private set; } = -1;
    public static string ModlistHash { get; private set; } = string.Empty;
    public static string ModlistVersionHash { get; private set; } = string.Empty;

    public static void Discover(Mod selfMod)
    {
        AssemblyToMod.Clear();
        NameToMod.Clear();
        SelfModId = -1;

        var discovered = new List<(Mod Mod, int Id)>();
        foreach (Mod mod in ModLoader.Mods)
        {
            if (mod is null || string.Equals(mod.Name, "ModLoader", StringComparison.Ordinal))
                continue;
            int id = discovered.Count;
            discovered.Add((mod, id));
            NameToMod[mod.Name] = id;
            if (mod.Code is not null)
                AssemblyToMod[mod.Code] = id;
            if (ReferenceEquals(mod, selfMod))
                SelfModId = id;
        }

        var inventories = ScanContentInventories(discovered.Count);
        var (dependsOnMap, requiredByMap) = ScanDependencies(discovered);

        var infos = new ProfiledModInfo[discovered.Count];
        for (int i = 0; i < discovered.Count; i++)
        {
            Mod mod = discovered[i].Mod;
            ModContentInventory inv = inventories[i];
            bool isSelf = i == SelfModId;
            // QoL / Utility guard (S11): mods registering 0 content entries (RecipeBrowser, Nitrate,
            // OmniSwing, libraries) are classified Utility so they are never false-flagged as "Unused".
            ModArchetype archetype = inv.Total == 0 ? ModArchetype.Utility : ModArchetype.Content;
            infos[i] = new ProfiledModInfo(
                ModId: i,
                Name: mod.Name,
                DisplayName: string.IsNullOrWhiteSpace(mod.DisplayName) ? mod.Name : mod.DisplayName,
                Version: mod.Version?.ToString() ?? "0.0.0",
                Archetype: archetype,
                IsSelf: isSelf,
                Inventory: inv,
                DependsOn: dependsOnMap[i],
                RequiredBy: requiredByMap[i]);
        }

        _mods = infos;
        (ModlistHash, ModlistVersionHash) = ComputeFingerprints(infos);
    }

    public static int ResolveModId(Assembly? asm)
    {
        if (asm is null) return -1;
        return AssemblyToMod.TryGetValue(asm, out int id) ? id : -1;
    }

    public static int ResolveModId(string? modName)
    {
        if (string.IsNullOrEmpty(modName)) return -1;
        return NameToMod.TryGetValue(modName, out int id) ? id : -1;
    }

    public static void Clear()
    {
        _mods = Array.Empty<ProfiledModInfo>();
        AssemblyToMod.Clear();
        NameToMod.Clear();
        SelfModId = -1;
        ModlistHash = string.Empty;
        ModlistVersionHash = string.Empty;
    }

    private static ModContentInventory[] ScanContentInventories(int modCount)
    {
        int[] items = new int[modCount];
        int[] npcs = new int[modCount];
        int[] bosses = new int[modCount];
        int[] biomes = new int[modCount];
        int[] tiles = new int[modCount];
        int[] buffs = new int[modCount];
        int[] projs = new int[modCount];
        int[] mounts = new int[modCount];
        int[] accs = new int[modCount];

        try
        {
            for (int t = ItemID.Count; t < ItemLoader.ItemCount; t++)
            {
                ModItem? mi = ItemLoader.GetItem(t);
                if (mi?.Mod is null || !NameToMod.TryGetValue(mi.Mod.Name, out int id)) continue;
                items[id]++;
                if (mi.Item is not null && mi.Item.accessory) accs[id]++;
            }

            bool[] countsAsBoss = NPCID.Sets.ShouldBeCountedAsBoss;
            for (int t = NPCID.Count; t < NPCLoader.NPCCount; t++)
            {
                ModNPC? mn = NPCLoader.GetNPC(t);
                if (mn?.Mod is null || !NameToMod.TryGetValue(mn.Mod.Name, out int id)) continue;
                npcs[id]++;
                bool isBoss = (mn.NPC is not null && mn.NPC.boss) ||
                              (t >= 0 && t < countsAsBoss.Length && countsAsBoss[t]);
                if (isBoss) bosses[id]++;
            }

            for (int t = ProjectileID.Count; t < ProjectileLoader.ProjectileCount; t++)
            {
                ModProjectile? mp = ProjectileLoader.GetProjectile(t);
                if (mp?.Mod is not null && NameToMod.TryGetValue(mp.Mod.Name, out int id)) projs[id]++;
            }

            for (int t = TileID.Count; t < TileLoader.TileCount; t++)
            {
                ModTile? mt = TileLoader.GetTile(t);
                if (mt?.Mod is not null && NameToMod.TryGetValue(mt.Mod.Name, out int id)) tiles[id]++;
            }

            for (int t = BuffID.Count; t < BuffLoader.BuffCount; t++)
            {
                ModBuff? mb = BuffLoader.GetBuff(t);
                if (mb?.Mod is not null && NameToMod.TryGetValue(mb.Mod.Name, out int id)) buffs[id]++;
            }

            for (int t = MountID.Count; t < MountLoader.MountCount; t++)
            {
                ModMount? mm = MountLoader.GetMount(t);
                if (mm?.Mod is not null && NameToMod.TryGetValue(mm.Mod.Name, out int id)) mounts[id]++;
            }

            foreach (ModBiome mb in ModContent.GetContent<ModBiome>())
            {
                if (mb?.Mod is not null && NameToMod.TryGetValue(mb.Mod.Name, out int id)) biomes[id]++;
            }
        }
        catch
        {
            // Partial inventory is safe; never fail mod load on reflection/content scan.
        }

        var result = new ModContentInventory[modCount];
        for (int i = 0; i < modCount; i++)
        {
            result[i] = new ModContentInventory(
                items[i], npcs[i], bosses[i], biomes[i], tiles[i], buffs[i], projs[i], mounts[i], accs[i]);
        }
        return result;
    }

    private static (string[][] DependsOn, string[][] RequiredBy) ScanDependencies(List<(Mod Mod, int Id)> discovered)
    {
        int n = discovered.Count;
        var deps = new HashSet<string>[n];
        var reqBy = new HashSet<string>[n];
        for (int i = 0; i < n; i++)
        {
            deps[i] = new HashSet<string>(StringComparer.Ordinal);
            reqBy[i] = new HashSet<string>(StringComparer.Ordinal);
        }

        // Reflection helpers for BuildProperties.ReadModFile(mod.File) -> RefNames(includeWeak: false)
        PropertyInfo? fileProp = typeof(Mod).GetProperty("File", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Type? bpType = typeof(Mod).Assembly.GetType("Terraria.ModLoader.Core.BuildProperties");
        MethodInfo? readModFile = bpType?.GetMethod("ReadModFile", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo? refNamesMethod = bpType?.GetMethod("RefNames", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        for (int i = 0; i < n; i++)
        {
            Mod mod = discovered[i].Mod;
            // 1. Standard .NET assembly references (zero reflection, catches every strong code dependency like ImproveGame -> SilkyUIFramework).
            try
            {
                AssemblyName[]? asmRefs = mod.Code?.GetReferencedAssemblies();
                if (asmRefs is not null)
                {
                    foreach (AssemblyName r in asmRefs)
                    {
                        if (r.Name is not null && !string.Equals(r.Name, mod.Name, StringComparison.Ordinal) && NameToMod.ContainsKey(r.Name))
                            deps[i].Add(r.Name);
                    }
                }
            }
            catch { }

            // 2. tModLoader BuildProperties strong references (catches content-only deps like CalamityModMusic -> CalamityMod).
            try
            {
                object? modFile = fileProp?.GetValue(mod);
                if (modFile is not null && readModFile is not null && refNamesMethod is not null)
                {
                    object? bp = readModFile.Invoke(null, new[] { modFile });
                    if (bp is not null && refNamesMethod.Invoke(bp, new object[] { false }) is IEnumerable<string> refs)
                    {
                        foreach (string r in refs)
                        {
                            if (!string.IsNullOrEmpty(r) && !string.Equals(r, mod.Name, StringComparison.Ordinal) && NameToMod.ContainsKey(r))
                                deps[i].Add(r);
                        }
                    }
                }
            }
            catch { }

            foreach (string target in deps[i])
            {
                if (NameToMod.TryGetValue(target, out int targetId))
                    reqBy[targetId].Add(mod.Name);
            }
        }

        var dependsOnArr = new string[n][];
        var requiredByArr = new string[n][];
        for (int i = 0; i < n; i++)
        {
            dependsOnArr[i] = deps[i].Count == 0 ? Array.Empty<string>() : SortSet(deps[i]);
            requiredByArr[i] = reqBy[i].Count == 0 ? Array.Empty<string>() : SortSet(reqBy[i]);
        }
        return (dependsOnArr, requiredByArr);
    }

    private static string[] SortSet(HashSet<string> set)
    {
        var arr = new string[set.Count];
        set.CopyTo(arr);
        Array.Sort(arr, StringComparer.Ordinal);
        return arr;
    }

    public static (string NameHash, string VersionHash) ComputeFingerprints(IReadOnlyList<ProfiledModInfo> mods)
    {
        var names = new List<string>(mods.Count);
        var nameVersions = new List<string>(mods.Count);
        for (int i = 0; i < mods.Count; i++)
        {
            if (mods[i].IsSelf) continue;
            names.Add(mods[i].Name);
            nameVersions.Add($"{mods[i].Name}@{mods[i].Version}");
        }
        names.Sort(StringComparer.Ordinal);
        nameVersions.Sort(StringComparer.Ordinal);

        return (Sha256Short(string.Join("|", names)), Sha256Short(string.Join("|", nameVersions)));
    }

    private static string Sha256Short(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }
}
