using System;
using System.Globalization;
using System.Net;
using System.Text;

namespace PerformanceProfiler.Storage;

/// <summary>
/// Generates a zero-dependency, self-contained single-file HTML report directly from any
/// <see cref="SessionDocument"/> using the same shadcn stone + semantic colour language.
/// </summary>
public static class HtmlReportWriter
{
    public static string Render(SessionDocument doc)
    {
        var sb = new StringBuilder(16384);
        string title = $"Performance Profiler · {Enc(doc.WorldName)} ({doc.StartedUtc:yyyy-MM-dd HH:mm} UTC)";
        string duration = FormatDuration(doc.DurationSeconds);

        sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>{title}</title>");
        sb.Append("<style>");
        sb.Append(":root{--bg:#0c0a09;--card:#1c1917;--border:#292524;--fg:#fafaf9;--muted:#a8a29e;--green:#10b981;--blue:#3b82f6;--purple:#a855f7;--amber:#f59e0b;--orange:#f97316;--red:#ef4444}");
        sb.Append("*{box-sizing:border-box}body{margin:0;padding:28px;background:var(--bg);color:var(--fg);font:14px/1.5 ui-sans-serif,system-ui,-apple-system,sans-serif}");
        sb.Append(".wrap{max-width:1100px;margin:0 auto}h1{margin:0 0 4px;font-size:20px;font-weight:600}h2{margin:24px 0 10px;font-size:13px;text-transform:uppercase;letter-spacing:.06em;color:var(--muted)}");
        sb.Append(".meta{color:var(--muted);font-size:13px;margin-bottom:20px}.grid{display:grid;grid-template-columns:repeat(4,1fr);gap:12px}");
        sb.Append(".card{background:var(--card);border:1px solid var(--border);border-radius:10px;padding:14px}.kpi{font-size:24px;font-weight:600;font-variant-numeric:tabular-nums}");
        sb.Append(".sub{font-size:12px;color:var(--muted);margin-top:2px}table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--border);border-radius:10px;overflow:hidden}");
        sb.Append("th,td{padding:9px 12px;text-align:left;border-bottom:1px solid var(--border);font-variant-numeric:tabular-nums}th{font-size:11px;text-transform:uppercase;letter-spacing:.05em;color:var(--muted)}");
        sb.Append("td.num,th.num{text-align:right}.pill{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:600}");
        sb.Append(".red{background:#450a0a;color:#fca5a5}.orange{background:#431407;color:#fdba74}.amber{background:#451a03;color:#fcd34d}.green{background:#022c22;color:#6ee7b7}.muted{background:#292524;color:#d6d3d1}");
        sb.Append(".bar{height:8px;border-radius:4px;background:#292524;overflow:hidden;display:flex;min-width:90px}.bar-u{background:var(--blue)}.bar-d{background:var(--purple)}");
        sb.Append(".finding{background:var(--card);border:1px solid var(--border);border-left:3px solid var(--muted);border-radius:8px;padding:12px 14px;margin-bottom:8px}");
        sb.Append(".finding.red{border-left-color:var(--red)}.finding.orange{border-left-color:var(--orange)}.finding.amber{border-left-color:var(--amber)}");
        sb.Append("footer{margin-top:32px;padding-top:16px;border-top:1px solid var(--border);color:var(--muted);font-size:12px;display:flex;justify-content:space-between}");
        sb.Append("</style></head><body><div class=\"wrap\">");

        sb.Append($"<h1>Performance Profiler · {Enc(doc.WorldName)}</h1>");
        sb.Append($"<div class=\"meta\">{doc.StartedUtc:yyyy-MM-dd HH:mm} UTC · {duration} · {doc.ModCount} mods · {(doc.CleanExit ? "Clean exit" : "Snapshot / Unclean exit")} · Session {Enc(doc.SessionId)}</div>");

        // KPI strip
        sb.Append("<div class=\"grid\">");
        AppendKpi(sb, $"{F1(doc.Summary.MedianFps)} / {F1(doc.Summary.RenderFps)} FPS", "Median update / render FPS");
        AppendKpi(sb, $"{F2(doc.Summary.AvgFrameMs)} ms", $"Update {F2(doc.Summary.UpdateMs)} · Draw {F2(doc.Summary.DrawMs)}");
        AppendKpi(sb, $"{doc.Summary.StallCount} stalls", $"{doc.Summary.GcStallCount} GC · {doc.Summary.FreezeStallCount} Freeze · {doc.Summary.SpikeCount} spikes");
        AppendKpi(sb, $"{F0(doc.Summary.WorkingSetMb)} MB", $"Heap slope {F1(doc.Summary.RamSlopeMbPerHr)} MB/hr · Self {F2(doc.Summary.ProfilerSelfMs)} ms");
        sb.Append("</div>");

        // Insights
        if (doc.Insights.Count > 0)
        {
            sb.Append("<h2>Actionable Findings</h2>");
            foreach (InsightDto ins in doc.Insights)
            {
                string sev = ins.Severity is "red" or "orange" or "amber" ? ins.Severity : "muted";
                sb.Append($"<div class=\"finding {sev}\"><strong>{Enc(ins.Headline)}</strong><div class=\"sub\">{Enc(ins.Summary)}</div></div>");
            }
        }

        // Per-mod breakdown
        sb.Append("<h2>Per-Mod Breakdown (Top 30)</h2><table><thead><tr><th>Mod</th><th>CPU (Update / Draw)</th><th class=\"num\">Avg ms</th><th class=\"num\">Allocs/s</th><th class=\"num\">RAM</th><th class=\"num\">Interactions</th><th>Status</th></tr></thead><tbody>");
        double maxMs = 0.01;
        foreach (ModSessionDto m in doc.Mods)
            if (m.AvgMs > maxMs) maxMs = m.AvgMs;

        int shown = 0;
        foreach (ModSessionDto m in doc.Mods)
        {
            if (shown++ >= 30) break;
            double upPct = Math.Min(100, (m.UpdateMs / maxMs) * 100);
            double drPct = Math.Min(100 - upPct, (m.DrawMs / maxMs) * 100);
            string tagClass = m.StatusTag switch
            {
                "Drop?" => "red",
                "Heavy" => "orange",
                "GC" => "amber",
                "Active" => "green",
                _ => "muted"
            };
            sb.Append($"<tr><td><strong>{Enc(m.Name)}</strong> <span class=\"sub\">v{Enc(m.Version)}</span></td>");
            sb.Append($"<td><div class=\"bar\"><div class=\"bar-u\" style=\"width:{F1(upPct)}%\"></div><div class=\"bar-d\" style=\"width:{F1(drPct)}%\"></div></div></td>");
            sb.Append($"<td class=\"num\">{F2(m.AvgMs)} ms</td>");
            sb.Append($"<td class=\"num\">{F1(m.AllocKbPerSec)} KB/s</td>");
            sb.Append($"<td class=\"num\">{F1(m.RamMb)} MB</td>");
            sb.Append($"<td class=\"num\">{m.Usage.TotalInteractions:N0}</td>");
            sb.Append($"<td><span class=\"pill {tagClass}\">{Enc(m.StatusTag)}</span></td></tr>");
        }
        sb.Append("</tbody></table>");

        // Stalls
        if (doc.Stalls.Count > 0)
        {
            sb.Append("<h2>Worst Stalls</h2><table><thead><tr><th>Time</th><th>Cause</th><th class=\"num\">Duration</th><th>Context</th><th>Top Culprit</th></tr></thead><tbody>");
            int sCount = 0;
            foreach (StallDto st in doc.Stalls)
            {
                if (sCount++ >= 15) break;
                string culprit = st.Culprits.Count > 0 ? $"{st.Culprits[0].ModName} ({F1(st.Culprits[0].Ms)} ms / {F0(st.Culprits[0].AllocKb)} KB)" : "—";
                sb.Append($"<tr><td>{FormatDuration(st.SecondOffset)}</td><td>{Enc(st.Cause)}</td><td class=\"num\">{F0(st.DurationMs)} ms</td><td>{Enc(st.Context)}</td><td>{Enc(culprit)}</td></tr>");
            }
            sb.Append("</tbody></table>");
        }

        // Minute timeline ribbon (SVG)
        if (doc.TimelineMinutes.Count > 1)
        {
            sb.Append("<h2>Session FPS Timeline</h2><div class=\"card\">");
            sb.Append(RenderTimelineSvg(doc));
            sb.Append("</div>");
        }

        sb.Append("<footer><span>Measured with Performance Profiler for tModLoader</span><span>https://capataina.dev/performance-profiler</span></footer>");
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private static string RenderTimelineSvg(SessionDocument doc)
    {
        const int w = 1000;
        const int h = 110;
        int n = doc.TimelineMinutes.Count;
        var pts = new StringBuilder();
        var pins = new StringBuilder();

        for (int i = 0; i < n; i++)
        {
            TimelineMinuteDto m = doc.TimelineMinutes[i];
            double x = n == 1 ? w / 2.0 : (i / (double)(n - 1)) * w;
            double fpsClamped = Math.Clamp(m.Fps, 0, 65);
            double y = h - 10 - (fpsClamped / 65.0) * (h - 20);
            pts.Append(i == 0 ? "M" : "L").Append(F1(x)).Append(',').Append(F1(y)).Append(' ');
            if (m.Stalls > 0)
                pins.Append($"<circle cx=\"{F1(x)}\" cy=\"{F1(y)}\" r=\"4\" fill=\"#ef4444\" />");
        }

        return $"<svg viewBox=\"0 0 {w} {h}\" style=\"width:100%;height:110px;display:block\">" +
               $"<line x1=\"0\" y1=\"18\" x2=\"{w}\" y2=\"18\" stroke=\"#292524\" stroke-dasharray=\"4 4\" />" +
               $"<path d=\"{pts}\" fill=\"none\" stroke=\"#10b981\" stroke-width=\"2\" />{pins}</svg>";
    }

    private static void AppendKpi(StringBuilder sb, string value, string sub) =>
        sb.Append($"<div class=\"card\"><div class=\"kpi\">{value}</div><div class=\"sub\">{sub}</div></div>");

    private static string Enc(string s) => WebUtility.HtmlEncode(s ?? string.Empty);
    private static string F0(double v) => v.ToString("0", CultureInfo.InvariantCulture);
    private static string F1(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
    private static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private static string FormatDuration(int seconds)
    {
        if (seconds < 60) return $"{seconds}s";
        if (seconds < 3600) return $"{seconds / 60}m {seconds % 60:00}s";
        return $"{seconds / 3600}h {(seconds % 3600) / 60:00}m";
    }
}
