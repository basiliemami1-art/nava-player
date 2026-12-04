using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>
/// A local stand-in for Google's generateContent endpoint: every request is recorded (path and body) and
/// answered by <see cref="Answer"/>, so the translation chain can be checked without a key or the network.
/// </summary>
internal sealed class GeminiStandIn : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    public string Base { get; }
    public List<(string Path, string Body)> Requests { get; } = new();
    /// <summary>(path, request body) → (HTTP status, response body).</summary>
    public Func<string, string, (int Status, string Body)> Answer { get; set; } = (_, _) => (404, "{}");

    public GeminiStandIn()
    {
        _listener.Start();
        Base = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/";
        _ = Listen();
    }

    private async Task Listen()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { var client = await _listener.AcceptTcpClientAsync(_cts.Token); _ = Serve(client); }
            catch (OperationCanceledException) { break; } catch (SocketException) { break; } catch (ObjectDisposedException) { break; }
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buffer = new List<byte>();
                var chunk = new byte[16384];
                int headerEnd = -1;
                while (headerEnd < 0)
                {
                    int n = await stream.ReadAsync(chunk, _cts.Token);
                    if (n <= 0) return;
                    buffer.AddRange(chunk.AsSpan(0, n).ToArray());
                    headerEnd = IndexOf(buffer, "\r\n\r\n"u8.ToArray());
                }
                var head = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray());
                var lines = head.Split("\r\n");
                var path = lines[0].Split(' ') is { Length: > 1 } parts ? parts[1] : "/";
                int length = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2 && p[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                    .Select(p => int.Parse(p[1].Trim())).FirstOrDefault();
                while (buffer.Count - headerEnd - 4 < length)
                {
                    int n = await stream.ReadAsync(chunk, _cts.Token);
                    if (n <= 0) break;
                    buffer.AddRange(chunk.AsSpan(0, n).ToArray());
                }
                var body = Encoding.UTF8.GetString(buffer.GetRange(headerEnd + 4, Math.Min(length, buffer.Count - headerEnd - 4)).ToArray());
                lock (Requests) Requests.Add((path, body));
                var (status, answer) = Answer(path, body);
                var bytes = Encoding.UTF8.GetBytes(answer);
                var headers = $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\nContent-Type: application/json; charset=utf-8\r\nConnection: close\r\nContent-Length: {bytes.Length}\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), _cts.Token);
                await stream.WriteAsync(bytes, _cts.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException) { }
        }
    }

    private static int IndexOf(List<byte> data, byte[] pattern)
    {
        for (int i = 0; i + pattern.Length <= data.Count; i++)
        {
            int k = 0;
            while (k < pattern.Length && data[i + k] == pattern[k]) k++;
            if (k == pattern.Length) return i;
        }
        return -1;
    }

    public void Dispose() { _cts.Cancel(); _listener.Stop(); _cts.Dispose(); }
}
