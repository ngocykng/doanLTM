using System.Globalization;
using System.Text.Json.Serialization;

namespace EnglishFlashcard3D.Models;

public class LoginResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("user")]
    public AuthUser? User { get; set; }

    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("features")]
    public List<FeatureToggleItem>? Features { get; set; }
}

public class AuthUser
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; set; } = "student";
    [JsonPropertyName("status")]
    public string Status { get; set; } = "active";
    [JsonPropertyName("department")]
    public string? Department { get; set; }
}

public class TopicsResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("topics")]
    public List<ApiTopic> Topics { get; set; } = new();
}

public class ApiTopic
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("level")]
    public string Level { get; set; } = "ALL";

    [JsonPropertyName("card_count")]
    public int CardCount { get; set; }

    [JsonPropertyName("is_dau_curriculum")]
    public bool Is_Dau_Curriculum { get; set; }
}

public class GenerateTopicResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("topic")]
    public ApiTopic? Topic { get; set; }
}

public class GenerateBatchResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("topic")]
    public ApiTopic? Topic { get; set; }

    [JsonPropertyName("new_cards")]
    public List<ApiVocabCard> NewCards { get; set; } = new();

    [JsonPropertyName("total_cards")]
    public int TotalCards { get; set; }
}

public class TopicCardsResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("topic")]
    public ApiTopic? Topic { get; set; }

    [JsonPropertyName("cards")]
    public List<ApiVocabCard> Cards { get; set; } = new();
}

public class ApiVocabCard
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("word_en")]
    public string Word_En { get; set; } = string.Empty;

    [JsonPropertyName("ipa_en")]
    public string? Ipa_En { get; set; }

    [JsonPropertyName("meaning_vi")]
    public string Meaning_Vi { get; set; } = string.Empty;

    [JsonPropertyName("example_en")]
    public string Example_En { get; set; } = string.Empty;

    [JsonPropertyName("example_meaning_vi")]
    public string Example_Meaning_Vi { get; set; } = string.Empty;

    [JsonPropertyName("difficulty")]
    public string? Difficulty { get; set; }

    [JsonPropertyName("learned")]
    public bool Learned { get; set; }

    [JsonPropertyName("note")]
    public string? Note { get; set; }

    [JsonPropertyName("review_count")]
    public int Review_Count { get; set; }

    [JsonPropertyName("last_reviewed_at")]
    public string? Last_Reviewed_At { get; set; }

    [JsonPropertyName("next_review_at")]
    public string? Next_Review_At { get; set; }

    [JsonPropertyName("interval_days")]
    public int Interval_Days { get; set; }

    [JsonPropertyName("ease_factor")]
    public double Ease_Factor { get; set; } = 2.5;
}

public class AssignmentsResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("assignments")]
    public List<ApiAssignment> Assignments { get; set; } = new();
}

public class ApiReadingQuizQuestion
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("question")]
    public string Question { get; set; } = string.Empty;

    [JsonPropertyName("options")]
    public List<string> Options { get; set; } = new();

    [JsonPropertyName("correct_answer")]
    public string Correct_Answer { get; set; } = string.Empty;
}

