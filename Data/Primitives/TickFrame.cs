namespace PerformanceProfiler.Data.Primitives;

public readonly record struct TickFrame(
    long TickIndex,
    double RealFrameMs,
    double UpdateMs,
    double DrawMs,
    double AttributedModMs,
    double UnattributedMs,
    long AllocBytes,
    int Gen0Delta,
    int Gen1Delta,
    int Gen2Delta,
    bool IsSpike,
    bool IsStall,
    bool IsPausedOrSuspended);

public enum StallCause
{
    None = 0,
    LongFrame = 1,
    MainThreadFreeze = 2,
    MinorGc = 3,
    MajorGc = 4,
    ProcessSuspended = 5
}

public enum HookCategory : byte
{
    Systems = 0,
    Players = 1,
    Npcs = 2,
    Projectiles = 3,
    Items = 4,
    World = 5,
    Buffs = 6,
    VanillaDetours = 7,
    CrossModCall = 8
}

public enum ModArchetype : byte
{
    Content = 0,
    Utility = 1
}
