using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal sealed class LocalMediaServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _file;
    public string Url { get; }
    private int _silenced;
    /// <summary>Bytes per second of one "?slow" connection.</summary>
    public double SlowRate { get; set; } = 1e6;
    public int Port => new Uri(Url).Port;
    /// <summary>A given port lets a check take a server away and bring it back at the same address.</summary>
    public LocalMediaServer(string file, int port = 0)
    {
        _listener = new(IPAddress.Loopback, port); _file = file; _listener.Start(); Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/video.mp4";
        _ = Listen();
    }
    private async Task Listen()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { var client = await _listener.AcceptTcpClientAsync(_cts.Token); _ = Serve(client); }
            catch (OperationCanceledException) { break; } catch (SocketException) { break; }
        }
    }
    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream(); using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
                var first = await reader.ReadLineAsync(_cts.Token); string? line; long offset = 0, end = new FileInfo(_file).Length - 1; bool range = false;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(_cts.Token)))
                {
                    if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = line[13..].Split('-'); range = long.TryParse(parts[0], out offset);
                        if (parts.Length > 1 && long.TryParse(parts[1], out long last)) end = Math.Min(end, last);
                    }
                }
                using var file = File.OpenRead(_file);
                long count = Math.Max(0, end - offset + 1);
                string headers = (range ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n") + "Content-Type: video/mp4\r\nAccept-Ranges: bytes\r\nConnection: close\r\nContent-Length: " + count + "\r\n";
                if (range) headers += $"Content-Range: bytes {offset}-{end}/{file.Length}\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(headers + "\r\n"), _cts.Token);
                if (first?.StartsWith("HEAD ") == true) return;
                file.Position = offset; var bytes = new byte[65536];
                while (count > 0)
                {
                    // Withhold the middle of the high representation; allow MP4 index reads near EOF.
                    if (first?.Contains("?stall", StringComparison.Ordinal) == true &&
                        file.Position >= file.Length / 6 && file.Position < file.Length - 262144)
                        await Task.Delay(Timeout.Infinite, _cts.Token);
                    // Each connection is capped below what the film needs, as many download sites do.
                    if (first?.Contains("?slow", StringComparison.Ordinal) == true) { count = Math.Min(count, end - file.Position + 1); await Task.Delay(TimeSpan.FromSeconds(bytes.Length / SlowRate), _cts.Token); }
                    // The first connection goes quiet but stays open; the next one is healthy.
                    if (first?.Contains("?silent", StringComparison.Ordinal) == true &&
                        file.Position >= file.Length / 6 && file.Position < file.Length - 262144 && Interlocked.Exchange(ref _silenced, 1) == 0)
                        await Task.Delay(Timeout.Infinite, _cts.Token);
                    int n = await file.ReadAsync(bytes.AsMemory(0, (int)Math.Min(count, bytes.Length)), _cts.Token); if (n <= 0) break; await stream.WriteAsync(bytes.AsMemory(0, n), _cts.Token); count -= n;
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException) { }
        }
    }
    private bool _disposed;
    public void Dispose() { if (_disposed) return; _disposed = true; _cts.Cancel(); _listener.Stop(); _cts.Dispose(); }
}