public class ApiAssignment
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("expert_id")]
    public string Expert_Id { get; set; } = string.Empty;

    [JsonPropertyName("expert_name")]
    public string Expert_Name { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("skill")]
    public string Skill { get; set; } = "writing";

    [JsonPropertyName("target_level")]
    public string Target_Level { get; set; } = "B2";

    [JsonPropertyName("duration_minutes")]
    public int Duration_Minutes { get; set; } = 45;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("instructions")]
    public string Instructions { get; set; } = string.Empty;

    [JsonPropertyName("reference_media_url")]
    public string? Reference_Media_Url { get; set; }

    [JsonPropertyName("due_date")]
    public string? Due_Date { get; set; }

    [JsonPropertyName("max_score")]
    public double Max_Score { get; set; } = 10.0;

    [JsonPropertyName("reading_quiz")]
    public string? Reading_Quiz { get; set; }

    [JsonPropertyName("submission_count")]
    public int Submission_Count { get; set; }

    [JsonPropertyName("target_student_id")]
    public string? Target_Student_Id { get; set; }

    [JsonPropertyName("target_student_name")]
    public string? Target_Student_Name { get; set; }

    [JsonPropertyName("topic_ids")]
    public List<string> Topic_Ids { get; set; } = new();

    [JsonPropertyName("topic_names")]
    public List<string> Topic_Names { get; set; } = new();

    [JsonIgnore]
    public string TopicSummary => Topic_Names is { Count: > 0 } ? string.Join(", ", Topic_Names) : string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "draft"; // draft, published

    [JsonPropertyName("show_answers")]
    public bool Show_Answers { get; set; } = false;

    [JsonPropertyName("exam_structure")]
    public ApiExamStructure? Exam_Structure { get; set; }

    [JsonPropertyName("approval_status")]
    public string Approval_Status { get; set; } = "approved";

    [JsonPropertyName("rejection_reason")]
    public string? Rejection_Reason { get; set; }

    [JsonPropertyName("reviewed_by")]
    public string? Reviewed_By { get; set; }

    [JsonPropertyName("reviewed_at")]
    public string? Reviewed_At { get; set; }

    [JsonIgnore]
    public string ApprovalDisplayStatus => Approval_Status?.ToLowerInvariant() switch
    {
        "approved" => "Đã đồng ý",
        "rejected" => "Đã từ chối",
        "pending" => "Chờ chuyên gia duyệt",
        _ => "Đã đồng ý"
    };

    [JsonIgnore]
    public string ApprovalBadgeBackground => Approval_Status?.ToLowerInvariant() switch
    {
        "approved" => "#F0FBE8",
        "rejected" => "#FEE4E2",
        "pending" => "#FFF7D6",
        _ => "#F0FBE8"
    };

    [JsonIgnore]
    public string ApprovalBadgeForeground => Approval_Status?.ToLowerInvariant() switch
    {
        "approved" => "#58A700",
        "rejected" => "#B42318",
        "pending" => "#B54708",
        _ => "#58A700"
    };

    [JsonIgnore]
    public bool IsRejected => string.Equals(Approval_Status, "rejected", StringComparison.OrdinalIgnoreCase);
}

public class ApiExamStructure
{
    [JsonPropertyName("header_notice")]
    public string Header_Notice { get; set; } = "THÍ SINH KHÔNG ĐƯỢC VIẾT GÌ VÀO PHÁCH NÀY";

    [JsonPropertyName("exam_title")]
    public string Exam_Title { get; set; } = "BÀI KIỂM TRA ĐÁNH GIÁ NĂNG LỰC TIẾNG ANH";

    [JsonPropertyName("student_name")]
    public string? Student_Name { get; set; }

    [JsonPropertyName("student_id")]
    public string? Student_Id { get; set; }

    [JsonPropertyName("duration_minutes")]
    public int Duration_Minutes { get; set; } = 45;

    [JsonPropertyName("total_score")]
    public double Total_Score { get; set; } = 10.0;

    [JsonPropertyName("sections")]
    public List<ApiExamSection> Sections { get; set; } = new();
}

public class ApiExamSection
{
    [JsonPropertyName("section_id")]
    public string Section_Id { get; set; } = string.Empty;

    [JsonPropertyName("section_number")]
    public string Section_Number { get; set; } = "I";

    [JsonPropertyName("section_type")]
    public string Section_Type { get; set; } = "vocabulary"; // warnings, cloze, word_ordering, vocabulary

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("instructions")]
    public string Instructions { get; set; } = string.Empty;

    [JsonPropertyName("points")]
    public double Points { get; set; } = 1.0;

    [JsonPropertyName("passage")]
    public string? Passage { get; set; }

    [JsonPropertyName("questions")]
    public List<ApiExamQuestion> Questions { get; set; } = new();
}

public class ApiExamQuestion
{
    [JsonPropertyName("question_number")]
    public int Question_Number { get; set; }

    [JsonPropertyName("question_text")]
    public string Question_Text { get; set; } = string.Empty;

