using System;
using System.Diagnostics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace ProfilerCalibrationMod;

/// <summary>
/// Dev-only ground-truth calibration mod (~120 lines) used by tools/headless-smoke.sh:
/// - Registers 500 dormant ModNPC types (proving 0 startup ILHooks & 0 active slots until spawned)
/// - Burns known CPU (2.0 ms/t in ModSystem + 0.8 ms/t in raw On_Main.DoUpdate) + 64 KB/t allocs
/// - Exercises Mod.Call every 10 ticks
/// </summary>
public sealed class ProfilerCalibrationMod : Mod
{
    public static int DormantNpc42Type { get; private set; } = -1;

    public override void Load()
    {
        for (int i = 0; i < 500; i++)
            AddContent(new DormantBossNpc($"DormantBoss_{i}"));

        On_Main.DoUpdate += OnMainDoUpdate;
        On_Netplay.UpdateConnectedClients += KeepServerClientsActive;
    }

    public override void Unload()
    {
        On_Main.DoUpdate -= OnMainDoUpdate;
        On_Netplay.UpdateConnectedClients -= KeepServerClientsActive;
        DormantNpc42Type = -1;
    }

    private static void KeepServerClientsActive(On_Netplay.orig_UpdateConnectedClients orig)
    {
        orig();
        if (Main.dedServ)
            Netplay.HasClients = true;
    }

    public override void PostSetupContent()
    {
        if (TryFind<ModNPC>("DormantBoss_42", out ModNPC? npc))
            DormantNpc42Type = npc.Type;
    }

    public override object Call(params object[] args)
    {
        BusyWaitMs(0.15);
        return args.Length;
    }

    private static void OnMainDoUpdate(On_Main.orig_DoUpdate orig, Main self, ref Microsoft.Xna.Framework.GameTime gameTime)
    {
        if (!Main.gameMenu)
            BusyWaitMs(0.8);
        orig(self, ref gameTime);
    }

    internal static void BusyWaitMs(double ms)
    {
        long target = Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000.0);
        while (Stopwatch.GetTimestamp() < target) { }
    }
}

public sealed class DormantBossNpc : ModNPC
{
    private readonly string _internalName;
    public DormantBossNpc(string name) => _internalName = name;
    public override string Name => _internalName;
    public override string Texture => "Terraria/Images/NPC_1";
    protected override bool CloneNewInstances => true;

    public override void SetDefaults()
    {
        NPC.width = 24;
        NPC.height = 24;
        NPC.lifeMax = 500;
        NPC.noGravity = true;
    }

    public override void AI()
    {
        ProfilerCalibrationMod.BusyWaitMs(1.2);
    }
}

public sealed class CalibrationSystem : ModSystem
{
    private int _ticks;
    private byte[]? _churnSink;

    public override void PostUpdateEverything()
    {
        _ticks++;
        ProfilerCalibrationMod.BusyWaitMs(2.0);
        _churnSink = new byte[65536]; // 64 KB/tick managed churn
        _churnSink[0] = (byte)_ticks;

        if (_ticks % 10 == 0)
            Mod.Call("ping", _ticks);

        if (_ticks == 180 && ProfilerCalibrationMod.DormantNpc42Type > 0)
        {
            NPC.NewNPC(new EntitySource_WorldEvent(), Main.spawnTileX * 16, (Main.spawnTileY - 5) * 16, ProfilerCalibrationMod.DormantNpc42Type);
        }
    }
}
