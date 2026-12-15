using System.Buffers.Binary;
using System.Data.Common;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using BilingualVocabApi.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BilingualVocabApi.Services;

public sealed class TcpSocketServer : BackgroundService
{
    private const int MaxPacketLength = 4_194_304;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    private readonly JsonDatabase _database;
    private readonly TokenService _tokens;
    private readonly GeminiGenerationService _gemini;
    private readonly ServerLogEventHub _logHub;
    private readonly ILogger<TcpSocketServer> _logger;
    private readonly IPAddress _bindAddress;
    private readonly int _port;
    private TcpListener? _listener;

    public TcpSocketServer(IConfiguration configuration, JsonDatabase database, TokenService tokens, GeminiGenerationService gemini, ServerLogEventHub logHub, ILogger<TcpSocketServer> logger)
    {
        _database = database;
        _tokens = tokens;
        _gemini = gemini;
        _logHub = logHub;
        _logger = logger;
        var host = configuration["TcpServerHost"] ?? "0.0.0.0";
        if (!IPAddress.TryParse(host, out var bindAddress))
            throw new InvalidOperationException($"TcpServerHost must be an IP address, but was '{host}'.");
        _bindAddress = bindAddress;

        _port = int.TryParse(configuration["TcpServerPort"], out var configuredPort) ? configuredPort : 5050;
        if (_port is < 1 or > 65535)
            throw new InvalidOperationException($"TcpServerPort must be between 1 and 65535, but was '{_port}'.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _listener = new TcpListener(_bindAddress, _port);
        _listener.Start();
        _logger.LogInformation("TCP socket server listening on {Address}:{Port}", _bindAddress, _port);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(stoppingToken);
                _ = HandleClientAsync(client, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _listener.Stop();
            _listener = null;
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _listener?.Stop();
        return base.StopAsync(cancellationToken);
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken stoppingToken)
    {
        using (client)
        {
            var remote = client.Client.RemoteEndPoint as IPEndPoint;
            var remoteIp = remote?.Address.ToString() ?? "unknown";
            try
            {
                var stream = client.GetStream();
                var requestBytes = await ReadPacketAsync(stream, stoppingToken);
                var request = JsonSerializer.Deserialize<TcpRequest>(requestBytes, JsonOptions)
                    ?? throw new JsonException("TCP request packet is empty.");
                var operation = request.Operation?.Trim();
                var isMonitorOp = string.Equals(operation, "monitor.snapshot", StringComparison.Ordinal)
                    || string.Equals(operation, "monitor.clear", StringComparison.Ordinal);
                var userEmail = GetString(request.Payload, "email") ?? ResolveUserEmail(request.Token);
                object response;
                bool accepted;
                using var _ = isMonitorOp ? null : ServerLogEventHub.BeginFeatureScope(operation);
                try
                {
                    (response, accepted) = await DispatchAsync(operation, request.Payload, request.Token, stoppingToken);
                    if (!accepted && !isMonitorOp)
                    {
                        _logHub.AddError(
                            "Feature",
                            operation ?? "(missing operation)",
                            "FeatureError",
                            ExtractErrorMessage(response),
                            $"Client: {remoteIp}:{remote?.Port}",
                            remoteIp,
                            userEmail);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException or IOException or DbException or UnauthorizedAccessException
                    || ex is OperationCanceledException && !stoppingToken.IsCancellationRequested)
                {
                    var clientError = ex is DbException or IOException or UnauthorizedAccessException
                        ? "Không lưu được dữ liệu trên server. Kiểm tra kết nối database và quyền ghi dữ liệu."
                        : ex.Message;
                    response = new
                    {
                        success = false,
                        error = clientError
                    };
                    accepted = false;
                    _logHub.AddError(
                        ex is DbException ? "MySQL" : "TCP",
                        operation ?? "(missing operation)",
                        ex.GetType().Name,
                        ex.Message,
                        ex.ToString(),
                        remoteIp,
                        userEmail);
                    _logger.LogWarning(ex, "TCP operation {Operation} failed for client {ClientAddress}:{ClientPort}", operation, remoteIp, remote?.Port);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    response = new
                    {
                        success = false,
                        error = $"Lỗi nội bộ server: {ex.Message}"
                    };
                    accepted = false;
                    _logHub.AddError(
                        "Server",
                        operation ?? "(missing operation)",
                        ex.GetType().Name,
                        ex.Message,
                        ex.ToString(),
                        remoteIp,
                        userEmail);
                    _logger.LogError(ex, "Unexpected error in TCP operation {Operation} from {ClientAddress}:{ClientPort}", operation, remoteIp, remote?.Port);
                }

                if (!isMonitorOp)
                {
                    var isLogin = string.Equals(operation, "auth.login", StringComparison.Ordinal);
                    _database.AddApiLog(new ApiLog
                    {
                        Id = $"tcp-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}"[..24],
                        Timestamp = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "SE Asia Standard Time").ToString("O"),
                        Endpoint = isLogin
                            ? accepted ? "Đăng nhập thành công" : "Đăng nhập thất bại"
                            : operation ?? "(missing operation)",
                        Method = "TCP",
                        Status = accepted ? 1 : 0,
                        User_Email = isLogin ? GetString(request.Payload, "email") : userEmail,
                        Client_Ip = remoteIp
                    });
                }

                await WritePacketAsync(stream, JsonSerializer.SerializeToUtf8Bytes(response, JsonOptions), stoppingToken);
                if (!isMonitorOp)
                {
                    _logger.LogInformation("TCP {Operation} request from {ClientAddress}:{ClientPort} completed with accepted={Accepted}",
                        operation, remoteIp, remote?.Port, accepted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is IOException or SocketException or JsonException)
            {
                _logHub.AddError("TCP", "Packet", ex.GetType().Name, ex.Message, ex.ToString(), remoteIp);
                _logger.LogWarning(ex, "Failed to process TCP packet from {ClientAddress}:{ClientPort}", remoteIp, remote?.Port);
            }
        }
    }

    private async Task<(object Response, bool Accepted)> DispatchAsync(string? operation, JsonElement payload, string? token, CancellationToken cancellationToken)
    {
        if (string.Equals(operation, "monitor.snapshot", StringComparison.Ordinal))
        {
            return (new
            {
                success = true,
                status = "online",
                server_address = _bindAddress.ToString(),
                port = _port,
                logs = _database.GetApiLogs(300),
                error_logs = _logHub.GetErrorLogs(300),
                mysql_logs = _logHub.GetMySqlLogs(300)
            }, true);
        }

        if (string.Equals(operation, "monitor.clear", StringComparison.Ordinal))
        {
            var target = GetString(payload, "target") ?? "all";
            if (target is "errors" or "all") _logHub.ClearErrors();
            if (target is "mysql" or "all") _logHub.ClearMySqlLogs();
            return (new { success = true }, true);
        }

        if (string.Equals(operation, "auth.login", StringComparison.Ordinal))
        {
            var email = GetString(payload, "email");
            var password = GetString(payload, "password");
            if (string.IsNullOrWhiteSpace(email)) return Error("Email không được để trống");
            var storedUser = _database.GetUserByEmail(email);
            if (storedUser is null || !PasswordSecurity.VerifyPassword(password, storedUser.Password)) return Error("Email hoặc mật khẩu không đúng.");
            if (storedUser.Status == "suspended") return Error("Tài khoản đã bị tạm khóa.");
            if (!PasswordSecurity.IsHashed(storedUser.Password) && !string.IsNullOrEmpty(password))
                _database.UpgradePasswordHash(storedUser.Id, password);
            _database.UpdateUser(storedUser.Id, new Dictionary<string, object?> { ["last_active"] = "Vừa mới" });
            var user = _database.GetUser(storedUser.Id)!;
            return (new { success = true, user, token = _tokens.IssueToken(user.Id), features = _database.GetFeatureToggles() }, true);
        }

        if (string.Equals(operation, "auth.register", StringComparison.Ordinal))
        {
            if (!_database.IsFeatureEnabled("student_registration"))
                return Error("Chức năng «Đăng ký tài khoản sinh viên mới» hiện đang bị Quản trị viên tạm tắt.");
            var email = GetString(payload, "email");
            var name = GetString(payload, "name");
            var password = GetString(payload, "password");
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(password))
                return Error("Vui lòng điền đầy đủ email, họ tên và mật khẩu");
            if (_database.GetUserByEmail(email) is not null) return Error("Email này đã được đăng ký");
            var user = _database.AddUser(new User
            {
                Id = $"user-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                Email = email.Trim().ToLowerInvariant(),
                Password = PasswordSecurity.HashPassword(password),
                Name = name.Trim(),
                Role = "student",
                Student_Id = GetString(payload, "student_id"),
                Department = GetString(payload, "department") ?? "Khoa Kiến trúc",
                Expertise = GetString(payload, "expertise"),
                Target_Cefr = GetString(payload, "target_cefr") ?? "B2",
                Status = "active",
                Created_At = DateTime.UtcNow.ToString("O"),
                Last_Active = "Vừa mới"
            });
            return (new { success = true, user, token = _tokens.IssueToken(user.Id) }, true);
        }

        var authenticatedUser = GetAuthenticatedUser(token);
        if (authenticatedUser is null) return Error("Phiên đăng nhập không hợp lệ hoặc tài khoản không có quyền truy cập.");

        if (string.Equals(operation, "features.status", StringComparison.Ordinal))
            return (new { success = true, features = _database.GetFeatureToggles() }, true);

        if (string.Equals(operation, "admin.features.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, features = _database.GetFeatureToggles() }, true)
                : Error("Chỉ Admin mới có quyền xem danh sách chức năng.");

        if (string.Equals(operation, "admin.feature.toggle", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ Admin mới có quyền bật hoặc tắt chức năng.");
            var key = GetString(payload, "key");
            var isEnabled = GetBool(payload, "is_enabled");
            if (string.IsNullOrWhiteSpace(key) || !isEnabled.HasValue)
                return Error("Thiếu mã chức năng hoặc trạng thái bật/tắt.");
            var updated = _database.SetFeatureToggle(key.Trim(), isEnabled.Value);
            return updated is null
                ? Error("Không tìm thấy chức năng cần cập nhật.")
                : (new { success = true, feature = updated, features = _database.GetFeatureToggles() }, true);
        }

        if (!authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase))
        {
            var disabledError = CheckRequiredFeatures(operation);
            if (disabledError is not null)
                return Error(disabledError);
        }

        if (string.Equals(operation, "admin.stats", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, stats = _database.GetAdminStats() }, true)
                : Error("Chỉ Admin mới có quyền thực hiện thao tác này.");

        if (string.Equals(operation, "admin.logs.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, logs = _database.GetApiLogs(100) }, true)
                : Error("Chỉ Admin mới có quyền thực hiện thao tác này.");

        if (string.Equals(operation, "admin.role-activities.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, activities = _database.GetRoleActivities(250) }, true)
                : Error("Chỉ Admin mới có quyền xem hoạt động các vai trò.");

        if (string.Equals(operation, "admin.curriculum.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, topics = _database.GetAdminCurriculumTopics() }, true)
                : Error("Chỉ Admin mới có quyền xem chương trình học.");

        if (string.Equals(operation, "admin.curriculum.update", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ Admin mới có quyền cập nhật chương trình học.");
            if (!payload.TryGetProperty("topics", out var topicsElement) || topicsElement.ValueKind != JsonValueKind.Array)
                return Error("Danh sách chủ đề học không hợp lệ.");
            var receivedTopics = JsonSerializer.Deserialize<List<Topic>>(topicsElement.GetRawText(), JsonOptions)
                ?? throw new JsonException("Curriculum payload is invalid.");
            var topics = receivedTopics
                .Where(topic => topic.Is_Dau_Curriculum)
                .ToList();
            var validLevels = new HashSet<string>(StringComparer.Ordinal) { "A1", "A2", "B1", "B2", "C1", "C2" };
            if (topics.Any(topic => string.IsNullOrWhiteSpace(topic.Id) || string.IsNullOrWhiteSpace(topic.Name)
                || topic.Name.Length > 120 || topic.Level is null || !validLevels.Contains(topic.Level.Trim().ToUpperInvariant())))
                return Error("Mỗi chủ đề chương trình cần có tên và cấp độ CEFR hợp lệ.");
            if (topics.Select(topic => topic.Id).Distinct(StringComparer.Ordinal).Count() != topics.Count
                || topics.Select(topic => topic.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != topics.Count)
                return Error("Mã và tên chủ đề chương trình không được trùng lặp.");
            var existingCurriculumIds = _database.GetAdminCurriculumTopics()
                .Where(topic => topic.Is_Dau_Curriculum)
                .Select(topic => topic.Id)
                .ToHashSet(StringComparer.Ordinal);
            if (topics.Any(topic => _database.GetTopic(topic.Id) is not null && !existingCurriculumIds.Contains(topic.Id)))
                return Error("Không thể thay đổi chủ đề thuộc kho cá nhân của người học.");
            foreach (var topic in topics)
            {
                topic.Name = topic.Name.Trim();
                topic.Level = topic.Level!.Trim().ToUpperInvariant();
            }
            _database.ReplaceDauCurriculum(topics);
            return (new { success = true, topics = _database.GetAdminCurriculumTopics() }, true);
        }

        if (string.Equals(operation, "student.assignments.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("student", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, assignments = _database.GetStudentAssignments(authenticatedUser.Id) }, true)
                : Error("Chỉ sinh viên mới có quyền xem danh sách đề được giao.");

        if (string.Equals(operation, "student.assignment.detail", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("student", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ sinh viên mới có quyền xem chi tiết đề thi.");
            var assignmentId = GetString(payload, "assignment_id");
            var assignment = string.IsNullOrWhiteSpace(assignmentId)
                ? null
                : _database.GetSanitizedAssignmentForStudent(assignmentId, authenticatedUser.Id);
            return assignment is null
                ? Error("Không tìm thấy đề thi đã giao cho sinh viên này.")
                : (new { success = true, assignment }, true);
        }

        if (string.Equals(operation, "users.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase)
                || authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, users = _database.GetUsers() }, true)
                : Error("Quyền truy cập bị từ chối.");

        if (string.Equals(operation, "specialist.assignments.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("specialist", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, assignments = _database.GetAssignmentsForSpecialist() }, true)
                : Error("Chỉ chuyên gia mới có quyền xem danh sách đề kiểm tra chờ duyệt.");

        if (string.Equals(operation, "specialist.assignment.review", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("specialist", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ chuyên gia mới có quyền phê duyệt hoặc từ chối bài kiểm tra.");
            var assignmentId = GetString(payload, "assignment_id");
            var decision = GetString(payload, "decision")?.Trim().ToLowerInvariant();
            var rejectionReason = GetString(payload, "rejection_reason")?.Trim();
            if (string.IsNullOrWhiteSpace(assignmentId)) return Error("Thiếu mã bài kiểm tra.");
            if (decision is not ("approved" or "rejected"))
                return Error("Quyết định phải là approved (đồng ý) hoặc rejected (từ chối).");
            if (decision == "rejected" && string.IsNullOrWhiteSpace(rejectionReason))
                return Error("Vui lòng nhập lý do từ chối bài kiểm tra.");
            var assignment = _database.GetAssignment(assignmentId);
            if (assignment is null || (assignment.Status != "published" && !string.IsNullOrWhiteSpace(assignment.Status)))
                return Error("Không tìm thấy bài kiểm tra đã giao cho sinh viên.");
            var updated = _database.ReviewAssignmentApproval(assignment.Id, decision, rejectionReason, authenticatedUser.Name);
            return updated is null
                ? Error("Không cập nhật được trạng thái duyệt bài kiểm tra.")
                : (new { success = true, assignment = updated }, true);
        }

        if (string.Equals(operation, "expert.students.progress", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase)
                || authenticatedUser.Role.Equals("specialist", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, students = _database.GetStudentProgress() }, true)
                : Error("Chỉ giảng viên hoặc chuyên gia mới có quyền xem tiến độ sinh viên.");

        if (string.Equals(operation, "expert.consultations.list", StringComparison.Ordinal))
        {
            var isExpert = authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase);
            var isSpecialist = authenticatedUser.Role.Equals("specialist", StringComparison.OrdinalIgnoreCase);
            if (!isExpert && !isSpecialist)
                return Error("Chỉ giảng viên hoặc chuyên gia mới có quyền xem lịch sử tư vấn.");
            var studentId = GetString(payload, "student_id");
            if (string.IsNullOrWhiteSpace(studentId)
                || _database.GetUser(studentId) is not { Role: "student", Status: "active" })
                return Error("Không tìm thấy sinh viên đang hoạt động.");
            var consultations = _database.GetConsultations(studentId)
                .Where(consultation => isSpecialist || consultation.Expert_Id == authenticatedUser.Id)
                .ToList();
            return (new { success = true, consultations }, true);
        }

        if (string.Equals(operation, "student.consultations.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("student", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, consultations = _database.GetConsultations(authenticatedUser.Id) }, true)
                : Error("Chỉ sinh viên mới có quyền xem tư vấn của mình.");

        if (string.Equals(operation, "expert.consultation.create", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase)
                && !authenticatedUser.Role.Equals("specialist", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên hoặc chuyên gia mới có quyền gửi tư vấn.");
            var studentId = GetString(payload, "student_id");
            var student = string.IsNullOrWhiteSpace(studentId) ? null : _database.GetUser(studentId);
            if (student is not { Role: "student", Status: "active" })
                return Error("Không tìm thấy sinh viên đang hoạt động.");
            var currentLevel = GetString(payload, "current_level")?.Trim().ToUpperInvariant();
            var recommendedLevel = GetString(payload, "recommended_level")?.Trim().ToUpperInvariant();
            var advice = GetString(payload, "advice")?.Trim();
            var studyPlan = GetString(payload, "study_plan")?.Trim();
            if (!IsValidCefrLevel(currentLevel) || !IsValidCefrLevel(recommendedLevel))
                return Error("Cấp độ CEFR không hợp lệ.");
            if (string.IsNullOrWhiteSpace(advice)) return Error("Vui lòng nhập nhận xét và lời khuyên học tập.");
            if (string.IsNullOrWhiteSpace(studyPlan)) return Error("Vui lòng nhập kế hoạch học tập đề xuất.");
            var consultation = _database.AddConsultation(new Consultation
            {
                Id = $"consult-{Guid.NewGuid():N}",
                Expert_Id = authenticatedUser.Id,
                Expert_Name = authenticatedUser.Name,
                Student_Id = student.Id,
                Student_Name = student.Name,
                Current_Level = currentLevel!,
                Recommended_Level = recommendedLevel!,
                Advice = advice,
                Study_Plan = studyPlan,
                Strengths = GetStringList(payload, "strengths"),
                Weaknesses = GetStringList(payload, "weaknesses"),
                Created_At = DateTime.UtcNow.ToString("O")
            });
            return (new { success = true, consultation }, true);
        }

        if (string.Equals(operation, "expert.submissions.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, submissions = _database.GetSubmissionsForExpert(authenticatedUser.Id) }, true)
                : Error("Chỉ giảng viên mới có quyền xem danh sách bài nộp.");

        if (string.Equals(operation, "expert.submission.grade", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền chấm bài.");
            var submissionId = GetString(payload, "submission_id");
            var score = GetDouble(payload, "score");
            var feedback = GetString(payload, "feedback")?.Trim();
            var assessedLevel = GetString(payload, "assessed_level")?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(submissionId)) return Error("Thiếu mã bài nộp.");
            if (!score.HasValue || !double.IsFinite(score.Value) || score.Value is < 0 or > 10)
                return Error("Điểm số phải thuộc thang điểm 0 đến 10.");
            if (string.IsNullOrWhiteSpace(feedback)) return Error("Vui lòng nhập nhận xét trước khi lưu điểm.");
            if (assessedLevel is not ("A1" or "A2" or "B1" or "B2" or "C1" or "C2"))
                return Error("Cấp độ CEFR không hợp lệ.");
            var submission = _database.GetSubmission(submissionId);
            if (submission is null || _database.GetAssignment(submission.Assignment_Id)?.Expert_Id != authenticatedUser.Id)
                return Error("Không tìm thấy bài nộp thuộc đề thi của giảng viên này.");
            var gradedSubmission = _database.GradeSubmission(submissionId, score.Value, feedback, authenticatedUser.Name, assessedLevel);
            return gradedSubmission is null
                ? Error("Không lưu được kết quả chấm bài.")
                : (new { success = true, submission = gradedSubmission }, true);
        }

        if (string.Equals(operation, "expert.student.topics", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền xem chủ đề của sinh viên.");
            var studentId = GetString(payload, "student_id");
            var student = string.IsNullOrWhiteSpace(studentId) ? null : _database.GetUser(studentId);
            if (student is not { Role: "student", Status: "active" }) return Error("Không tìm thấy sinh viên đang hoạt động.");
            return (new { success = true, topics = _database.GetTopicsForUser(student.Id) }, true);
        }

        if (string.Equals(operation, "expert.assignments.list", StringComparison.Ordinal))
            return authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase)
                ? (new { success = true, assignments = _database.GetAssignments(authenticatedUser.Id) }, true)
                : Error("Chỉ giảng viên mới có quyền xem danh sách bài tập.");

        if (string.Equals(operation, "expert.assignment.create", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền tạo bài tập.");
            var create = JsonSerializer.Deserialize<AssignmentCreateDto>(payload.GetRawText(), JsonOptions)
                ?? throw new JsonException("Assignment payload is invalid.");
            if (string.IsNullOrWhiteSpace(create.Title) || string.IsNullOrWhiteSpace(create.Content))
                return Error("Tiêu đề và nội dung bài tập không được để trống.");
            if (create.Skill is not ("reading" or "listening")) return Error("Kỹ năng chỉ hỗ trợ reading hoặc listening.");
            if (create.Target_Level is not ("A1" or "A2" or "B1" or "B2" or "C1" or "C2")) return Error("Cấp độ CEFR không hợp lệ.");
            if (create.Duration_Minutes is < 1 or > 300) return Error("Thời gian làm bài phải từ 1 đến 300 phút.");
            if (!string.IsNullOrWhiteSpace(create.Target_Student_Id))
            {
                var targetStudent = _database.GetUser(create.Target_Student_Id);
                if (targetStudent is not { Role: "student", Status: "active" }) return Error("Không tìm thấy sinh viên được giao bài.");
                create.Target_Student_Name = targetStudent.Name;
            }
            var assignment = new Assignment
            {
                Id = $"assign-{Guid.NewGuid():N}",
                Expert_Id = authenticatedUser.Id,
                Expert_Name = authenticatedUser.Name,
                Title = create.Title.Trim(),
                Skill = create.Skill,
                Target_Level = create.Target_Level,
                Duration_Minutes = create.Duration_Minutes,
                Content = create.Content.Trim(),
                Instructions = create.Instructions.Trim(),
                Reference_Media_Url = create.Reference_Media_Url,
                Due_Date = create.Due_Date,
                Max_Score = create.Max_Score > 0 ? create.Max_Score : 10.0,
                Reading_Quiz = create.Reading_Quiz,
                Target_Student_Id = create.Target_Student_Id,
                Target_Student_Name = create.Target_Student_Name,
                Topic_Ids = create.Topic_Ids,
                Topic_Names = create.Topic_Names,
                Status = "draft",
                Approval_Status = "pending"
            };
            return (new { success = true, assignment = _database.AddAssignment(assignment) }, true);
        }

        if (string.Equals(operation, "expert.assignment.update", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền cập nhật bài tập.");
            var assignmentId = GetString(payload, "assignment_id");
            var assignment = string.IsNullOrWhiteSpace(assignmentId) ? null : _database.GetAssignment(assignmentId);
            if (assignment is null || assignment.Expert_Id != authenticatedUser.Id) return Error("Không tìm thấy bài tập của giảng viên.");
            var updates = JsonSerializer.Deserialize<AssignmentUpdateDto>(payload.GetRawText(), JsonOptions)
                ?? throw new JsonException("Assignment update payload is invalid.");
            var updated = _database.UpdateAssignment(assignment.Id, updates);
            return updated is null ? Error("Không cập nhật được bài tập.") : (new { success = true, assignment = updated }, true);
        }

        if (string.Equals(operation, "expert.assignment.delete", StringComparison.Ordinal)
            || string.Equals(operation, "expert.assignment.publish", StringComparison.Ordinal)
            || string.Equals(operation, "expert.assignment.show-answers", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền thay đổi bài tập.");
            var assignmentId = GetString(payload, "assignment_id");
            var assignment = string.IsNullOrWhiteSpace(assignmentId) ? null : _database.GetAssignment(assignmentId);
            if (assignment is null || assignment.Expert_Id != authenticatedUser.Id) return Error("Không tìm thấy bài tập của giảng viên.");
            if (string.Equals(operation, "expert.assignment.delete", StringComparison.Ordinal))
                return _database.DeleteAssignment(assignment.Id) ? (new { success = true }, true) : Error("Xóa bài tập thất bại.");
            if (string.Equals(operation, "expert.assignment.publish", StringComparison.Ordinal))
                return _database.PublishAssignment(assignment.Id) is { } published
                    ? (new { success = true, assignment = published }, true)
                    : Error("Giao bài tập thất bại.");
            var showAnswers = GetBool(payload, "show_answers");
            if (!showAnswers.HasValue) return Error("Thiếu trạng thái hiển thị đáp án.");
            return _database.SetShowAnswers(assignment.Id, showAnswers.Value) is { } updated
                ? (new { success = true, assignment = updated }, true)
                : Error("Không cập nhật được trạng thái đáp án.");
        }

        if (string.Equals(operation, "expert.assignment.generate-draft", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền tạo bản nháp bài tập.");
            var topic = GetString(payload, "topic") ?? string.Empty;
            var skill = GetString(payload, "skill") ?? string.Empty;
            var cefrLevel = GetString(payload, "cefr_level") ?? string.Empty;
            var questionCount = GetInt(payload, "question_count") ?? 4;
            var draft = await _gemini.GenerateSkillAssignmentAsync(topic, skill, cefrLevel, questionCount, cancellationToken);
            return (new { success = true, draft }, true);
        }

        if (string.Equals(operation, "expert.exam.save", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền lưu hoặc giao đề thi.");
            var create = JsonSerializer.Deserialize<AssignmentCreateDto>(payload.GetRawText(), JsonOptions)
                ?? throw new JsonException("Exam assignment payload is invalid.");
            if (create.Exam_Structure is null || create.Exam_Structure.Sections.Count == 0)
                return Error("Đề thi chưa có cấu trúc câu hỏi để lưu.");
            if (create.Status is not ("draft" or "published")) return Error("Trạng thái đề thi không hợp lệ.");
            var student = string.IsNullOrWhiteSpace(create.Target_Student_Id) ? null : _database.GetUser(create.Target_Student_Id);
            if (student is not { Role: "student", Status: "active" }) return Error("Không tìm thấy sinh viên được giao đề.");
            foreach (var topicId in create.Topic_Ids)
            {
                if (_database.GetTopicForUser(topicId, student.Id) is null)
                    return Error("Một hoặc nhiều chủ đề không thuộc sinh viên đã chọn.");
            }
            var assignment = new Assignment
            {
                Id = $"exam-{Guid.NewGuid():N}",
                Expert_Id = authenticatedUser.Id,
                Expert_Name = authenticatedUser.Name,
                Title = string.IsNullOrWhiteSpace(create.Title) ? create.Exam_Structure.Exam_Title : create.Title.Trim(),
                Skill = "exam",
                Target_Level = create.Target_Level,
                Duration_Minutes = create.Duration_Minutes,
                Due_Date = create.Due_Date,
                Target_Student_Id = student.Id,
                Target_Student_Name = student.Name,
                Topic_Ids = create.Topic_Ids,
                Topic_Names = create.Topic_Names,
                Status = create.Status,
                Show_Answers = create.Show_Answers,
                Exam_Structure = create.Exam_Structure,
                Max_Score = create.Exam_Structure.Total_Score,
                Approval_Status = "pending"
            };
            return (new { success = true, assignment = _database.AddAssignment(assignment) }, true);
        }

        if (string.Equals(operation, "expert.exam.generate", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("expert", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ giảng viên mới có quyền sinh đề thi.");
            var request = JsonSerializer.Deserialize<ExamGenerationRequestDto>(payload.GetRawText(), JsonOptions)
                ?? throw new JsonException("Exam request payload is invalid.");
            var student = _database.GetUser(request.Student_Id);
            if (student is not { Role: "student", Status: "active" }) return Error("Không tìm thấy sinh viên đang hoạt động.");
            var studentTopics = _database.GetTopicsForUser(student.Id);
            var studentTopicIds = studentTopics.Select(topic => topic.Id).ToHashSet(StringComparer.Ordinal);
            if (request.Topic_Ids.Any(topicId => !studentTopicIds.Contains(topicId)))
                return Error("Một hoặc nhiều chủ đề không thuộc sinh viên đã chọn.");
            var topicNames = studentTopics.Select(topic => topic.Name).ToList();
            if (!string.IsNullOrWhiteSpace(request.Custom_Topic)) topicNames.Add(request.Custom_Topic.Trim());
            var vocabulary = studentTopics
                .SelectMany(topic => _database.GetCardsByTopic(topic.Id))
                .Where(card => !string.IsNullOrWhiteSpace(card.Word_En))
                .Select(card => $"{card.Word_En} — {card.Meaning_Vi}; example: {card.Example_En} ({card.Example_Meaning_Vi})")
                .ToList();
            var exam = await _gemini.GenerateExamAsync(request, student, topicNames, vocabulary, cancellationToken);
            return (new { success = true, exam_structure = exam }, true);
        }

        if (string.Equals(operation, "admin.user.update", StringComparison.Ordinal))
        {
            if (!authenticatedUser.Role.Equals("admin", StringComparison.OrdinalIgnoreCase))
                return Error("Chỉ Admin mới được chỉnh sửa tài khoản.");
            var userId = GetString(payload, "user_id");
            var role = GetString(payload, "role");
            var status = GetString(payload, "status");
            var target = string.IsNullOrWhiteSpace(userId) ? null : _database.GetUser(userId);
            if (target is null) return Error("Không tìm thấy người dùng.");
            if (target.Id == "user-admin-root" || target.Email.Equals("admin@123", StringComparison.OrdinalIgnoreCase))
                return Error("Không thể thay đổi tài khoản quản trị cố định.");
            if (role is not null && role is not ("student" or "expert" or "specialist"))
                return Error("Vai trò chỉ có thể là student, expert hoặc specialist.");
            var updates = new Dictionary<string, object?>();
            if (role is not null) updates["role"] = role;
            if (status is not null) updates["status"] = status;
            var updated = _database.UpdateUser(userId!, updates);
            return updated is null ? Error("Không tìm thấy người dùng.") : (new { success = true, user = updated }, true);
        }

        if (!authenticatedUser.Role.Equals("student", StringComparison.OrdinalIgnoreCase))
            return Error("Thao tác này chỉ dành cho tài khoản student.");

        switch (operation)
        {
            case "student.submissions.list":
                return (new { success = true, submissions = _database.GetSubmissionsForStudent(authenticatedUser.Id) }, true);
            case "student.exam.submit":
            {
                var submissionRequest = JsonSerializer.Deserialize<ExamSubmissionDto>(payload.GetRawText(), JsonOptions)
                    ?? throw new JsonException("Exam submission payload is invalid.");
                if (string.IsNullOrWhiteSpace(submissionRequest.Assignment_Id))
                    return Error("Thiếu mã đề thi.");
                var accessibleAssignment = _database.GetSanitizedAssignmentForStudent(submissionRequest.Assignment_Id, authenticatedUser.Id);
                if (accessibleAssignment is null)
                    return Error("Không tìm thấy đề thi đã giao cho sinh viên này.");
                var assignment = _database.GetAssignment(submissionRequest.Assignment_Id);
                if (assignment?.Exam_Structure is null)
                    return Error("Đề thi không có cấu trúc câu hỏi để chấm.");

                var submission = _database.AddExamSubmissionOnce(new Submission
                {
                    Id = $"submission-{Guid.NewGuid():N}",
                    Assignment_Id = assignment.Id,
                    Assignment_Title = assignment.Title,
                    Skill = "exam",
                    Student_Id = authenticatedUser.Id,
                    Student_Name = authenticatedUser.Name,
                    Student_Code = authenticatedUser.Student_Id,
                    Student_Department = authenticatedUser.Department,
                    Content = "Bài thi trắc nghiệm đã nộp.",
                    Duration_Spent = submissionRequest.Duration_Spent,
                    Exam_Answers = submissionRequest.Answers.Select(answer => new StudentExamAnswer
                    {
                        Section_Id = answer.Section_Id,
                        Question_Number = answer.Question_Number,
                        Selected_Answer = answer.Selected_Answer ?? string.Empty
                    }).ToList()
                });
                if (submission is null)
                    return Error("Bạn đã làm bài thi này rồi. Hãy xem điểm của mình.");
                return (new
                {
                    success = true,
                    submission = _database.GetSanitizedSubmissionForStudent(submission.Id, authenticatedUser.Id)
                }, true);
            }
            case "vocab.topics.list":
                return (new { success = true, topics = _database.GetTopicsForUser(authenticatedUser.Id) }, true);
            case "vocab.topic.create":
            {
                var name = GetString(payload, "name")?.Trim();
                var level = GetString(payload, "level")?.Trim().ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(name) || name.Length > 80)
                    return Error("Tên chủ đề phải có từ 1 đến 80 ký tự.");
                if (_database.GetTopicsForUser(authenticatedUser.Id).Any(topic => topic.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    return Error("Tên chủ đề đã tồn tại. Hãy chọn tên khác.");
                if (level is null || !new[] { "A1", "A2", "B1", "B2", "C1", "C2" }.Contains(level))
                    return Error("Vui lòng chọn cấp CEFR từ A1 đến C2.");
                var generatedCards = await _gemini.GenerateFlashcardsAsync(name, level, Array.Empty<string>(), 15, cancellationToken);
                var topic = new Topic
                {
                    Id = $"topic-{Guid.NewGuid():N}",
                    Owner_User_Id = authenticatedUser.Id,
                    Name = name,
                    Level = level,
                    Created_At = DateTime.UtcNow.ToString("O")
                };
                _database.AddTopic(topic);
                var cards = generatedCards.Select(card => ToVocabCard(card, topic.Id, level)).ToList();
                _database.AddCards(cards);
                _database.UpdateTopicCardCount(topic.Id);
                return (new { success = true, topic = _database.GetTopic(topic.Id) }, true);
            }
            case "vocab.cards.generate":
            {
                var topicId = GetString(payload, "topic_id");
                var topic = string.IsNullOrWhiteSpace(topicId) ? null : _database.GetTopicForUser(topicId, authenticatedUser.Id);
                if (topic is null) return Error("Không tìm thấy chủ đề hoặc bạn không có quyền.");
                var existingCards = _database.GetCardsByTopic(topic.Id);
                var existingWords = existingCards.Select(card => card.Word_En).ToList();
                var generatedCards = await _gemini.GenerateFlashcardsAsync(topic.Name, topic.Level ?? "B1", existingWords, 15, cancellationToken);
                var cards = generatedCards.Select(card => ToVocabCard(card, topic.Id, topic.Level ?? "B1")).ToList();
                _database.AddCards(cards);
                _database.UpdateTopicCardCount(topic.Id);
                return (new { success = true, topic = _database.GetTopic(topic.Id), new_cards = cards, total_cards = existingCards.Count + cards.Count }, true);
            }
            case "vocab.cards.list":
            {
                var topicId = GetString(payload, "topic_id");
                if (string.IsNullOrWhiteSpace(topicId) || _database.GetTopicForUser(topicId, authenticatedUser.Id) is null)
                    return Error("Không tìm thấy chủ đề hoặc bạn không có quyền.");
                return (new { success = true, cards = _database.GetCardsByTopic(topicId) }, true);
            }
            case "vocab.topic.delete":
            {
                var topicId = GetString(payload, "topic_id");
                if (string.IsNullOrWhiteSpace(topicId) || _database.GetTopicForUser(topicId, authenticatedUser.Id) is null)
                    return Error("Không tìm thấy chủ đề hoặc bạn không có quyền.");
                _database.DeleteTopic(topicId);
                return (new { success = true }, true);
            }
            case "vocab.card.toggle-learned":
            {
                var cardId = GetString(payload, "card_id");
                if (string.IsNullOrWhiteSpace(cardId) || !_database.IsCardOwnedByUser(cardId, authenticatedUser.Id))
                    return Error("Không tìm thấy thẻ hoặc bạn không có quyền.");
                return _database.ToggleCardLearned(cardId) is { } card
                    ? (new { success = true, card }, true)
                    : Error("Không tìm thấy thẻ.");
            }
            case "vocab.card.review":
            {
                var cardId = GetString(payload, "card_id");
                if (string.IsNullOrWhiteSpace(cardId) || !_database.IsCardOwnedByUser(cardId, authenticatedUser.Id))
                    return Error("Không tìm thấy thẻ hoặc bạn không có quyền.");
                var card = _database.UpdateCardReview(cardId,
                    GetBool(payload, "learned"), GetString(payload, "note"), GetInt(payload, "review_count"),
                    GetString(payload, "last_reviewed_at"), GetString(payload, "next_review_at"),
                    GetInt(payload, "interval_days"), GetDouble(payload, "ease_factor"));
                return card is null ? Error("Không tìm thấy thẻ.") : (new { success = true, card }, true);
            }
            default:
                return Error("Unsupported TCP operation.");
        }
    }

    private static VocabCard ToVocabCard(GeneratedVocabCard generated, string topicId, string level) => new()
    {
        Id = $"card-{Guid.NewGuid():N}",
        Topic_Id = topicId,
        Word_En = generated.Word_En.Trim(),
        Ipa_En = generated.Ipa_En?.Trim(),
        Meaning_Vi = generated.Meaning_Vi.Trim(),
        Example_En = generated.Example_En.Trim(),
        Example_Meaning_Vi = generated.Example_Meaning_Vi.Trim(),
        Difficulty = string.IsNullOrWhiteSpace(generated.Difficulty) ? level : generated.Difficulty.Trim().ToUpperInvariant()
    };

    private string? CheckRequiredFeatures(string? operation)
    {
        var keys = operation switch
        {
            "vocab.topics.list" or "vocab.cards.list" or "vocab.topic.delete" or "vocab.card.toggle-learned" or "vocab.card.review"
                => new[] { "vocab_flashcards" },
            "vocab.topic.create" or "vocab.cards.generate"
                => new[] { "vocab_flashcards", "ai_generation" },
            "student.assignments.list" or "student.assignment.detail" or "student.exam.submit" or "student.submissions.list"
                => new[] { "student_exams" },
            "expert.exam.generate" or "expert.assignment.generate-draft"
                => new[] { "expert_management", "ai_generation" },
            "expert.assignments.list" or "expert.assignment.create" or "expert.assignment.update" or "expert.assignment.delete"
                or "expert.assignment.publish" or "expert.assignment.show-answers" or "expert.exam.save"
                or "expert.submissions.list" or "expert.submission.grade"
                => new[] { "expert_management" },
            "specialist.assignments.list" or "specialist.assignment.review"
                => new[] { "specialist_review" },
            "expert.consultations.list" or "expert.consultation.create" or "student.consultations.list"
                => new[] { "student_consultation" },
            _ => Array.Empty<string>()
        };

        foreach (var key in keys)
        {
            var feature = _database.GetFeatureToggle(key);
            if (feature is { Is_Enabled: false })
                return $"Chức năng «{feature.Name}» hiện đang bị Quản trị viên tạm tắt.";
        }
        return null;
    }

    private User? GetAuthenticatedUser(string? token)
    {
        if (!_tokens.TryValidateToken(token, out var userId)) return null;
        var user = _database.GetUser(userId);
        return user is { Status: "active" } ? user : null;
    }

    private string? ResolveUserEmail(string? token) =>
        _tokens.TryValidateToken(token, out var userId) ? _database.GetUser(userId)?.Email : null;

    private static string ExtractErrorMessage(object response)
    {
        var prop = response.GetType().GetProperty("error");
        return prop?.GetValue(response)?.ToString() ?? "Yêu cầu bị từ chối.";
    }

    private static (object Response, bool Accepted) Error(string message) =>
        (new { success = false, error = message }, false);

    private static string? GetString(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? GetBool(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static int? GetInt(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) && value.TryGetInt32(out var result)
            ? result
            : null;

    private static double? GetDouble(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) && value.TryGetDouble(out var result)
            ? result
            : null;

    private static List<string> GetStringList(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object
        && payload.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()?.Trim())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item!)
                .ToList()
            : new List<string>();

    private static bool IsValidCefrLevel(string? level) =>
        level is "A1" or "A2" or "B1" or "B2" or "C1" or "C2";

    private static async Task<byte[]> ReadPacketAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < 1 or > MaxPacketLength)
            throw new IOException($"TCP packet length {length} is outside the permitted range.");

        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken);
        return payload;
    }

    private static async Task WritePacketAsync(NetworkStream stream, byte[] payload, CancellationToken cancellationToken)
    {
        if (payload.Length > MaxPacketLength)
            throw new IOException($"TCP response length {payload.Length} exceeds the permitted limit.");

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    private sealed class TcpRequest
    {
        public string? Operation { get; set; }
        public string? Token { get; set; }
        public JsonElement Payload { get; set; }
    }
}