    [JsonPropertyName("sign_type")]
    public string? Sign_Type { get; set; }

    [JsonPropertyName("sign_icon")]
    public string? Sign_Icon { get; set; }

    [JsonPropertyName("options")]
    public List<string> Options { get; set; } = new();

    [JsonPropertyName("correct_answer")]
    public string Correct_Answer { get; set; } = string.Empty;

    [JsonPropertyName("scrambled_words")]
    public List<string>? Scrambled_Words { get; set; }

    [JsonPropertyName("explanation")]
    public string? Explanation { get; set; }

    [JsonPropertyName("points")]
    public double Points { get; set; } = 0.5;
}

public class ApiStudentExamAnswer
{
    [JsonPropertyName("question_number")]
    public int Question_Number { get; set; }

    [JsonPropertyName("section_id")]
    public string Section_Id { get; set; } = string.Empty;

    [JsonPropertyName("section_title")]
    public string Section_Title { get; set; } = string.Empty;

    [JsonPropertyName("question_text")]
    public string Question_Text { get; set; } = string.Empty;

    [JsonPropertyName("options")]
    public List<string> Options { get; set; } = new();

    [JsonPropertyName("selected_answer")]
    public string Selected_Answer { get; set; } = string.Empty;

    [JsonIgnore]
    public string Selected_Answer_Display => string.IsNullOrWhiteSpace(Selected_Answer) ? "Chưa trả lời" : Selected_Answer;

    [JsonPropertyName("correct_answer")]
    public string? Correct_Answer { get; set; }

    [JsonPropertyName("is_correct")]
    public bool Is_Correct { get; set; }

    [JsonPropertyName("earned_points")]
    public double Earned_Points { get; set; }

    [JsonPropertyName("max_points")]
    public double Max_Points { get; set; }
}

public class ApiExamAnswerSubmission
{
    [JsonPropertyName("section_id")]
    public string Section_Id { get; set; } = string.Empty;

    [JsonPropertyName("question_number")]
    public int Question_Number { get; set; }

    [JsonPropertyName("selected_answer")]
    public string Selected_Answer { get; set; } = string.Empty;
}

public class ExamGenerationRequestDto
{
    [JsonPropertyName("student_id")]
    public string Student_Id { get; set; } = string.Empty;

    [JsonPropertyName("topic_ids")]
    public List<string> Topic_Ids { get; set; } = new();

    [JsonPropertyName("custom_topic")]
    public string? Custom_Topic { get; set; }

    [JsonPropertyName("cefr_level")]
    public string Cefr_Level { get; set; } = "B2";

    [JsonPropertyName("include_listening")]
    public bool Include_Listening { get; set; } = true;

    [JsonPropertyName("listening_count")]
    public int Listening_Count { get; set; } = 4;

    [JsonPropertyName("listening_points")]
    public double Listening_Points { get; set; } = 1.0;

    [JsonPropertyName("include_signs")]
    public bool Include_Signs { get; set; } = true;

    [JsonPropertyName("signs_count")]
    public int Signs_Count { get; set; } = 2;

    [JsonPropertyName("signs_points")]
    public double Signs_Points { get; set; } = 0.5;

    [JsonPropertyName("include_cloze")]
    public bool Include_Cloze { get; set; } = true;

    [JsonPropertyName("cloze_count")]
    public int Cloze_Count { get; set; } = 6;

    [JsonPropertyName("cloze_points")]
    public double Cloze_Points { get; set; } = 1.5;

    [JsonPropertyName("include_word_ordering")]
    public bool Include_Word_Ordering { get; set; } = true;

    [JsonPropertyName("word_ordering_count")]
    public int Word_Ordering_Count { get; set; } = 2;

    [JsonPropertyName("word_ordering_points")]
    public double Word_Ordering_Points { get; set; } = 1.0;

    [JsonPropertyName("include_vocabulary")]
    public bool Include_Vocabulary { get; set; } = true;

    [JsonPropertyName("vocabulary_count")]
    public int Vocabulary_Count { get; set; } = 4;

