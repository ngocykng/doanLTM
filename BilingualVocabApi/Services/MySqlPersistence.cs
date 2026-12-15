using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BilingualVocabApi.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using MySqlConnector;

namespace BilingualVocabApi.Services;

/// <summary>Persists the server's domain snapshot in the existing MySQL tables.</summary>
public sealed class MySqlPersistence
{
    private readonly string _connectionString;
    private readonly string _serverConnectionString;
    private readonly string _databaseName;
    private readonly string _contentRootPath;
    private readonly bool _isTesting;
    private readonly ServerLogEventHub? _logHub;
    private readonly JsonSerializerOptions _json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true };

    public MySqlPersistence(IConfiguration configuration, IHostEnvironment env, ServerLogEventHub? logHub = null)
    {
        _isTesting = env.IsEnvironment("Testing") || string.Equals(Environment.GetEnvironmentVariable("DISABLE_MYSQL"), "true", StringComparison.OrdinalIgnoreCase);
        _contentRootPath = env.ContentRootPath;
        _logHub = logHub;
        LoadDotEnv(env.ContentRootPath);
        LoadDotEnv(AppContext.BaseDirectory);
        LoadDotEnv(Directory.GetCurrentDirectory());
        var rawDbName = Environment.GetEnvironmentVariable("DB_NAME") ?? configuration["DB_NAME"] ?? "bilingual_vocab_dau";
        _databaseName = System.Text.RegularExpressions.Regex.IsMatch(rawDbName, "^[A-Za-z0-9_]+$") ? rawDbName : "bilingual_vocab_dau";
        var builder = new MySqlConnectionStringBuilder
        {
            Server = Environment.GetEnvironmentVariable("DB_HOST") ?? configuration["DB_HOST"] ?? "localhost",
            Port = uint.TryParse(Environment.GetEnvironmentVariable("DB_PORT") ?? configuration["DB_PORT"], out var port) ? port : 3306,
            UserID = Environment.GetEnvironmentVariable("DB_USER") ?? configuration["DB_USER"] ?? "root",
            Password = Environment.GetEnvironmentVariable("DB_PASSWORD") ?? configuration["DB_PASSWORD"] ?? string.Empty,
            Database = _databaseName,
            CharacterSet = "utf8mb4",
            SslMode = MySqlSslMode.None,
            AllowPublicKeyRetrieval = true,
            ConnectionTimeout = 4,
            AllowUserVariables = true
        };
        _connectionString = builder.ConnectionString;
        builder.Database = string.Empty;
        _serverConnectionString = builder.ConnectionString;
    }

    private static void LoadDotEnv(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        for (int depth = 0; depth < 8 && dir is not null; depth++, dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".env");
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadLines(path))
            {
                var text = line.Trim();
                if (text.Length == 0 || text.StartsWith('#') || !text.Contains('=')) continue;
                var index = text.IndexOf('=');
                var key = text[..index].Trim();
                var value = text[(index + 1)..].Trim().Trim('"', '\'');
                if (key.StartsWith("DB_", StringComparison.OrdinalIgnoreCase) && Environment.GetEnvironmentVariable(key) is null)
                    Environment.SetEnvironmentVariable(key, value);
            }
            break;
        }
    }

    public void EnsureDatabaseAndTables()
    {
        if (_isTesting) return;

        using var _ = ServerLogEventHub.BeginFeatureScope("Startup");
        using (var serverConnection = new MySqlConnection(_serverConnectionString))
        {
            serverConnection.Open();
            using var createDb = new MySqlCommand(
                $"CREATE DATABASE IF NOT EXISTS `{_databaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;",
                serverConnection);
            ExecuteNonQueryLogged(createDb, "DDL", _databaseName);
        }

        using var dbConnection = new MySqlConnection(_connectionString);
        dbConnection.Open();
        foreach (var statement in LoadTableCreationStatements(_contentRootPath, AppContext.BaseDirectory, Directory.GetCurrentDirectory()))
        {
            using var cmd = new MySqlCommand(statement, dbConnection);
            ExecuteNonQueryLogged(cmd, "DDL", ExtractTableName(statement));
        }
    }

    public static List<string> LoadTableCreationStatements(params string[] searchDirectories)
    {
        string? schemaText = null;
        foreach (var dir in searchDirectories.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var candidate = Path.Combine(dir, "mysql_schema.sql");
            if (File.Exists(candidate))
            {
                schemaText = File.ReadAllText(candidate);
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(schemaText))
            return new List<string>();

        return schemaText
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(stmt => stmt.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public bool TryLoad(out DatabaseSchema? data, out string? error)
    {
        data = null; error = null;
        if (_isTesting) { error = "Testing environment uses isolated JSON storage."; return false; }
        using var _ = ServerLogEventHub.BeginFeatureScope("Startup");
        try
        {
            EnsureDatabaseAndTables();
            using var connection = new MySqlConnection(_connectionString);
            connection.Open();
            using (var checkTopicOwner = new MySqlCommand("SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='topics' AND COLUMN_NAME='owner_user_id'", connection))
            {
                if (Convert.ToInt32(ExecuteScalarLogged(checkTopicOwner, "SELECT", "topics")) == 0)
                {
                    using var addTopicOwner = new MySqlCommand("ALTER TABLE topics ADD COLUMN owner_user_id VARCHAR(64) NULL", connection);
                    ExecuteNonQueryLogged(addTopicOwner, "DDL", "topics");
                }
            }
            using (var checkApiLogIp = new MySqlCommand("SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='api_logs' AND COLUMN_NAME='client_ip'", connection))
            {
                if (Convert.ToInt32(ExecuteScalarLogged(checkApiLogIp, "SELECT", "api_logs")) == 0)
                {
                    using var addApiLogIp = new MySqlCommand("ALTER TABLE api_logs ADD COLUMN client_ip VARCHAR(64) NULL", connection);
                    ExecuteNonQueryLogged(addApiLogIp, "DDL", "api_logs");
                }
            }
            EnsureColumnExists(connection, "assignments", "approval_status", "VARCHAR(32) NOT NULL DEFAULT 'approved'");
            EnsureColumnExists(connection, "assignments", "rejection_reason", "TEXT NULL");
            EnsureColumnExists(connection, "assignments", "reviewed_by", "VARCHAR(255) NULL");
            EnsureColumnExists(connection, "assignments", "reviewed_at", "VARCHAR(64) NULL");
            var loaded = new DatabaseSchema
            {
                Users = ReadRows<User>(connection, "users"),
                Topics = ReadRows<Topic>(connection, "topics"),
                Vocab_Cards = ReadRows<VocabCard>(connection, "vocab_cards"),
                Video_Words = ReadRows<VideoWord>(connection, "video_words"),
                Api_Logs = ReadRows<ApiLog>(connection, "api_logs"),
                Feature_Toggles = ReadRows<FeatureToggle>(connection, "feature_toggles")
            };
            loaded.Assignments = ReadRows<Assignment>(connection, "assignments", TransformAssignmentRow);
            loaded.Submissions = ReadRows<Submission>(connection, "submissions", TransformSubmissionRow);
            loaded.Video_Sessions = ReadRows<VideoSession>(connection, "video_sessions", TransformVideoSessionRow);
            loaded.Consultations = ReadRows<Consultation>(connection, "consultations", TransformConsultationRow);
            var ai = ReadRows<AiConfig>(connection, "ai_config").FirstOrDefault();
            if (ai is not null) loaded.Ai_Config = ai;
            data = loaded;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _logHub?.AddError("MySQL", "Startup.TryLoad", ex.GetType().Name, ex.Message, ex.ToString());
            return false;
        }
    }

    public bool TrySync(DatabaseSchema data, out string message)
    {
        try
        {
            EnsureDatabaseAndTables();
            Save(data);
            message = $"Đã đồng bộ {data.Users.Count} người dùng, {data.Topics.Count} chủ đề, {data.Vocab_Cards.Count} thẻ và {data.Assignments.Count} bài tập sang MySQL.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Không thể đồng bộ MySQL: {ex.Message}";
            _logHub?.AddError("MySQL", "TrySync", ex.GetType().Name, ex.Message, ex.ToString());
            return false;
        }
    }

    public void Save(DatabaseSchema data) => SaveTables(
        data,
        "users", "topics", "vocab_cards", "video_sessions", "video_words",
        "assignments", "submissions", "consultations", "api_logs", "ai_config", "feature_toggles");

    public void SaveTables(DatabaseSchema data, params string[] tableNames)
    {
        if (_isTesting || tableNames.Length == 0) return;
        var targets = new HashSet<string>(tableNames, StringComparer.OrdinalIgnoreCase);
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        try
        {
            if (targets.Contains("users")) Replace(connection, transaction, "users", data.Users);
            if (targets.Contains("topics")) Replace(connection, transaction, "topics", data.Topics);
            if (targets.Contains("vocab_cards")) Replace(connection, transaction, "vocab_cards", data.Vocab_Cards);
            if (targets.Contains("video_sessions")) Replace(connection, transaction, "video_sessions", data.Video_Sessions);
            if (targets.Contains("video_words")) Replace(connection, transaction, "video_words", data.Video_Words);
            if (targets.Contains("assignments")) Replace(connection, transaction, "assignments", data.Assignments);
            if (targets.Contains("submissions")) Replace(connection, transaction, "submissions", data.Submissions);
            if (targets.Contains("consultations")) Replace(connection, transaction, "consultations", data.Consultations);
            if (targets.Contains("api_logs")) Replace(connection, transaction, "api_logs", data.Api_Logs);
            if (targets.Contains("ai_config")) Replace(connection, transaction, "ai_config", new[] { data.Ai_Config });
            if (targets.Contains("feature_toggles")) Replace(connection, transaction, "feature_toggles", data.Feature_Toggles);
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    public void InsertApiLog(ApiLog log) => InsertRow("api_logs", log, ignoreDuplicate: true);

    public List<T> SelectWhere<T>(
        string table,
        string? whereClause = null,
        Dictionary<string, object?>? parameters = null,
        Action<Dictionary<string, object?>>? transform = null)
    {
        if (_isTesting) return new List<T>();
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        var sql = string.IsNullOrWhiteSpace(whereClause)
            ? $"SELECT * FROM `{table}`"
            : $"SELECT * FROM `{table}` WHERE {whereClause}";
        using var command = new MySqlCommand(sql, connection);
        if (parameters is not null)
        {
            foreach (var (key, value) in parameters)
                command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        }
        return ExecuteReaderLogged<T>(command, table, transform);
    }

    public int SelectCount(string table, string? whereClause = null, Dictionary<string, object?>? parameters = null)
    {
        if (_isTesting) return 0;
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        var sql = string.IsNullOrWhiteSpace(whereClause)
            ? $"SELECT COUNT(*) FROM `{table}`"
            : $"SELECT COUNT(*) FROM `{table}` WHERE {whereClause}";
        using var command = new MySqlCommand(sql, connection);
        if (parameters is not null)
        {
            foreach (var (key, value) in parameters)
                command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        }
        return Convert.ToInt32(ExecuteScalarLogged(command, "SELECT", table));
    }

    public void InsertRow<T>(string table, T item, bool ignoreDuplicate = false)
    {
        if (_isTesting) return;
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        var columns = BuildRowColumns(table, item!);
        var names = columns.Keys.ToList();
        var parameters = names.Select((_, i) => $"@p{i}").ToList();
        var verb = ignoreDuplicate ? "INSERT IGNORE INTO" : "INSERT INTO";
        using var insert = new MySqlCommand(
            $"{verb} `{table}` ({string.Join(",", names.Select(n => $"`{n}`"))}) VALUES ({string.Join(",", parameters)})",
            connection);
        for (var i = 0; i < names.Count; i++)
            insert.Parameters.AddWithValue(parameters[i], columns[names[i]] ?? DBNull.Value);
        ExecuteNonQueryLogged(insert, "INSERT", table);
    }

    public void InsertRows<T>(string table, IEnumerable<T> items)
    {
        if (_isTesting) return;
        var rows = items.ToList();
        if (rows.Count == 0) return;
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        try
        {
            foreach (var item in rows)
            {
                var columns = BuildRowColumns(table, item!);
                var names = columns.Keys.ToList();
                var parameters = names.Select((_, i) => $"@p{i}").ToList();
                using var insert = new MySqlCommand(
                    $"INSERT INTO `{table}` ({string.Join(",", names.Select(n => $"`{n}`"))}) VALUES ({string.Join(",", parameters)})",
                    connection, transaction);
                for (var i = 0; i < names.Count; i++)
                    insert.Parameters.AddWithValue(parameters[i], columns[names[i]] ?? DBNull.Value);
                ExecuteNonQueryLogged(insert, "INSERT", table);
            }
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    public int UpdateColumns(string table, string keyColumn, object keyValue, Dictionary<string, object?> updates)
    {
        if (_isTesting || updates.Count == 0) return 0;
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        var keys = updates.Keys.ToList();
        var setClauses = keys.Select((col, i) => $"`{col}` = @p{i}");
        using var command = new MySqlCommand(
            $"UPDATE `{table}` SET {string.Join(", ", setClauses)} WHERE `{keyColumn}` = @key",
            connection);
        for (var i = 0; i < keys.Count; i++)
            command.Parameters.AddWithValue($"@p{i}", updates[keys[i]] ?? DBNull.Value);
        command.Parameters.AddWithValue("@key", keyValue);
        return ExecuteNonQueryLogged(command, "UPDATE", table);
    }

    public int DeleteWhere(string table, string whereClause, Dictionary<string, object?> parameters)
    {
        if (_isTesting) return 0;
        using var connection = new MySqlConnection(_connectionString);
        connection.Open();
        using var command = new MySqlCommand($"DELETE FROM `{table}` WHERE {whereClause}", connection);
        foreach (var (key, value) in parameters)
            command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return ExecuteNonQueryLogged(command, "DELETE", table);
    }

    private void EnsureColumnExists(MySqlConnection connection, string table, string column, string definition)
    {
        using var check = new MySqlCommand(
            $"SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='{table}' AND COLUMN_NAME='{column}'",
            connection);
        if (Convert.ToInt32(ExecuteScalarLogged(check, "SELECT", table)) == 0)
        {
            using var alter = new MySqlCommand($"ALTER TABLE `{table}` ADD COLUMN `{column}` {definition}", connection);
            ExecuteNonQueryLogged(alter, "DDL", table);
        }
    }

    private List<T> ReadRows<T>(MySqlConnection connection, string table, Action<Dictionary<string, object?>>? transform = null)
    {
        using var command = new MySqlCommand($"SELECT * FROM `{table}`", connection);
        return ExecuteReaderLogged<T>(command, table, transform);
    }

    private List<T> ExecuteReaderLogged<T>(MySqlCommand command, string table, Action<Dictionary<string, object?>>? transform = null)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var reader = command.ExecuteReader();
            var result = new List<T>();
            while (reader.Read())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                transform?.Invoke(row);
                var json = JsonSerializer.Serialize(row);
                var value = JsonSerializer.Deserialize<T>(json, _json);
                if (value is not null) result.Add(value);
            }
            sw.Stop();
            _logHub?.AddMySqlActivity("SELECT", table, FormatSqlForLog(command), result.Count, sw.ElapsedMilliseconds, true);
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var sqlPreview = FormatSqlForLog(command);
            _logHub?.AddMySqlActivity("SELECT", table, sqlPreview, 0, sw.ElapsedMilliseconds, false, ex.Message);
            _logHub?.AddError("MySQL", $"{ServerLogEventHub.CurrentFeature} ({table})", ex.GetType().Name, ex.Message, $"{sqlPreview}\n\n{ex}");
            throw;
        }
    }

    private int ExecuteNonQueryLogged(MySqlCommand command, string commandType, string table)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var rows = command.ExecuteNonQuery();
            sw.Stop();
            _logHub?.AddMySqlActivity(commandType, table, FormatSqlForLog(command), rows, sw.ElapsedMilliseconds, true);
            return rows;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var sqlPreview = FormatSqlForLog(command);
            _logHub?.AddMySqlActivity(commandType, table, sqlPreview, 0, sw.ElapsedMilliseconds, false, ex.Message);
            _logHub?.AddError("MySQL", $"{ServerLogEventHub.CurrentFeature} ({table})", ex.GetType().Name, ex.Message, $"{sqlPreview}\n\n{ex}");
            throw;
        }
    }

    private object? ExecuteScalarLogged(MySqlCommand command, string commandType, string table)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var result = command.ExecuteScalar();
            sw.Stop();
            _logHub?.AddMySqlActivity(commandType, table, FormatSqlForLog(command), 1, sw.ElapsedMilliseconds, true);
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var sqlPreview = FormatSqlForLog(command);
            _logHub?.AddMySqlActivity(commandType, table, sqlPreview, 0, sw.ElapsedMilliseconds, false, ex.Message);
            _logHub?.AddError("MySQL", $"{ServerLogEventHub.CurrentFeature} ({table})", ex.GetType().Name, ex.Message, $"{sqlPreview}\n\n{ex}");
            throw;
        }
    }

    private void Replace<T>(MySqlConnection connection, MySqlTransaction transaction, string table, IEnumerable<T> values)
    {
        using (var clear = new MySqlCommand($"DELETE FROM `{table}`", connection, transaction))
            ExecuteNonQueryLogged(clear, "DELETE", table);
        var rows = values.ToList();
        if (rows.Count == 0) return;
        foreach (var item in rows)
        {
            var columns = BuildRowColumns(table, item!);
            var names = columns.Keys.ToList();
            var parameters = names.Select((_, i) => $"@p{i}").ToList();
            using var insert = new MySqlCommand($"INSERT INTO `{table}` ({string.Join(",", names.Select(n => $"`{n}`"))}) VALUES ({string.Join(",", parameters)})", connection, transaction);
            for (var i = 0; i < names.Count; i++) insert.Parameters.AddWithValue(parameters[i], columns[names[i]] ?? DBNull.Value);
            ExecuteNonQueryLogged(insert, "INSERT", table);
        }
    }

    public static void TransformAssignmentRow(Dictionary<string, object?> row)
    {
        DeserializeJsonColumn(row, "topic_ids_json", "topic_ids");
        DeserializeJsonColumn(row, "topic_names_json", "topic_names");
        DeserializeJsonColumn(row, "exam_structure_json", "exam_structure");
    }

    public static void TransformSubmissionRow(Dictionary<string, object?> row)
    {
        DeserializeJsonColumn(row, "exam_answers_json", "exam_answers");
        DeserializeJsonColumn(row, "section_scores_json", "section_scores");
        DeserializeJsonColumn(row, "exam_review_json", "exam_review");
    }

    public static void TransformVideoSessionRow(Dictionary<string, object?> row)
    {
        var subtitles = row.TryGetValue("subtitles_json", out var raw) ? raw?.ToString() : null;
        row.Remove("subtitles_json");
        if (!string.IsNullOrWhiteSpace(subtitles)) row["subtitles"] = JsonNode.Parse(subtitles);
    }

    public static void TransformConsultationRow(Dictionary<string, object?> row)
    {
        foreach (var (column, property) in new[] { ("strengths_json", "strengths"), ("weaknesses_json", "weaknesses") })
        {
            var json = row.TryGetValue(column, out var raw) ? raw?.ToString() : null;
            row.Remove(column);
            if (!string.IsNullOrWhiteSpace(json)) row[property] = JsonNode.Parse(json);
        }
    }

    private static string FormatSqlForLog(MySqlCommand command)
    {
        var sql = command.CommandText;
        if (command.Parameters.Count == 0) return sql;

        var maskedParams = FindPasswordParameterNames(sql);
        var parts = new List<string>(command.Parameters.Count);
        foreach (MySqlParameter param in command.Parameters)
        {
            var valueText = param.Value is null or DBNull
                ? "NULL"
                : param.Value is bool b
                    ? (b ? "1" : "0")
                    : param.Value is int or long or double or decimal
                        ? Convert.ToString(param.Value, CultureInfo.InvariantCulture) ?? "0"
                        : FormatStringParam(param.Value.ToString() ?? string.Empty, maskedParams.Contains(param.ParameterName));
            parts.Add($"{param.ParameterName}={valueText}");
        }
        return $"{sql} | Params: {string.Join(", ", parts)}";
    }

    private static HashSet<string> FindPasswordParameterNames(string sql)
    {
        var masked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!sql.Contains("password", StringComparison.OrdinalIgnoreCase)) return masked;

        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(sql, @"`password`\s*=\s*(@[A-Za-z0-9_]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            masked.Add(match.Groups[1].Value);

        var insertMatch = System.Text.RegularExpressions.Regex.Match(sql, @"INSERT\s+(?:IGNORE\s+)?INTO\s+`[^`]+`\s*\(([^)]+)\)\s*VALUES\s*\(([^)]+)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (insertMatch.Success)
        {
            var cols = insertMatch.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries);
            var vals = insertMatch.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries);
            for (var i = 0; i < Math.Min(cols.Length, vals.Length); i++)
            {
                if (cols[i].Trim('`').Equals("password", StringComparison.OrdinalIgnoreCase))
                    masked.Add(vals[i]);
            }
        }
        return masked;
    }

    private static string FormatStringParam(string text, bool mask)
    {
        if (mask) return "'***'";
        var compact = text.Replace('\r', ' ').Replace('\n', ' ');
        if (compact.Length > 80) compact = compact[..80] + "...";
        return $"'{compact}'";
    }

    private static string ExtractTableName(string ddl)
    {
        var match = System.Text.RegularExpressions.Regex.Match(ddl, @"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?`?([A-Za-z0-9_]+)`?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "schema";
    }

    private static Dictionary<string, object?> BuildRowColumns<T>(string table, T item)
    {
        var columns = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in item!.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!property.CanRead || property.Name is "Card_Count" or "Submission_Count") continue;
            var column = ToSnakeCase(property.Name);
            var value = property.GetValue(item);
            if (table == "video_sessions" && property.Name == "Subtitles") { column = "subtitles_json"; value = JsonSerializer.Serialize(value); }
            if (table == "consultations" && property.Name == "Strengths") { column = "strengths_json"; value = JsonSerializer.Serialize(value); }
            if (table == "consultations" && property.Name == "Weaknesses") { column = "weaknesses_json"; value = JsonSerializer.Serialize(value); }
            if (table == "assignments" && property.Name == "Topic_Ids") { column = "topic_ids_json"; value = JsonSerializer.Serialize(value); }
            if (table == "assignments" && property.Name == "Topic_Names") { column = "topic_names_json"; value = JsonSerializer.Serialize(value); }
            if (table == "assignments" && property.Name == "Exam_Structure") { column = "exam_structure_json"; value = JsonSerializer.Serialize(value); }
            if (table == "submissions" && property.Name == "Exam_Answers") { column = "exam_answers_json"; value = JsonSerializer.Serialize(value); }
            if (table == "submissions" && property.Name == "Section_Scores") { column = "section_scores_json"; value = JsonSerializer.Serialize(value); }
            if (table == "submissions" && property.Name == "Exam_Review") { column = "exam_review_json"; value = JsonSerializer.Serialize(value); }
            columns[column] = value;
        }
        if (table == "ai_config") columns["id"] = 1;
        return columns;
    }

    private static void DeserializeJsonColumn(Dictionary<string, object?> row, string jsonCol, string propName)
    {
        if (!row.TryGetValue(jsonCol, out var raw)) return;
        var text = raw?.ToString();
        row.Remove(jsonCol);
        if (!string.IsNullOrWhiteSpace(text))
            row[propName] = JsonNode.Parse(text);
    }

    private static string ToSnakeCase(string value)
    {
        var result = new System.Text.StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsUpper(c) && i > 0 && value[i - 1] != '_') result.Append('_');
            result.Append(char.ToLowerInvariant(c));
        }
        return result.ToString();
    }
}
