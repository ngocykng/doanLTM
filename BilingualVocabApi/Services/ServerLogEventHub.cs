using System.Text.RegularExpressions;

namespace BilingualVocabApi.Services;

public sealed class ServerLogEventHub
{
    private const int MaxEntries = 300;
    private static readonly AsyncLocal<string?> CurrentFeatureScope = new();

    private readonly object _sync = new();
    private readonly List<ServerErrorLog> _errors = new();
    private readonly List<MySqlActivityLog> _mysqlLogs = new();

    public static string CurrentFeature => CurrentFeatureScope.Value ?? "System";

    public static IDisposable BeginFeatureScope(string? feature)
    {
        var previous = CurrentFeatureScope.Value;
        CurrentFeatureScope.Value = string.IsNullOrWhiteSpace(feature) ? "System" : feature.Trim();
        return new FeatureScopeHandle(previous);
    }

    public void AddError(
        string source,
        string? feature,
        string errorType,
        string message,
        string? detail = null,
        string? clientIp = null,
        string? userEmail = null)
    {
        var entry = new ServerErrorLog
        {
            Id = $"err-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24],
            Timestamp = NowIso(),
            Source = source,
            Feature = string.IsNullOrWhiteSpace(feature) ? CurrentFeature : feature.Trim(),
            Error_Type = errorType,
            Message = Truncate(message, 600),
            Detail = string.IsNullOrWhiteSpace(detail) ? null : Truncate(detail, 2500),
            Client_Ip = clientIp,
            User_Email = userEmail
        };

        lock (_sync)
        {
            _errors.Insert(0, entry);
            if (_errors.Count > MaxEntries)
                _errors.RemoveRange(MaxEntries, _errors.Count - MaxEntries);
        }
    }

    public void AddMySqlActivity(
        string commandType,
        string tableName,
        string sqlCommand,
        int rowsAffected,
        long durationMs,
        bool success,
        string? errorMessage = null)
    {
        var entry = new MySqlActivityLog
        {
            Id = $"sql-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24],
            Timestamp = NowIso(),
            Command_Type = commandType.ToUpperInvariant(),
            Table_Name = tableName,
            Feature = CurrentFeature,
            Sql_Command = Truncate(Regex.Replace(sqlCommand.Trim(), @"\s+", " "), 1800),
            Rows_Affected = rowsAffected,
            Duration_Ms = durationMs,
            Status = success ? "OK" : "ERROR",
            Error_Message = string.IsNullOrWhiteSpace(errorMessage) ? null : Truncate(errorMessage, 600)
        };

        lock (_sync)
        {
            _mysqlLogs.Insert(0, entry);
            if (_mysqlLogs.Count > MaxEntries)
                _mysqlLogs.RemoveRange(MaxEntries, _mysqlLogs.Count - MaxEntries);
        }
    }

    public List<ServerErrorLog> GetErrorLogs(int limit = MaxEntries)
    {
        lock (_sync)
        {
            return _errors.Take(Math.Clamp(limit, 0, MaxEntries)).ToList();
        }
    }

    public List<MySqlActivityLog> GetMySqlLogs(int limit = MaxEntries)
    {
        lock (_sync)
        {
            return _mysqlLogs.Take(Math.Clamp(limit, 0, MaxEntries)).ToList();
        }
    }

    public void ClearErrors()
    {
        lock (_sync) _errors.Clear();
    }

    public void ClearMySqlLogs()
    {
        lock (_sync) _mysqlLogs.Clear();
    }

    private static string NowIso() =>
        TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "SE Asia Standard Time").ToString("O");

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";

    private sealed class FeatureScopeHandle(string? previous) : IDisposable
    {
        public void Dispose() => CurrentFeatureScope.Value = previous;
    }
}

public sealed class ServerErrorLog
{
    public string Id { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Feature { get; set; } = string.Empty;
    public string Error_Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public string? Client_Ip { get; set; }
    public string? User_Email { get; set; }
}

public sealed class MySqlActivityLog
{
    public string Id { get; set; } = string.Empty;
    public string Timestamp { get; set; } = string.Empty;
    public string Command_Type { get; set; } = string.Empty;
    public string Table_Name { get; set; } = string.Empty;
    public string Feature { get; set; } = string.Empty;
    public string Sql_Command { get; set; } = string.Empty;
    public int Rows_Affected { get; set; }
    public long Duration_Ms { get; set; }
    public string Status { get; set; } = "OK";
    public string? Error_Message { get; set; }
}