    [JsonPropertyName("vocabulary_points")]
    public double Vocabulary_Points { get; set; } = 1.0;

    [JsonPropertyName("duration_minutes")]
    public int Duration_Minutes { get; set; } = 45;

    [JsonPropertyName("due_date")]
    public string? Due_Date { get; set; }

    [JsonPropertyName("show_answers")]
    public bool Show_Answers { get; set; } = false;
}

public class StudentTopicsResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("student")]
    public AuthUser? Student { get; set; }

    [JsonPropertyName("topics")]
    public List<ApiTopic> Topics { get; set; } = new();
}

public class GenerateExamResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("exam_structure")]
    public ApiExamStructure? Exam_Structure { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

public class AssignmentDetailResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("assignment")]
    public ApiAssignment? Assignment { get; set; }
}

public class SubmissionsResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("submissions")]
    public List<ApiSubmission> Submissions { get; set; } = new();
}

public class SubmissionDetailResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("submission")]
    public ApiSubmission? Submission { get; set; }
}

public class ApiSubmission
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("assignment_id")]
    public string Assignment_Id { get; set; } = string.Empty;

    [JsonPropertyName("assignment_title")]
    public string Assignment_Title { get; set; } = string.Empty;

    [JsonPropertyName("skill")]
    public string Skill { get; set; } = "writing";

    [JsonPropertyName("student_id")]
    public string Student_Id { get; set; } = string.Empty;

    [JsonPropertyName("student_name")]
    public string Student_Name { get; set; } = string.Empty;

    [JsonPropertyName("student_code")]
    public string? Student_Code { get; set; }

    [JsonPropertyName("student_department")]
    public string? Student_Department { get; set; }

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("audio_url")]
    public string? Audio_Url { get; set; }

    [JsonPropertyName("reading_answers")]
    public string? Reading_Answers { get; set; }

    [JsonPropertyName("reading_auto_score")]
    public double? Reading_Auto_Score { get; set; }

    [JsonPropertyName("topic_sentence")]
    public string? Topic_Sentence { get; set; }

    [JsonPropertyName("duration_spent")]
    public int? Duration_Spent { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "pending";

    [JsonPropertyName("score")]
    public double? Score { get; set; }

    [JsonPropertyName("feedback")]
    public string? Feedback { get; set; }

    [JsonPropertyName("assessed_level")]
    public string? Assessed_Level { get; set; }

    [JsonPropertyName("graded_by")]
    public string? Graded_By { get; set; }

    [JsonPropertyName("graded_at")]
    public string? Graded_At { get; set; }

    [JsonPropertyName("submitted_at")]
    public string Submitted_At { get; set; } = string.Empty;

    [JsonPropertyName("exam_answers")]
    public List<ApiStudentExamAnswer> Exam_Answers { get; set; } = new();

    [JsonPropertyName("section_scores")]
    public Dictionary<string, double> Section_Scores { get; set; } = new();

    [JsonPropertyName("auto_score")]
    public double? Auto_Score { get; set; }

    [JsonPropertyName("show_answers")]
    public bool Show_Answers { get; set; } = false;

    [JsonPropertyName("exam_review")]
    public ApiExamStructure? Exam_Review { get; set; }
}

public class ApiStatsResponse { [JsonPropertyName("stats")] public ApiStats Stats { get; set; } = new(); }
public class ApiStats
{
    [JsonPropertyName("total_students")] public int Total_Students { get; set; }
    [JsonPropertyName("total_experts")] public int Total_Experts { get; set; }
    [JsonPropertyName("total_specialists")] public int Total_Specialists { get; set; }
    [JsonPropertyName("total_topics")] public int Total_Topics { get; set; }
    [JsonPropertyName("total_cards")] public int Total_Cards { get; set; }
    [JsonPropertyName("total_assignments")] public int Total_Assignments { get; set; }
    [JsonPropertyName("total_submissions")] public int Total_Submissions { get; set; }
    [JsonPropertyName("total_api_calls")] public int Total_Api_Calls { get; set; }
}
public class UsersResponse { [JsonPropertyName("users")] public List<AuthUser> Users { get; set; } = new(); }
public class ApiLogItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = "";
    [JsonIgnore]
    public string DisplayTimestamp => DateTimeOffset.TryParse(Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
        ? TimeZoneInfo.ConvertTimeBySystemTimeZoneId(timestamp, "SE Asia Standard Time").ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        : Timestamp;
    [JsonPropertyName("method")] public string Method { get; set; } = "";
    [JsonPropertyName("endpoint")] public string Endpoint { get; set; } = "";
    [JsonPropertyName("status")] public int Status { get; set; }
    [JsonPropertyName("duration_ms")] public int Duration_Ms { get; set; }
    [JsonPropertyName("user_email")] public string? User_Email { get; set; }
    [JsonPropertyName("client_ip")] public string Client_Ip { get; set; } = "";
}

