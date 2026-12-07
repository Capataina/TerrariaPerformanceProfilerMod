using System.ComponentModel;
using Newtonsoft.Json;
using Terraria.ModLoader.Config;

namespace PerformanceProfiler;

/// <summary>
/// Enable-and-forget configuration: 4 utility controls only (zero performance presets or tuning sliders).
/// </summary>
public sealed class ProfilerConfig : ModConfig
{
    public override ConfigScope Mode => ConfigScope.ClientSide;

    [JsonIgnore]
    [ShowDespiteJsonIgnore]
    [CustomModConfigItem(typeof(OpenDashboardButtonElement))]
    public bool OpenDashboard { get; set; }

    [DefaultValue(true)]
    public bool ShowJoinMessage { get; set; } = true;

    [DefaultValue(false)]
    public bool AutoExportHtml { get; set; }

    [DefaultValue(27277)]
    [Range(1024, 65535)]
    [ReloadRequired]
    public int DashboardPort { get; set; } = 27277;
}
