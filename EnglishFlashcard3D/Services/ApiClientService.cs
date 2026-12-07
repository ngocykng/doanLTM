using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using EnglishFlashcard3D.Models;

namespace EnglishFlashcard3D.Services;

public class ApiClientService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    public Uri? BaseAddress => _httpClient.BaseAddress;
    public string? CurrentToken { get; private set; }
    public string? CurrentUserId { get; private set; }

    public ApiClientService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient
        {
            BaseAddress = new Uri(ResolveBaseUrl()),
            Timeout = TimeSpan.FromSeconds(45)
        };
    }

    public static string ResolveBaseUrl()
    {
        var envUrl = Environment.GetEnvironmentVariable("LTM_API_BASE_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
            return EnsureTrailingSlash(envUrl);

        foreach (var root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var configPath = Path.Combine(root, "appsettings.json");
            if (!File.Exists(configPath)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
                if (doc.RootElement.TryGetProperty("ApiBaseUrl", out var urlEl))
                {
                    var configured = urlEl.GetString();
                    if (!string.IsNullOrWhiteSpace(configured))
                        return EnsureTrailingSlash(configured);
                }
            }
            catch { }
        }

        return "http://localhost:5046/";
    }

    private static string EnsureTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";

    public void SetAuthSession(string? token, string? userId)
    {
        CurrentToken = token;
        CurrentUserId = userId;
        _httpClient.DefaultRequestHeaders.Remove("Authorization");
        _httpClient.DefaultRequestHeaders.Remove("x-user-id");
        if (!string.IsNullOrWhiteSpace(token))
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {token}");
        if (!string.IsNullOrWhiteSpace(userId))
            _httpClient.DefaultRequestHeaders.Add("x-user-id", userId);
    }

    public void ClearAuthSession()
    {
        CurrentToken = null;
        CurrentUserId = null;
        _httpClient.DefaultRequestHeaders.Remove("Authorization");
        _httpClient.DefaultRequestHeaders.Remove("x-user-id");
    }

    public async Task<LoginResponse?> LoginAsync(string email, string password)
    {
        var payload = JsonSerializer.Serialize(new { email, password });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/auth/login", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<LoginResponse>(json, JsonOptions);
        if (result?.Success == true && result.User is not null)
        {
            SetAuthSession(result.Token, result.User.Id);
        }
        return result;
    }

    public async Task<LoginResponse?> RegisterAsync(string name, string email, string password)
    {
        var payload = JsonSerializer.Serialize(new { name, email, password });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/auth/register", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        var result = JsonSerializer.Deserialize<LoginResponse>(json, JsonOptions);
        if (result?.Success == true && result.User is not null)
        {
            SetAuthSession(result.Token, result.User.Id);
        }
        return result;
    }

    public async Task<List<TopicDeck>> GetTopicsAsync(string userId)
    {
        var json = await _httpClient.GetStringAsync($"api/vocab/topics?user_id={Uri.EscapeDataString(userId)}");
        var response = JsonSerializer.Deserialize<TopicsResponse>(json, JsonOptions);
        if (response is null) throw new JsonException("API không trả về danh sách chủ đề hợp lệ.");

        return response.Topics.Select(t => new TopicDeck
        {
            Id = t.Id,
            Name = t.Name,
            Level = t.Level,
            CardCount = t.CardCount
        }).ToList();
    }

    public async Task<TopicDeck?> GenerateTopicAsync(string topicName, string level, string userId)
    {
        var payload = JsonSerializer.Serialize(new { topic = topicName, level, user_id = userId });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/vocab/generate", content);
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            var message = $"API từ vựng trả về HTTP {(int)response.StatusCode}.";
            try
            {
                using var error = JsonDocument.Parse(json);
                if (error.RootElement.TryGetProperty("error", out var detail)) message = detail.GetString() ?? message;
            }
            catch (JsonException) { }
            throw new HttpRequestException(message);
        }
        var model = JsonSerializer.Deserialize<GenerateTopicResponse>(json, JsonOptions);
        if (model?.Topic is null) return null;

        return new TopicDeck
        {
            Id = model.Topic.Id,
            Name = model.Topic.Name,
            Level = model.Topic.Level,
            CardCount = model.Topic.CardCount
        };
    }

    public async Task<GenerateBatchResponse> GenerateBatchAsync(string topicId, string userId)
    {
        var payload = JsonSerializer.Serialize(new { topic_id = topicId, user_id = userId });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/vocab/generate-batch", content);
        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(ReadErrorMessage(json, $"API trả về HTTP {(int)response.StatusCode}."));

        return JsonSerializer.Deserialize<GenerateBatchResponse>(json, JsonOptions)
            ?? throw new JsonException("API không trả về kết quả sinh từ hợp lệ.");
    }

    public async Task<bool> DeleteTopicAsync(string topicId, string userId)
    {
        var response = await _httpClient.DeleteAsync(
            $"api/vocab/{Uri.EscapeDataString(topicId)}?user_id={Uri.EscapeDataString(userId)}");
        return response.IsSuccessStatusCode;
    }

    public async Task<List<EnglishFlashcard>> GetTopicCardsAsync(string topicId, string userId)
    {
        var json = await _httpClient.GetStringAsync($"api/vocab/{Uri.EscapeDataString(topicId)}?user_id={Uri.EscapeDataString(userId)}");
        var response = JsonSerializer.Deserialize<TopicCardsResponse>(json, JsonOptions);
        if (response is null) return new List<EnglishFlashcard>();

        return response.Cards.Select(c => new EnglishFlashcard
        {
            Id = c.Id,
            Word = c.Word_En,
            Phonetic = c.Ipa_En ?? string.Empty,
            MeaningVi = c.Meaning_Vi,
            ExampleEn = c.Example_En,
            ExampleVi = c.Example_Meaning_Vi,
            PartOfSpeech = c.Difficulty ?? string.Empty,
            IsMastered = c.Learned,
            Note = c.Note ?? string.Empty,
            ReviewCount = c.Review_Count,
            LastReviewedAt = DateTime.TryParse(c.Last_Reviewed_At, out var lra) ? lra : null,
            NextReviewAt = DateTime.TryParse(c.Next_Review_At, out var nra) ? nra : null,
            IntervalDays = c.Interval_Days,
            EaseFactor = c.Ease_Factor > 0 ? c.Ease_Factor : 2.5
        }).ToList();
    }

    public async Task<bool> MarkCardLearnedAsync(string cardId, string userId)
    {
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");
        var response = await _httpClient.PatchAsync($"api/vocab/cards/{cardId}/learned?user_id={Uri.EscapeDataString(userId)}", content);
        if (!response.IsSuccessStatusCode)
        {
            response = await _httpClient.PostAsync($"api/vocab/cards/{cardId}/toggle-learned?user_id={Uri.EscapeDataString(userId)}", content);
        }
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateCardReviewAsync(EnglishFlashcard card, string userId)
    {
        var payload = JsonSerializer.Serialize(new
        {
            learned = card.IsMastered,
            note = card.Note ?? string.Empty,
            review_count = card.ReviewCount,
            last_reviewed_at = card.LastReviewedAt?.ToUniversalTime().ToString("O"),
            next_review_at = card.NextReviewAt?.ToUniversalTime().ToString("O"),
            interval_days = card.IntervalDays,
            ease_factor = card.EaseFactor
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PutAsync($"api/vocab/cards/{Uri.EscapeDataString(card.Id)}/review?user_id={Uri.EscapeDataString(userId)}", content);
        return response.IsSuccessStatusCode;
    }

    private static string ReadErrorMessage(string json, string fallback)
    {
        try
        {
            using var error = JsonDocument.Parse(json);
            return error.RootElement.TryGetProperty("error", out var detail)
                ? detail.GetString() ?? fallback
                : fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    public async Task<List<ApiAssignment>> GetStudentAssignmentsAsync()
    {
        var json = await _httpClient.GetStringAsync("api/student/assignments");
        var response = JsonSerializer.Deserialize<AssignmentsResponse>(json, JsonOptions);
        return response?.Assignments ?? new List<ApiAssignment>();
    }

    public async Task<List<ApiAssignment>> GetExpertAssignmentsAsync(string? expertId = null)
    {
        var url = string.IsNullOrWhiteSpace(expertId) ? "api/expert/assignments" : $"api/expert/assignments?expert_id={Uri.EscapeDataString(expertId)}";
        var json = await _httpClient.GetStringAsync(url);
        return JsonSerializer.Deserialize<AssignmentsResponse>(json, JsonOptions)?.Assignments ?? new();
    }

    public async Task<bool> CreateAssignmentAsync(string title, string skill, string level, int durationMinutes, string contentText, string instructions, string dueDate, double maxScore = 10.0, string? readingQuiz = null, string? referenceMediaUrl = null, List<string>? topicNames = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            title,
            skill,
            target_level = level,
            duration_minutes = durationMinutes,
            content = contentText,
            instructions,
            reference_media_url = referenceMediaUrl,
            due_date = dueDate,
            max_score = maxScore,
            reading_quiz = readingQuiz,
            topic_names = topicNames ?? new List<string>()
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/expert/assignments", content);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateAssignmentAsync(string id, string title, string skill, string level, int durationMinutes, string contentText, string instructions, string dueDate, double maxScore = 10.0, string? readingQuiz = null, string? referenceMediaUrl = null, List<string>? topicNames = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            title,
            skill,
            target_level = level,
            duration_minutes = durationMinutes,
            content = contentText,
            instructions,
            reference_media_url = referenceMediaUrl,
            due_date = dueDate,
            max_score = maxScore,
            reading_quiz = readingQuiz,
            topic_names = topicNames ?? new List<string>()
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PutAsync($"api/expert/assignments/{Uri.EscapeDataString(id)}", content);
        return response.IsSuccessStatusCode;
    }

    public async Task<SkillAssignmentDraftDto?> GenerateSkillAssignmentAsync(string topic, string skill, string cefrLevel, int questionCount = 4)
    {
        var payload = JsonSerializer.Serialize(new
        {
            topic,
            skill,
            cefr_level = cefrLevel,
            question_count = questionCount
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/expert/assignments/generate-skill", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<GenerateSkillAssignmentResponse>(json, JsonOptions)?.Draft;
    }

    public async Task<bool> DeleteAssignmentAsync(string id) => (await _httpClient.DeleteAsync($"api/expert/assignments/{Uri.EscapeDataString(id)}")).IsSuccessStatusCode;

    public async Task<bool> SubmitAssignmentAsync(string assignmentId, string contentText, string? audioUrl = null, string? readingAnswers = null, string? topicSentence = null, int? durationSpent = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            assignment_id = assignmentId,
            content = contentText,
            audio_url = audioUrl,
            reading_answers = readingAnswers,
            topic_sentence = topicSentence,
            duration_spent = durationSpent
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/student/submissions", content);
        return response.IsSuccessStatusCode;
    }

    public async Task<List<ApiSubmission>> GetStudentSubmissionsAsync(string? studentId = null)
    {
        var url = string.IsNullOrWhiteSpace(studentId) ? "api/student/submissions" : $"api/student/submissions?student_id={Uri.EscapeDataString(studentId)}";
        var json = await _httpClient.GetStringAsync(url);
        var response = JsonSerializer.Deserialize<SubmissionsResponse>(json, JsonOptions);
        return response?.Submissions ?? new List<ApiSubmission>();
    }

    public async Task<List<ApiSubmission>> GetExpertSubmissionsAsync(string? status = null, string? assignmentId = null)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(status)) query.Add($"status={Uri.EscapeDataString(status)}");
        if (!string.IsNullOrWhiteSpace(assignmentId)) query.Add($"assignment_id={Uri.EscapeDataString(assignmentId)}");
        var url = "api/expert/submissions" + (query.Count > 0 ? "?" + string.Join("&", query) : "");

        var json = await _httpClient.GetStringAsync(url);
        var response = JsonSerializer.Deserialize<SubmissionsResponse>(json, JsonOptions);
        return response?.Submissions ?? new List<ApiSubmission>();
    }

    public async Task<ApiSubmission?> GetSubmissionDetailAsync(string id)
    {
        var json = await _httpClient.GetStringAsync($"api/expert/submissions/{Uri.EscapeDataString(id)}");
        var response = JsonSerializer.Deserialize<SubmissionDetailResponse>(json, JsonOptions);
        return response?.Submission;
    }

    public async Task<bool> GradeSubmissionAsync(string submissionId, double score, string feedback, string assessedLevel)
    {
        var payload = JsonSerializer.Serialize(new { score, feedback, assessed_level = assessedLevel });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        // Gọi PUT theo chuẩn tài liệu đặc tả F4.3
        var response = await _httpClient.PutAsync($"api/expert/submissions/{submissionId}/grade", content);
        return response.IsSuccessStatusCode;
    }

    // ==========================================
    // CÁC PHƯƠNG THỨC MỞ RỘNG THEO TÀI LIỆU F4
    // ==========================================

    public async Task<List<ApiTopic>> GetStudentTopicsForExpertAsync(string studentId)
    {
        try
        {
            var json = await _httpClient.GetStringAsync($"api/expert/students/{Uri.EscapeDataString(studentId)}/topics");
            var response = JsonSerializer.Deserialize<StudentTopicsResponse>(json, JsonOptions);
            return response?.Topics ?? new List<ApiTopic>();
        }
        catch
        {
            return new List<ApiTopic>();
        }
    }

    public async Task<ApiExamStructure?> GenerateExamAsync(ExamGenerationRequestDto req)
    {
        var payload = JsonSerializer.Serialize(req, JsonOptions);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/expert/assignments/generate", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        var res = JsonSerializer.Deserialize<GenerateExamResponse>(json, JsonOptions);
        return res?.Exam_Structure;
    }

    public async Task<ApiAssignment?> SaveExamAssignmentAsync(
        string title,
        string level,
        int durationMinutes,
        string dueDate,
        string? studentId,
        string? studentName,
        List<string> topicIds,
        List<string> topicNames,
        string status,
        bool showAnswers,
        ApiExamStructure examStructure)
    {
        var payload = JsonSerializer.Serialize(new
        {
            title,
            target_level = level,
            duration_minutes = durationMinutes,
            due_date = dueDate,
            target_student_id = studentId,
            target_student_name = studentName,
            topic_ids = topicIds,
            topic_names = topicNames,
            status,
            show_answers = showAnswers,
            exam_structure = examStructure
        }, JsonOptions);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/expert/assignments", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("assignment", out var aElement))
        {
            return JsonSerializer.Deserialize<ApiAssignment>(aElement.GetRawText(), JsonOptions);
        }
        return null;
    }

    public async Task<bool> PublishAssignmentAsync(string assignmentId)
    {
        var response = await _httpClient.PostAsync($"api/expert/assignments/{Uri.EscapeDataString(assignmentId)}/publish", null);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> ToggleShowAnswersAsync(string assignmentId, bool showAnswers)
    {
        var payload = JsonSerializer.Serialize(new { show_answers = showAnswers }, JsonOptions);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PutAsync($"api/expert/assignments/{Uri.EscapeDataString(assignmentId)}/show-answers", content);
        return response.IsSuccessStatusCode;
    }

    public async Task<ApiSubmission?> SubmitExamAsync(string assignmentId, Dictionary<int, string> answers, int? durationSpent = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            assignment_id = assignmentId,
            answers,
            duration_spent = durationSpent
        }, JsonOptions);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/student/submissions", content);
        if (!response.IsSuccessStatusCode) return null;
        var json = await response.Content.ReadAsStringAsync();
        var subRes = JsonSerializer.Deserialize<SubmissionDetailResponse>(json, JsonOptions);
        return subRes?.Submission;
    }

    public async Task<ApiAssignment?> GetStudentAssignmentDetailAsync(string assignmentId)
    {
        try
        {
            var json = await _httpClient.GetStringAsync($"api/student/assignments/{Uri.EscapeDataString(assignmentId)}");
            var response = JsonSerializer.Deserialize<AssignmentDetailResponse>(json, JsonOptions);
            return response?.Assignment;
        }
        catch
        {
            return null;
        }
    }

    public async Task<ApiStats> GetAdminStatsAsync() => JsonSerializer.Deserialize<ApiStatsResponse>(await _httpClient.GetStringAsync("api/admin/stats"), JsonOptions)?.Stats ?? new();
    public async Task<List<AuthUser>> GetUsersAsync() => JsonSerializer.Deserialize<UsersResponse>(await _httpClient.GetStringAsync("api/auth/users"), JsonOptions)?.Users ?? new();
    public async Task<bool> UpdateUserAsync(string id, string role, string status)
    {
        var payload = JsonSerializer.Serialize(new { role, status });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        return (await _httpClient.PutAsync($"api/auth/users/{Uri.EscapeDataString(id)}", content)).IsSuccessStatusCode;
    }
    public async Task<ApiAiConfig> GetAiConfigAsync() => JsonSerializer.Deserialize<AiConfigResponse>(await _httpClient.GetStringAsync("api/admin/ai-config"), JsonOptions)?.Config ?? new();
    public async Task<bool> UpdateAiConfigAsync(ApiAiConfig config)
    {
        using var content = new StringContent(JsonSerializer.Serialize(config), Encoding.UTF8, "application/json");
        return (await _httpClient.PutAsync("api/admin/ai-config", content)).IsSuccessStatusCode;
    }
    public async Task<List<ApiLogItem>> GetApiLogsAsync() => JsonSerializer.Deserialize<LogsResponse>(await _httpClient.GetStringAsync("api/admin/api-logs?limit=100"), JsonOptions)?.Logs ?? new();
    public async Task<ServerMonitorResponse> GetServerMonitorAsync()
    {
        var address = new UriBuilder(_httpClient.BaseAddress ?? new Uri(ResolveBaseUrl()))
        {
            Host = "127.0.0.1"
        };
        var json = await _httpClient.GetStringAsync(new Uri(address.Uri, "api/server/monitor"));
        return JsonSerializer.Deserialize<ServerMonitorResponse>(json, JsonOptions)
            ?? throw new JsonException("Server không trả về dữ liệu giám sát hợp lệ.");
    }
    public async Task StreamServerEventsAsync(Action<ServerMonitorEvent> onEvent, CancellationToken cancellationToken)
    {
        var address = new UriBuilder(_httpClient.BaseAddress ?? new Uri(ResolveBaseUrl()))
        {
            Host = "127.0.0.1"
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(address.Uri, "api/server/events"));
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var eventData = new StringBuilder();

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (line.Length == 0)
            {
                if (eventData.Length > 0)
                {
                    var message = JsonSerializer.Deserialize<ServerMonitorEvent>(eventData.ToString(), JsonOptions)
                        ?? throw new JsonException("Server không gửi sự kiện giám sát hợp lệ.");
                    onEvent(message);
                    eventData.Clear();
                }
                continue;
            }

            if (line.StartsWith("data:", StringComparison.Ordinal))
                eventData.Append(line.AsSpan(5).TrimStart());
        }
    }
    public async Task<bool> IsServerAvailableAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync("api/health", cancellationToken);
        return response.IsSuccessStatusCode;
    }
    public async Task StopServerAsync()
    {
        var address = new UriBuilder(_httpClient.BaseAddress ?? new Uri(ResolveBaseUrl()))
        {
            Host = "127.0.0.1"
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address.Uri, "api/server/shutdown"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var response = await _httpClient.SendAsync(request, timeout.Token);
        response.EnsureSuccessStatusCode();
    }
    public async Task<List<ApiTopic>> GetCurriculumAsync() => JsonSerializer.Deserialize<TopicsResponse>(await _httpClient.GetStringAsync("api/admin/dau-curriculum"), JsonOptions)?.Topics ?? new();
    public async Task<bool> UpdateCurriculumAsync(List<ApiTopic> topics)
    {
        using var content = new StringContent(JsonSerializer.Serialize(new { topics }), Encoding.UTF8, "application/json");
        return (await _httpClient.PutAsync("api/admin/dau-curriculum", content)).IsSuccessStatusCode;
    }
    public async Task<bool> SyncMysqlAsync() => (await _httpClient.PostAsync("api/admin/sync-mysql", new StringContent("{}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode;

    public async Task<List<ApiConsultation>> GetExpertConsultationsAsync(string? studentId = null)
    {
        var url = string.IsNullOrWhiteSpace(studentId)
            ? "api/expert/consultations"
            : $"api/expert/consultations?student_id={Uri.EscapeDataString(studentId)}";
        var json = await _httpClient.GetStringAsync(url);
        return JsonSerializer.Deserialize<ConsultationsResponse>(json, JsonOptions)?.Consultations ?? new();
    }

    public async Task<bool> CreateConsultationAsync(
        string studentId,
        string studentName,
        string currentLevel,
        string recommendedLevel,
        string advice,
        string studyPlan,
        List<string>? strengths = null,
        List<string>? weaknesses = null)
    {
        var payload = JsonSerializer.Serialize(new
        {
            student_id = studentId,
            student_name = studentName,
            current_level = currentLevel,
            recommended_level = recommendedLevel,
            advice,
            study_plan = studyPlan,
            strengths = strengths ?? new List<string> { "Nền tảng tốt" },
            weaknesses = weaknesses ?? new List<string> { "Cần luyện thêm" }
        }, JsonOptions);
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _httpClient.PostAsync("api/expert/consultations", content);
        return response.IsSuccessStatusCode;
    }

    public async Task<List<ApiStudentProgressItem>> GetStudentsProgressAsync()
    {
        var json = await _httpClient.GetStringAsync("api/expert/students-progress");
        return JsonSerializer.Deserialize<StudentsProgressResponse>(json, JsonOptions)?.Students ?? new();
    }

    public async Task<List<ApiConsultation>> GetStudentConsultationsAsync(string? studentId = null)
    {
        var url = string.IsNullOrWhiteSpace(studentId)
            ? "api/student/consultations"
            : $"api/student/consultations?student_id={Uri.EscapeDataString(studentId)}";
        var json = await _httpClient.GetStringAsync(url);
        return JsonSerializer.Deserialize<ConsultationsResponse>(json, JsonOptions)?.Consultations ?? new();
    }
}
