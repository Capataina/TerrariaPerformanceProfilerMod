using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PerformanceProfiler.Web;

/// <summary>
/// Minimal loopback-only HTTP server (127.0.0.1:port..port+10) serving the single-file
/// embedded dashboard (Web/dist/index.html) and 10+1 JSON REST routes with zero external deps.
/// </summary>
public sealed class DashboardServer : IDisposable
{
    private readonly Func<string, string, (int Status, string ContentType, byte[] Body)> _router;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;

    public int BoundPort { get; private set; }
    public string Url => BoundPort > 0 ? $"http://127.0.0.1:{BoundPort}" : string.Empty;

    public DashboardServer(Func<string, string, (int Status, string ContentType, byte[] Body)> router)
    {
        _router = router;
    }

    public bool Start(int preferredPort)
    {
        int startPort = Math.Clamp(preferredPort, 1024, 65500);
        for (int port = startPort; port <= startPort + 10; port++)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                _listener = listener;
                BoundPort = port;
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
                return true;
            }
            catch (SocketException)
            {
                // Try next port in range.
            }
        }
        return false;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 2000;
                client.SendTimeout = 5000;
                using NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);

                string? requestLine = await reader.ReadLineAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                // Read headers to inspect Origin for strict loopback CORS.
                string? origin = null;
                while (true)
                {
                    string? line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (string.IsNullOrEmpty(line)) break;
                    if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase))
                        origin = line.Substring(7).Trim();
                }

                string? allowedOrigin = IsLoopbackOrigin(origin) ? origin : null;

                string[] parts = requestLine.Split(' ');
                if (parts.Length < 2) return;

                string method = parts[0].ToUpperInvariant();
                string rawTarget = parts[1];

                if (method == "OPTIONS")
                {
                    await WriteResponseAsync(stream, 204, "text/plain", Array.Empty<byte>(), allowedOrigin).ConfigureAwait(false);
                    return;
                }

                int qIdx = rawTarget.IndexOf('?');
                string path = qIdx >= 0 ? rawTarget.Substring(0, qIdx) : rawTarget;
                string query = qIdx >= 0 ? rawTarget.Substring(qIdx + 1) : string.Empty;

                var (status, contentType, body) = _router(method + " " + path, query);
                await WriteResponseAsync(stream, status, contentType, body, allowedOrigin).ConfigureAwait(false);
            }
            catch
            {
                // Ignore broken client sockets cleanly.
            }
        }
    }

    private static bool IsLoopbackOrigin(string? origin)
    {
        if (string.IsNullOrEmpty(origin) || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri))
            return false;
        return uri.Scheme is "http" or "https" && (uri.Host == "127.0.0.1" || uri.Host == "localhost");
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string contentType, byte[] body, string? allowedOrigin)
    {
        string reason = status switch
        {
            200 => "OK",
            204 => "No Content",
            400 => "Bad Request",
            404 => "Not Found",
            _ => "Internal Server Error"
        };

        string corsHeader = allowedOrigin is not null
            ? $"Access-Control-Allow-Origin: {allowedOrigin}\r\nAccess-Control-Allow-Methods: GET, OPTIONS\r\n"
            : string.Empty;

        string headers =
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            corsHeader +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n";

        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes, 0, headerBytes.Length).ConfigureAwait(false);
        if (body.Length > 0)
            await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        BoundPort = 0;
        _cts.Dispose();
    }
}
