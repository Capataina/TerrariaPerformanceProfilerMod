using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PerformanceProfiler.Profiling;
using PerformanceProfiler.Storage;
using PerformanceProfiler.Web;
using Terraria;
using Terraria.ModLoader;

namespace PerformanceProfiler;

/// <summary>
/// Entry point for Performance Profiler v1.0.
/// Starts the loopback dashboard server, loads the embedded single-file frontend via Mod.GetFileBytes,
/// registers the F9 keybind, and tears everything down cleanly on Mod.Unload (zero reload leaks).
/// </summary>
public sealed class PerformanceProfiler : Mod
{
    public static PerformanceProfiler? Instance { get; private set; }
    public static ModKeybind? OpenDashboardKeybind { get; private set; }
    public static SessionStore? Store { get; private set; }
    public static DashboardServer? Server { get; private set; }

    public override void Load()
    {
        Instance = this;
        OpenDashboardKeybind = KeybindLoader.RegisterKeybind(this, "OpenDashboard", "F9");

        string saveRoot = Path.Combine(Main.SavePath, "PerformanceProfiler");
        Store = new SessionStore(saveRoot);

        // Guarantee exact Update vs Draw phase attribution regardless of mod load order.
        On_Main.DoDraw += TrackDrawPhase;
        // Begin watching On.* detours registered by mods loading after us.
        VanillaDetourHooks.BeginWatching(this);

        byte[] htmlBytes = LoadDashboardHtml();
        var router = new ApiRouter(htmlBytes, () => Store, () => ProfilerSystem.Instance);
        Server = new DashboardServer(router.Dispatch);

        int port = 27277;
        try { port = ModContent.GetInstance<ProfilerConfig>()?.DashboardPort ?? 27277; } catch { }

        if (Server.Start(port))
            Logger.Info($"[PerformanceProfiler] Dashboard listening at {Server.Url}");
        else
            Logger.Warn($"[PerformanceProfiler] Could not bind dashboard port in range {port}-{port + 10}");
    }

    public override void Unload()
    {
        On_Main.DoDraw -= TrackDrawPhase;
        ProbeStack.Enabled = false;
        LoaderHookInstaller.Uninstall();
        VanillaDetourHooks.Uninstall();
        ModRoster.Clear();

        try { Server?.Dispose(); } catch { }
        Server = null;
        Store = null;
        OpenDashboardKeybind = null;
        Instance = null;
    }

    private static void TrackDrawPhase(On_Main.orig_DoDraw orig, Main self, Microsoft.Xna.Framework.GameTime gameTime)
    {
        Data.PerModAttribution.CurrentPhaseIsUpdate = false;
        try
        {
            orig(self, gameTime);
        }
        finally
        {
            Data.PerModAttribution.CurrentPhaseIsUpdate = true;
        }
    }

    private byte[] LoadDashboardHtml()
    {
        try
        {
            if (FileExists("Web/dist/index.html"))
                return GetFileBytes("Web/dist/index.html");
        }
        catch (Exception ex)
        {
            Logger.Warn($"[PerformanceProfiler] Failed to read Web/dist/index.html: {ex.Message}");
        }

        const string fallback =
            "<!doctype html><html><body style=\"background:#0c0a09;color:#fafaf9;font-family:system-ui;padding:32px\">" +
            "<h2>Performance Profiler</h2><p>Dashboard frontend bundle (<code>Web/dist/index.html</code>) was not packed in this build. Run <code>just ui-build</code> and rebuild the mod.</p></body></html>";
        return Encoding.UTF8.GetBytes(fallback);
    }

    public static void OpenDashboardInBrowser()
    {
        string url = Server?.Url ?? string.Empty;
        if (string.IsNullOrEmpty(url)) return;

        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                Process.Start(new ProcessStartInfo("open", url) { UseShellExecute = false });
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                Process.Start(new ProcessStartInfo("xdg-open", url) { UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Instance?.Logger.Warn($"[PerformanceProfiler] Could not open browser ({url}): {ex.Message}");
        }
    }
}