public class ErrorLogItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = "";
    [JsonIgnore]
    public string DisplayTimestamp => DateTimeOffset.TryParse(Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
        ? TimeZoneInfo.ConvertTimeBySystemTimeZoneId(timestamp, "SE Asia Standard Time").ToString("HH:mm:ss", CultureInfo.InvariantCulture)
        : Timestamp;
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("feature")] public string Feature { get; set; } = "";
    [JsonPropertyName("error_type")] public string Error_Type { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("detail")] public string? Detail { get; set; }
    [JsonPropertyName("client_ip")] public string? Client_Ip { get; set; }
    [JsonPropertyName("user_email")] public string? User_Email { get; set; }
}

public class MySqlLogItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = "";
    [JsonIgnore]
    public string DisplayTimestamp => DateTimeOffset.TryParse(Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
        ? TimeZoneInfo.ConvertTimeBySystemTimeZoneId(timestamp, "SE Asia Standard Time").ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
        : Timestamp;
    [JsonPropertyName("command_type")] public string Command_Type { get; set; } = "";
    [JsonPropertyName("table_name")] public string Table_Name { get; set; } = "";
    [JsonPropertyName("feature")] public string Feature { get; set; } = "";
    [JsonPropertyName("sql_command")] public string Sql_Command { get; set; } = "";
    [JsonPropertyName("rows_affected")] public int Rows_Affected { get; set; }
    [JsonPropertyName("duration_ms")] public long Duration_Ms { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "OK";
    [JsonPropertyName("error_message")] public string? Error_Message { get; set; }
}
public class LogsResponse { [JsonPropertyName("logs")] public List<ApiLogItem> Logs { get; set; } = new(); }

public class RoleActivityItem
{
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = "";
    [JsonIgnore]
    public string DisplayTimestamp => DateTimeOffset.TryParse(Timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
        ? TimeZoneInfo.ConvertTimeBySystemTimeZoneId(timestamp, "SE Asia Standard Time").ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        : Timestamp;
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("role_label")] public string Role_Label { get; set; } = "";
    [JsonPropertyName("actor_name")] public string Actor_Name { get; set; } = "";
    [JsonPropertyName("actor_email")] public string? Actor_Email { get; set; }
    [JsonPropertyName("action_type")] public string Action_Type { get; set; } = "";
    [JsonPropertyName("target_name")] public string Target_Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";

    [JsonIgnore]
    public string RoleBadgeBackground => Role?.ToLowerInvariant() switch
    {
        "student" => "#F0FBE8",
        "expert" => "#DDF4FF",
        "specialist" => "#F3E8FF",
        _ => "#F2F4F7"
    };

    [JsonIgnore]
    public string RoleBadgeForeground => Role?.ToLowerInvariant() switch
    {
        "student" => "#58A700",
        "expert" => "#1899D6",
        "specialist" => "#7B35BD",
        _ => "#344054"
    };
}

public class RoleActivitiesResponse { [JsonPropertyName("activities")] public List<RoleActivityItem> Activities { get; set; } = new(); }

public class FeatureToggleItem
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("role_scope")] public string Role_Scope { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("is_enabled")] public bool Is_Enabled { get; set; } = true;
    [JsonPropertyName("updated_at")] public string Updated_At { get; set; } = "";

    [JsonIgnore] public string StatusLabel => Is_Enabled ? "Đang bật" : "Đang tắt";
    [JsonIgnore] public string StatusBackground => Is_Enabled ? "#F0FBE8" : "#FEE4E2";
    [JsonIgnore] public string StatusForeground => Is_Enabled ? "#58A700" : "#B42318";
    [JsonIgnore] public string ToggleButtonText => Is_Enabled ? "Tắt chức năng" : "Bật chức năng";
    [JsonIgnore] public string ToggleButtonBackground => Is_Enabled ? "#EA2B2B" : "#58CC02";
}

