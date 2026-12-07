using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PerformanceProfiler.Storage;

/// <summary>
/// Atomic flat-JSON session persistence (zero LiteDB, zero backup rings, zero redo journals).
/// Writes sessions/&lt;id&gt;.json via .tmp + atomic File.Move every 60s and on clean world exit,
/// auto-pruning past MaxSessions (50 files ~= 2.5 MB cap forever).
/// </summary>
public sealed class SessionStore
{
    public const int DefaultMaxSessions = 50;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private readonly string _rootDir;
    private readonly string _sessionsDir;
    private readonly string _reportsDir;
    private readonly int _maxSessions;
    private readonly object _ioLock = new();
    private readonly HashSet<string> _finalizedSessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _lastWrittenUtc = new(StringComparer.Ordinal);

    public string RootDir => _rootDir;
    public string SessionsDir => _sessionsDir;
    public string ReportsDir => _reportsDir;

    public SessionStore(string rootDir, int maxSessions = DefaultMaxSessions)
    {
        _rootDir = rootDir;
        _sessionsDir = Path.Combine(rootDir, "sessions");
        _reportsDir = Path.Combine(rootDir, "reports");
        _maxSessions = Math.Max(5, maxSessions);
        Directory.CreateDirectory(_sessionsDir);
        Directory.CreateDirectory(_reportsDir);
    }

    public static string GenerateSessionId(DateTime utcNow)
    {
        string shortGuid = Guid.NewGuid().ToString("N").Substring(0, 8);
        return $"{utcNow:yyyyMMdd-HHmmss}-{shortGuid}";
    }

    /// <summary>
    /// Atomically persists <paramref name="doc"/> via write-to-.tmp then File.Move(overwrite: true).
    /// Concurrent readers never observe partial or corrupt JSON.
    /// </summary>
    public string SaveAtomic(SessionDocument doc)
    {
        string safeId = SanitizeId(doc.SessionId);
        string finalPath = Path.Combine(_sessionsDir, safeId + ".json");
        string tmpPath = finalPath + ".tmp";

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(doc, JsonOptions);

        lock (_ioLock)
        {
            // Never let a stale async checkpoint overwrite a finalised CleanExit=true session or a newer snapshot.
            if (_finalizedSessions.Contains(safeId) && !doc.CleanExit)
                return finalPath;
            if (_lastWrittenUtc.TryGetValue(safeId, out DateTime prevUtc) && doc.UpdatedUtc < prevUtc && !doc.CleanExit)
                return finalPath;

            Directory.CreateDirectory(_sessionsDir);
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, FileOptions.WriteThrough))
            {
                fs.Write(payload, 0, payload.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmpPath, finalPath, overwrite: true);
            _lastWrittenUtc[safeId] = doc.UpdatedUtc;
            if (doc.CleanExit)
                _finalizedSessions.Add(safeId);
            PruneOldSessionsLocked(keepId: safeId);
        }

        return finalPath;
    }

    public SessionDocument? LoadById(string sessionId)
    {
        string safeId = SanitizeId(sessionId);
        string path = Path.Combine(_sessionsDir, safeId + ".json");
        if (!File.Exists(path)) return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            return JsonSerializer.Deserialize<SessionDocument>(bytes, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public List<SessionDocument> LoadAllRecent(int limit = DefaultMaxSessions)
    {
        var results = new List<SessionDocument>();
        if (!Directory.Exists(_sessionsDir)) return results;

        string[] files = Directory.GetFiles(_sessionsDir, "*.json");
        Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));

        int cap = Math.Min(limit, files.Length);
        for (int i = 0; i < cap; i++)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(files[i]);
                SessionDocument? doc = JsonSerializer.Deserialize<SessionDocument>(bytes, JsonOptions);
                if (doc is not null)
                    results.Add(doc);
            }
            catch
            {
                // Skip unreadable/corrupt files gracefully without crashing startup.
            }
        }
        return results;
    }

    public (List<SessionListItemDto> Items, long TotalBytes) ListSummaries(SessionDocument? liveDoc)
    {
        var items = new List<SessionListItemDto>();
        long totalBytes = 0;

        if (liveDoc is not null)
        {
            items.Add(new SessionListItemDto(
                liveDoc.SessionId, liveDoc.StartedUtc, liveDoc.DurationSeconds,
                liveDoc.WorldName, liveDoc.ModCount, liveDoc.Summary.MedianFps,
                liveDoc.Summary.AvgFrameMs, liveDoc.Summary.StallCount,
                CleanExit: false, IsLive: true, FileBytes: 0));
        }

        if (Directory.Exists(_sessionsDir))
        {
            var files = Directory.GetFiles(_sessionsDir, "*.json")
                .Select(f => new FileInfo(f))
                .OrderByDescending(fi => fi.Name, StringComparer.Ordinal)
                .ToArray();

            foreach (FileInfo fi in files)
            {
                totalBytes += fi.Length;
                string id = Path.GetFileNameWithoutExtension(fi.Name);
                if (liveDoc is not null && string.Equals(id, liveDoc.SessionId, StringComparison.Ordinal))
                    continue;

                try
                {
                    SessionDocument? doc = JsonSerializer.Deserialize<SessionDocument>(File.ReadAllBytes(fi.FullName), JsonOptions);
                    if (doc is null) continue;
                    items.Add(new SessionListItemDto(
                        doc.SessionId, doc.StartedUtc, doc.DurationSeconds,
                        doc.WorldName, doc.ModCount, doc.Summary.MedianFps,
                        doc.Summary.AvgFrameMs, doc.Summary.StallCount,
                        doc.CleanExit, IsLive: false, FileBytes: fi.Length));
                }
                catch { }
            }
        }

        return (items, totalBytes);
    }

    public string SaveHtmlReport(SessionDocument doc, string htmlContent)
    {
        string safeId = SanitizeId(doc.SessionId);
        string path = Path.Combine(_reportsDir, $"report-{safeId}.html");
        lock (_ioLock)
        {
            Directory.CreateDirectory(_reportsDir);
            File.WriteAllText(path, htmlContent);
        }
        return path;
    }

    public void DeleteAllSessions()
    {
        lock (_ioLock)
        {
            if (!Directory.Exists(_sessionsDir)) return;
            foreach (string f in Directory.GetFiles(_sessionsDir, "*.json*"))
            {
                try { File.Delete(f); } catch { }
            }
        }
    }

    private void PruneOldSessionsLocked(string keepId)
    {
        string[] files = Directory.GetFiles(_sessionsDir, "*.json");
        if (files.Length <= _maxSessions) return;

        Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));
        int toDelete = files.Length - _maxSessions;
        for (int i = 0; i < files.Length && toDelete > 0; i++)
        {
            string name = Path.GetFileNameWithoutExtension(files[i]);
            if (string.Equals(name, keepId, StringComparison.Ordinal))
                continue;
            try { File.Delete(files[i]); toDelete--; } catch { }
        }
    }

    private static string SanitizeId(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "unknown";
        var chars = new char[id.Length];
        int len = 0;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                chars[len++] = c;
        }
        return len == 0 ? "unknown" : new string(chars, 0, len);
    }
}
