using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EnglishFlashcard3D.Models;

namespace EnglishFlashcard3D.Services;

public sealed class TcpMonitorClient
{
    private const int MaxPacketLength = 4_194_304;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string Host { get; }
    public int Port { get; }
    public string Address => $"{Host}:{Port}";

    public TcpMonitorClient()
    {
        var settings = ReadSettings();
        Host = Environment.GetEnvironmentVariable("LTM_TCP_SERVER_HOST") ?? settings.Host;
        Port = int.TryParse(Environment.GetEnvironmentVariable("LTM_TCP_SERVER_PORT"), out var envPort)
            ? envPort
            : settings.Port;
        if (Port is < 1 or > 65535)
            throw new InvalidOperationException($"TCP server port must be between 1 and 65535, but was '{Port}'.");
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        await GetSnapshotAsync(cancellationToken);
        return true;
    }

    public async Task<TcpMonitorSnapshot> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        var response = await SendAsync("monitor.snapshot", new { }, null, cancellationToken);
        return JsonSerializer.Deserialize<TcpMonitorSnapshot>(response.GetRawText(), JsonOptions)
            ?? throw new JsonException("TCP server returned an empty monitoring response.");
    }

    public Task ClearMonitorLogsAsync(string target, CancellationToken cancellationToken) =>
        SendAsync("monitor.clear", new { target }, null, cancellationToken);

    public async Task<JsonElement> SendAsync(string operation, object payload, string? token, CancellationToken cancellationToken = default, TimeSpan? requestTimeout = null)
    {
        using var timeout = new CancellationTokenSource(requestTimeout ?? TimeSpan.FromSeconds(45));
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var requestToken = linkedCancellation.Token;
        using var client = new TcpClient();
        await client.ConnectAsync(Host, Port, requestToken);
        var stream = client.GetStream();
        var request = JsonSerializer.SerializeToUtf8Bytes(new { operation, token, payload }, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
        });
        await WritePacketAsync(stream, request, requestToken);
        var responseBytes = await ReadPacketAsync(stream, requestToken);
        using var document = JsonDocument.Parse(responseBytes);
        var response = document.RootElement.Clone();
        if (!response.TryGetProperty("success", out var success) || !success.GetBoolean())
        {
            var message = response.TryGetProperty("error", out var error) ? error.GetString() : null;
            throw new TcpRequestException(message ?? "TCP server rejected the request.");
        }
        return response;
    }

    private static async Task<byte[]> ReadPacketAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < 1 or > MaxPacketLength)
            throw new IOException($"TCP response length {length} is outside the permitted range.");

        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken);
        return payload;
    }

    private static async Task WritePacketAsync(NetworkStream stream, byte[] payload, CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private static (string Host, int Port) ReadSettings()
    {
        foreach (var root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var path = Path.Combine(root, "appsettings.json");
            if (!File.Exists(path)) continue;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var element = document.RootElement;
            var host = element.TryGetProperty("TcpServerHost", out var hostElement)
                ? hostElement.GetString() ?? "127.0.0.1"
                : "127.0.0.1";
            var port = element.TryGetProperty("TcpServerPort", out var portElement) && portElement.TryGetInt32(out var configuredPort)
                ? configuredPort
                : 5050;
            return (host, port);
        }

        return ("127.0.0.1", 5050);
    }
}

public sealed class TcpRequestException : IOException
{
    public TcpRequestException(string message) : base(message) { }
}

public sealed class TcpMonitorSnapshot
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "offline";
    [JsonPropertyName("server_address")] public string ServerAddress { get; set; } = "";
    [JsonPropertyName("port")] public int Port { get; set; }
    [JsonPropertyName("logs")] public List<ApiLogItem> Logs { get; set; } = new();
    [JsonPropertyName("error_logs")] public List<ErrorLogItem> ErrorLogs { get; set; } = new();
    [JsonPropertyName("mysql_logs")] public List<MySqlLogItem> MySqlLogs { get; set; } = new();
    [JsonPropertyName("error")] public string? Error { get; set; }
}