public class FeaturesResponse
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("features")] public List<FeatureToggleItem> Features { get; set; } = new();
}
public class ServerMonitorResponse
{
    [JsonPropertyName("status")] public string Status { get; set; } = "offline";
    [JsonPropertyName("logs")] public List<ApiLogItem> Logs { get; set; } = new();
}
public class ServerMonitorEvent
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("logs")] public List<ApiLogItem>? Logs { get; set; }
    [JsonPropertyName("log")] public ApiLogItem? Log { get; set; }
}

public class ApiConsultation
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("expert_id")] public string Expert_Id { get; set; } = "";
    [JsonPropertyName("expert_name")] public string Expert_Name { get; set; } = "";
    [JsonPropertyName("student_id")] public string Student_Id { get; set; } = "";
    [JsonPropertyName("student_name")] public string Student_Name { get; set; } = "";
    [JsonPropertyName("current_level")] public string Current_Level { get; set; } = "B1";
    [JsonPropertyName("recommended_level")] public string Recommended_Level { get; set; } = "B2";
    [JsonPropertyName("advice")] public string Advice { get; set; } = "";
    [JsonPropertyName("strengths")] public List<string> Strengths { get; set; } = new();
    [JsonPropertyName("weaknesses")] public List<string> Weaknesses { get; set; } = new();
    [JsonPropertyName("study_plan")] public string Study_Plan { get; set; } = "";
    [JsonPropertyName("created_at")] public string Created_At { get; set; } = "";

    [JsonIgnore] public string StrengthsSummary => Strengths.Count > 0 ? string.Join(", ", Strengths) : string.Empty;
    [JsonIgnore] public string WeaknessesSummary => Weaknesses.Count > 0 ? string.Join(", ", Weaknesses) : string.Empty;
}

public class ConsultationsResponse { [JsonPropertyName("consultations")] public List<ApiConsultation> Consultations { get; set; } = new(); }

public class ApiStudentProgressItem
{
    [JsonPropertyName("user")] public AuthUser? User { get; set; }
    [JsonPropertyName("total_cards")] public int Total_Cards { get; set; }
    [JsonPropertyName("learned_cards")] public int Learned_Cards { get; set; }
    [JsonPropertyName("retention_rate")] public int Retention_Rate { get; set; }
    [JsonPropertyName("submissions_count")] public int Submissions_Count { get; set; }
    [JsonPropertyName("average_score")] public double Average_Score { get; set; }
    [JsonPropertyName("assessed_cefr")] public string Assessed_Cefr { get; set; } = "B2";
    [JsonPropertyName("recent_activity")] public string Recent_Activity { get; set; } = "";
}

public class StudentsProgressResponse { [JsonPropertyName("students")] public List<ApiStudentProgressItem> Students { get; set; } = new(); }

public class SkillAssignmentDraftDto
{
    [JsonPropertyName("topic")] public string Topic { get; set; } = string.Empty;
    [JsonPropertyName("skill")] public string Skill { get; set; } = "reading";
    [JsonPropertyName("target_level")] public string Target_Level { get; set; } = "B2";
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("instructions")] public string Instructions { get; set; } = string.Empty;
    [JsonPropertyName("content")] public string Content { get; set; } = string.Empty;
    [JsonPropertyName("questions")] public List<ApiReadingQuizQuestion> Questions { get; set; } = new();
}

public class GenerateSkillAssignmentResponse
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("draft")] public SkillAssignmentDraftDto? Draft { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}
