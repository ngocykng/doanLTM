using System.Text.Json;
using EnglishFlashcard3D.Models;

namespace EnglishFlashcard3D.Services;

public sealed class TcpApplicationClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly TcpMonitorClient _tcpClient = new();
    public string? CurrentToken { get; private set; }
    public string? CurrentUserId { get; private set; }

    public void SetAuthSession(string? token, string? userId)
    {
        CurrentToken = token;
        CurrentUserId = userId;
    }

    public void ClearAuthSession()
    {
        CurrentToken = null;
        CurrentUserId = null;
    }

    public async Task<LoginResponse?> LoginAsync(string email, string password)
    {
        try
        {
            var packet = await _tcpClient.SendAsync("auth.login", new { email, password }, null);
            var result = JsonSerializer.Deserialize<LoginResponse>(packet.GetRawText(), JsonOptions);
            if (result?.Success == true && result.User is not null)
                SetAuthSession(result.Token, result.User.Id);
            return result;
        }
        catch (TcpRequestException)
        {
            return null;
        }
    }

    public async Task<LoginResponse?> RegisterAsync(string name, string email, string password)
    {
        try
        {
            var packet = await _tcpClient.SendAsync("auth.register", new { name, email, password }, null);
            var result = JsonSerializer.Deserialize<LoginResponse>(packet.GetRawText(), JsonOptions);
            if (result?.Success == true && result.User is not null)
                SetAuthSession(result.Token, result.User.Id);
            return result;
        }
        catch (TcpRequestException)
        {
            return null;
        }
    }

    public async Task<List<TopicDeck>> GetTopicsAsync(string userId)
    {
        var packet = await _tcpClient.SendAsync("vocab.topics.list", new { user_id = userId }, CurrentToken);
        var response = JsonSerializer.Deserialize<TopicsResponse>(packet.GetRawText(), JsonOptions)
            ?? throw new JsonException("TCP server không trả về danh sách chủ đề hợp lệ.");
        return response.Topics.Select(topic => new TopicDeck
        {
            Id = topic.Id,
            Name = topic.Name,
            Level = topic.Level,
            CardCount = topic.CardCount
        }).ToList();
    }

    public async Task<TopicDeck?> GenerateTopicAsync(string topicName, string level, string userId)
    {
        var packet = await _tcpClient.SendAsync("vocab.topic.create", new { name = topicName, level, user_id = userId }, CurrentToken, requestTimeout: TimeSpan.FromSeconds(110));
        var response = JsonSerializer.Deserialize<GenerateTopicResponse>(packet.GetRawText(), JsonOptions);
        return response?.Topic is not { } topic ? null : new TopicDeck
        {
            Id = topic.Id,
            Name = topic.Name,
            Level = topic.Level,
            CardCount = topic.CardCount
        };
    }

    public async Task<GenerateBatchResponse> GenerateBatchAsync(string topicId, string userId)
    {
        var packet = await _tcpClient.SendAsync("vocab.cards.generate", new { topic_id = topicId, user_id = userId }, CurrentToken, requestTimeout: TimeSpan.FromSeconds(110));
        return JsonSerializer.Deserialize<GenerateBatchResponse>(packet.GetRawText(), JsonOptions)
            ?? throw new JsonException("TCP server không trả về kết quả sinh flashcard hợp lệ.");
    }

    public async Task<bool> DeleteTopicAsync(string topicId, string userId)
    {
        try
        {
            await _tcpClient.SendAsync("vocab.topic.delete", new { topic_id = topicId, user_id = userId }, CurrentToken);
            return true;
        }
        catch (TcpRequestException)
        {
            return false;
        }
    }

    public async Task<List<EnglishFlashcard>> GetTopicCardsAsync(string topicId, string userId)
    {
        var packet = await _tcpClient.SendAsync("vocab.cards.list", new { topic_id = topicId, user_id = userId }, CurrentToken);
        var response = JsonSerializer.Deserialize<TopicCardsResponse>(packet.GetRawText(), JsonOptions)
            ?? throw new JsonException("TCP server không trả về danh sách flashcard hợp lệ.");
        return response.Cards.Select(card => new EnglishFlashcard
        {
            Id = card.Id,
            Word = card.Word_En,
            Phonetic = card.Ipa_En ?? string.Empty,
            MeaningVi = card.Meaning_Vi,
            ExampleEn = card.Example_En,
            ExampleVi = card.Example_Meaning_Vi,
            PartOfSpeech = card.Difficulty ?? string.Empty,
            IsMastered = card.Learned,
            Note = card.Note ?? string.Empty,
            ReviewCount = card.Review_Count,
            LastReviewedAt = DateTime.TryParse(card.Last_Reviewed_At, out var reviewedAt) ? reviewedAt : null,
            NextReviewAt = DateTime.TryParse(card.Next_Review_At, out var nextReviewAt) ? nextReviewAt : null,
            IntervalDays = card.Interval_Days,
            EaseFactor = card.Ease_Factor > 0 ? card.Ease_Factor : 2.5
        }).ToList();
    }

    public async Task<bool> MarkCardLearnedAsync(string cardId, string userId)
    {
        try
        {
            await _tcpClient.SendAsync("vocab.card.toggle-learned", new { card_id = cardId, user_id = userId }, CurrentToken);
            return true;
        }
        catch (TcpRequestException)
        {
            return false;
        }
    }

    public async Task<bool> UpdateCardReviewAsync(EnglishFlashcard card, string userId)
    {
        try
        {
            await _tcpClient.SendAsync("vocab.card.review", new
            {
                card_id = card.Id,
                user_id = userId,
                learned = card.IsMastered,
                note = card.Note ?? string.Empty,
                review_count = card.ReviewCount,
                last_reviewed_at = card.LastReviewedAt?.ToUniversalTime().ToString("O"),
                next_review_at = card.NextReviewAt?.ToUniversalTime().ToString("O"),
                interval_days = card.IntervalDays,
                ease_factor = card.EaseFactor
            }, CurrentToken);
            return true;
        }
        catch (TcpRequestException)
        {
            return false;
        }
    }

    public async Task<List<ApiAssignment>> GetStudentAssignmentsAsync()
    {
        var packet = await _tcpClient.SendAsync("student.assignments.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<AssignmentsResponse>(packet.GetRawText(), JsonOptions)?.Assignments
            ?? throw new JsonException("TCP server không trả về danh sách đề được giao.");
    }

    public async Task<List<ApiAssignment>> GetExpertAssignmentsAsync(string? expertId = null)
    {
        var packet = await _tcpClient.SendAsync("expert.assignments.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<AssignmentsResponse>(packet.GetRawText(), JsonOptions)?.Assignments
            ?? throw new JsonException("TCP server không trả về danh sách đề/bài tập của giảng viên.");
    }

    public async Task<List<ApiAssignment>> GetSpecialistAssignmentsAsync()
    {
        var packet = await _tcpClient.SendAsync("specialist.assignments.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<AssignmentsResponse>(packet.GetRawText(), JsonOptions)?.Assignments
            ?? throw new JsonException("TCP server không trả về danh sách bài kiểm tra cần thẩm định.");
    }

    public async Task<ApiAssignment?> ReviewAssignmentApprovalAsync(string assignmentId, string decision, string? rejectionReason)
    {
        var packet = await _tcpClient.SendAsync("specialist.assignment.review", new
        {
            assignment_id = assignmentId,
            decision,
            rejection_reason = rejectionReason
        }, CurrentToken);
        return JsonSerializer.Deserialize<AssignmentDetailResponse>(packet.GetRawText(), JsonOptions)?.Assignment;
    }

    public async Task<bool> CreateAssignmentAsync(string title, string skill, string level, int durationMinutes, string contentText, string instructions, string dueDate, double maxScore = 10.0, string? readingQuiz = null, string? referenceMediaUrl = null, List<string>? topicNames = null)
    {
        await _tcpClient.SendAsync("expert.assignment.create", new
        {
            title,
            skill,
            target_level = level,
            duration_minutes = durationMinutes,
            content = contentText,
            instructions,
            due_date = dueDate,
            max_score = maxScore,
            reading_quiz = readingQuiz,
            reference_media_url = referenceMediaUrl,
            topic_names = topicNames ?? new List<string>()
        }, CurrentToken);
        return true;
    }

    public async Task<bool> UpdateAssignmentAsync(string id, string title, string skill, string level, int durationMinutes, string contentText, string instructions, string dueDate, double maxScore = 10.0, string? readingQuiz = null, string? referenceMediaUrl = null, List<string>? topicNames = null)
    {
        await _tcpClient.SendAsync("expert.assignment.update", new
        {
            assignment_id = id,
            title,
            skill,
            target_level = level,
            duration_minutes = durationMinutes,
            content = contentText,
            instructions,
            due_date = dueDate,
            max_score = maxScore,
            reading_quiz = readingQuiz,
            reference_media_url = referenceMediaUrl,
            topic_names = topicNames ?? new List<string>()
        }, CurrentToken);
        return true;
    }
    public async Task<SkillAssignmentDraftDto?> GenerateSkillAssignmentAsync(string topic, string skill, string cefrLevel, int questionCount = 4)
    {
        var packet = await _tcpClient.SendAsync("expert.assignment.generate-draft", new
        {
            topic,
            skill,
            cefr_level = cefrLevel,
            question_count = questionCount
        }, CurrentToken, requestTimeout: TimeSpan.FromSeconds(110));
        return JsonSerializer.Deserialize<GenerateSkillAssignmentResponse>(packet.GetRawText(), JsonOptions)?.Draft;
    }
    public async Task<bool> DeleteAssignmentAsync(string id)
    {
        await _tcpClient.SendAsync("expert.assignment.delete", new { assignment_id = id }, CurrentToken);
        return true;
    }
    public Task<bool> SubmitAssignmentAsync(string assignmentId, string contentText, string? audioUrl = null, string? readingAnswers = null, string? topicSentence = null, int? durationSpent = null) => Unsupported<bool>(nameof(SubmitAssignmentAsync));
    public async Task<List<ApiSubmission>> GetExpertSubmissionsAsync(string? status = null, string? assignmentId = null)
    {
        var packet = await _tcpClient.SendAsync("expert.submissions.list", new { }, CurrentToken);
        var submissions = JsonSerializer.Deserialize<SubmissionsResponse>(packet.GetRawText(), JsonOptions)?.Submissions
            ?? throw new JsonException("TCP server không trả về danh sách bài nộp.");
        return submissions
            .Where(submission => (string.IsNullOrWhiteSpace(status) || submission.Status.Equals(status, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrWhiteSpace(assignmentId) || submission.Assignment_Id == assignmentId))
            .ToList();
    }
    public Task<ApiSubmission?> GetSubmissionDetailAsync(string id) => Unsupported<ApiSubmission?>(nameof(GetSubmissionDetailAsync));
    public async Task<bool> GradeSubmissionAsync(string submissionId, double score, string feedback, string assessedLevel)
    {
        await _tcpClient.SendAsync("expert.submission.grade", new
        {
            submission_id = submissionId,
            score,
            feedback,
            assessed_level = assessedLevel
        }, CurrentToken);
        return true;
    }
    public async Task<List<ApiTopic>> GetStudentTopicsForExpertAsync(string studentId)
    {
        var packet = await _tcpClient.SendAsync("expert.student.topics", new { student_id = studentId }, CurrentToken);
        return JsonSerializer.Deserialize<TopicsResponse>(packet.GetRawText(), JsonOptions)?.Topics
            ?? throw new JsonException("TCP server không trả về chủ đề của sinh viên.");
    }

    public async Task<ApiExamStructure?> GenerateExamAsync(ExamGenerationRequestDto req)
    {
        var packet = await _tcpClient.SendAsync("expert.exam.generate", req, CurrentToken, requestTimeout: TimeSpan.FromSeconds(110));
        return JsonSerializer.Deserialize<GenerateExamResponse>(packet.GetRawText(), JsonOptions)?.Exam_Structure;
    }

    public async Task<ApiAssignment?> SaveExamAssignmentAsync(string title, string level, int durationMinutes, string dueDate, string? studentId, string? studentName, List<string> topicIds, List<string> topicNames, string status, bool showAnswers, ApiExamStructure examStructure)
    {
        var packet = await _tcpClient.SendAsync("expert.exam.save", new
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
        }, CurrentToken);
        return JsonSerializer.Deserialize<AssignmentDetailResponse>(packet.GetRawText(), JsonOptions)?.Assignment;
    }

    public async Task<bool> PublishAssignmentAsync(string assignmentId)
    {
        await _tcpClient.SendAsync("expert.assignment.publish", new { assignment_id = assignmentId }, CurrentToken);
        return true;
    }

    public async Task<bool> ToggleShowAnswersAsync(string assignmentId, bool showAnswers)
    {
        await _tcpClient.SendAsync("expert.assignment.show-answers", new { assignment_id = assignmentId, show_answers = showAnswers }, CurrentToken);
        return true;
    }
    public async Task<ApiSubmission?> SubmitExamAsync(string assignmentId, List<ApiExamAnswerSubmission> answers, int? durationSpent = null)
    {
        var packet = await _tcpClient.SendAsync("student.exam.submit", new
        {
            assignment_id = assignmentId,
            answers,
            duration_spent = durationSpent
        }, CurrentToken);
        return JsonSerializer.Deserialize<SubmissionDetailResponse>(packet.GetRawText(), JsonOptions)?.Submission
            ?? throw new JsonException("TCP server không trả về kết quả nộp bài.");
    }

    public async Task<List<ApiSubmission>> GetStudentSubmissionsAsync(string? studentId = null)
    {
        var packet = await _tcpClient.SendAsync("student.submissions.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<SubmissionsResponse>(packet.GetRawText(), JsonOptions)?.Submissions
            ?? throw new JsonException("TCP server không trả về lịch sử bài nộp.");
    }

    public async Task<ApiAssignment?> GetStudentAssignmentDetailAsync(string assignmentId)
    {
        var packet = await _tcpClient.SendAsync("student.assignment.detail", new { assignment_id = assignmentId }, CurrentToken);
        return JsonSerializer.Deserialize<AssignmentDetailResponse>(packet.GetRawText(), JsonOptions)?.Assignment
            ?? throw new JsonException("TCP server không trả về chi tiết đề thi.");
    }

    public async Task<ApiStats> GetAdminStatsAsync()
    {
        var packet = await _tcpClient.SendAsync("admin.stats", new { }, CurrentToken);
        return JsonSerializer.Deserialize<ApiStatsResponse>(packet.GetRawText(), JsonOptions)?.Stats
            ?? throw new JsonException("TCP server không trả về thống kê hợp lệ.");
    }

    public async Task<List<AuthUser>> GetUsersAsync()
    {
        var packet = await _tcpClient.SendAsync("users.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<UsersResponse>(packet.GetRawText(), JsonOptions)?.Users
            ?? throw new JsonException("TCP server không trả về danh sách tài khoản hợp lệ.");
    }

    public async Task<bool> UpdateUserAsync(string id, string role, string status)
    {
        try
        {
            await _tcpClient.SendAsync("admin.user.update", new { user_id = id, role, status }, CurrentToken);
            return true;
        }
        catch (TcpRequestException)
        {
            return false;
        }
    }

    public async Task<List<ApiLogItem>> GetApiLogsAsync()
    {
        var packet = await _tcpClient.SendAsync("admin.logs.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<LogsResponse>(packet.GetRawText(), JsonOptions)?.Logs
            ?? throw new JsonException("TCP server không trả về log hợp lệ.");
    }

    public async Task<List<RoleActivityItem>> GetAdminRoleActivitiesAsync()
    {
        var packet = await _tcpClient.SendAsync("admin.role-activities.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<RoleActivitiesResponse>(packet.GetRawText(), JsonOptions)?.Activities
            ?? throw new JsonException("TCP server không trả về danh sách hoạt động các vai trò.");
    }

    public async Task<List<FeatureToggleItem>> GetAdminFeaturesAsync()
    {
        var packet = await _tcpClient.SendAsync("admin.features.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<FeaturesResponse>(packet.GetRawText(), JsonOptions)?.Features
            ?? throw new JsonException("TCP server không trả về danh sách chức năng.");
    }

    public async Task<List<FeatureToggleItem>> ToggleAdminFeatureAsync(string key, bool isEnabled)
    {
        var packet = await _tcpClient.SendAsync("admin.feature.toggle", new { key, is_enabled = isEnabled }, CurrentToken);
        return JsonSerializer.Deserialize<FeaturesResponse>(packet.GetRawText(), JsonOptions)?.Features
            ?? throw new JsonException("TCP server không trả về danh sách chức năng sau khi cập nhật.");
    }

    public async Task<ServerMonitorResponse> GetServerMonitorAsync()
    {
        var snapshot = await _tcpClient.GetSnapshotAsync(CancellationToken.None);
        return new ServerMonitorResponse { Status = snapshot.Status, Logs = snapshot.Logs };
    }

    public Task StreamServerEventsAsync(Action<ServerMonitorEvent> onEvent, CancellationToken cancellationToken) =>
        Unsupported(nameof(StreamServerEventsAsync));

    public Task<bool> IsServerAvailableAsync(CancellationToken cancellationToken = default) =>
        _tcpClient.IsAvailableAsync(cancellationToken);

    public Task StopServerAsync() => Unsupported(nameof(StopServerAsync));
    public async Task<List<ApiTopic>> GetCurriculumAsync()
    {
        var packet = await _tcpClient.SendAsync("admin.curriculum.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<TopicsResponse>(packet.GetRawText(), JsonOptions)?.Topics
            ?? throw new JsonException("TCP server không trả về chương trình học hợp lệ.");
    }

    public async Task<bool> UpdateCurriculumAsync(List<ApiTopic> topics)
    {
        try
        {
            await _tcpClient.SendAsync("admin.curriculum.update", new { topics }, CurrentToken);
            return true;
        }
        catch (TcpRequestException)
        {
            return false;
        }
    }

    public Task<bool> SyncMysqlAsync() => Unsupported<bool>(nameof(SyncMysqlAsync));
    public async Task<List<ApiConsultation>> GetExpertConsultationsAsync(string? studentId = null)
    {
        if (string.IsNullOrWhiteSpace(studentId)) return new List<ApiConsultation>();
        var packet = await _tcpClient.SendAsync("expert.consultations.list", new { student_id = studentId }, CurrentToken);
        return JsonSerializer.Deserialize<ConsultationsResponse>(packet.GetRawText(), JsonOptions)?.Consultations
            ?? throw new JsonException("TCP server không trả về lịch sử tư vấn.");
    }

    public async Task<bool> CreateConsultationAsync(string studentId, string studentName, string currentLevel, string recommendedLevel, string advice, string studyPlan, List<string>? strengths = null, List<string>? weaknesses = null)
    {
        await _tcpClient.SendAsync("expert.consultation.create", new
        {
            student_id = studentId,
            current_level = currentLevel,
            recommended_level = recommendedLevel,
            advice,
            study_plan = studyPlan,
            strengths = strengths ?? new List<string>(),
            weaknesses = weaknesses ?? new List<string>()
        }, CurrentToken);
        return true;
    }

    public async Task<List<ApiConsultation>> GetStudentConsultationsAsync(string? studentId = null)
    {
        var packet = await _tcpClient.SendAsync("student.consultations.list", new { }, CurrentToken);
        return JsonSerializer.Deserialize<ConsultationsResponse>(packet.GetRawText(), JsonOptions)?.Consultations
            ?? throw new JsonException("TCP server không trả về lịch sử tư vấn.");
    }

    public async Task<List<ApiStudentProgressItem>> GetStudentsProgressAsync()
    {
        var packet = await _tcpClient.SendAsync("expert.students.progress", new { }, CurrentToken);
        return JsonSerializer.Deserialize<StudentsProgressResponse>(packet.GetRawText(), JsonOptions)?.Students
            ?? throw new JsonException("TCP server không trả về danh sách tiến độ sinh viên hợp lệ.");
    }

    private static Task<T> Unsupported<T>(string operation) =>
        Task.FromException<T>(new NotSupportedException($"Chức năng '{operation}' chưa được chuyển sang giao thức TCP."));

    private static Task Unsupported(string operation) =>
        Task.FromException(new NotSupportedException($"Chức năng '{operation}' chưa được chuyển sang giao thức TCP."));
}
