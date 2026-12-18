using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TypeDitor.Automation;

internal sealed class AutomationServer : IDisposable
{
    private const int MaxRequestBytes = 65536;
    private readonly TcpListener listener;
    private readonly byte[] tokenHash;
    private readonly Func<JsonElement, CancellationToken, Task<object>> execute;
    private readonly Action<string> log;
    private readonly CancellationTokenSource shutdown = new();
    private readonly SemaphoreSlim clients = new(8);

    internal AutomationServer(int port, string token, Func<JsonElement, CancellationToken, Task<object>> execute, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(token) || Encoding.UTF8.GetByteCount(token) < 32)
            throw new ArgumentException("TYPEDITOR_AUTOMATION_TOKEN must contain at least 32 UTF-8 bytes.");
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.ExclusiveAddressUse = true;
        tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    internal void Start()
    {
        listener.Start();
        _ = Task.Run(AcceptClientsAsync);
    }

    private async Task AcceptClientsAsync()
    {
        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                await clients.WaitAsync(shutdown.Token);
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(shutdown.Token); }
                catch { clients.Release(); throw; }
                _ = HandleClientAsync(client);
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (shutdown.IsCancellationRequested) { }
        catch (SocketException) when (shutdown.IsCancellationRequested) { }
        catch (Exception exception)
        {
            log($"Automation server stopped: {exception}");
            System.Diagnostics.Trace.TraceError($"Automation server stopped: {exception}");
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                var stream = client.GetStream();
                var line = await ReadRequestAsync(stream, timeout.Token);
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("token", out var token)
                    || token.ValueKind != JsonValueKind.String
                    || !CryptographicOperations.FixedTimeEquals(tokenHash, SHA256.HashData(Encoding.UTF8.GetBytes(token.GetString()))))
                {
                    await WriteResponseAsync(stream, new { ok = false, error = "Authentication failed." }, timeout.Token);
                    return;
                }

                var result = await execute(root, timeout.Token);
                await WriteResponseAsync(stream, new { ok = true, result }, timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                if (!shutdown.IsCancellationRequested) log("Automation request timed out.");
            }
            catch (Exception exception)
            {
                log($"Automation request failed: {exception.GetType().Name}: {exception.Message}");
                try
                {
                    if (!timeout.IsCancellationRequested && client.Connected)
                        await WriteResponseAsync(client.GetStream(), new { ok = false, error = exception.Message }, timeout.Token);
                }
                catch (Exception writeError) when (writeError is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
                {
                    log($"Could not send automation error: {writeError.Message}");
                }
            }
            finally { clients.Release(); }
        }
    }

    private static async Task<byte[]> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        while (true)
        {
            var count = await stream.ReadAsync(chunk, cancellationToken);
            if (count == 0) throw new InvalidDataException("A newline-terminated JSON request is required.");
            var newline = Array.IndexOf(chunk, (byte)'\n', 0, count);
            var length = newline < 0 ? count : newline;
            if (buffer.Length + length > MaxRequestBytes)
                throw new InvalidDataException("Request exceeds 65536 bytes.");
            buffer.Write(chunk, 0, length);
            if (newline >= 0) return buffer.ToArray();
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, object response, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(response);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.WriteAsync(new byte[] { (byte)'\n' }, cancellationToken);
    }

    public void Dispose()
    {
        shutdown.Cancel();
        listener.Stop();
    }
}
