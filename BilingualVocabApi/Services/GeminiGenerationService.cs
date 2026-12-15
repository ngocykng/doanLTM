using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BilingualVocabApi.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace BilingualVocabApi.Services;

public sealed class GeminiGenerationService
{
    private const string GeminiEndpoint = "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent";
    private const string GroqEndpoint = "https://api.groq.com/openai/v1/chat/completions";
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(90) };
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true
        };
        options.Converters.Add(new NumberToStringJsonConverter());
        return options;
    }

    private readonly IConfiguration _configuration;
    private readonly ILogger<GeminiGenerationService> _logger;
    private readonly ServerLogEventHub? _logHub;

    public GeminiGenerationService(IConfiguration configuration, ILogger<GeminiGenerationService> logger, ServerLogEventHub? logHub = null)
    {
        _configuration = configuration;
        _logger = logger;
        _logHub = logHub;
    }

    public async Task<List<GeneratedVocabCard>> GenerateFlashcardsAsync(
        string topic,
        string level,
        IReadOnlyCollection<string> existingWords,
        int count,
        CancellationToken cancellationToken)
    {
        if (count is < 1 or > 15)
            throw new InvalidOperationException("Số lượng flashcard mỗi lần phải từ 1 đến 15.");

        var excludedWords = string.Join(", ", existingWords.Take(200));
        var prompt = $"""
            Create exactly {count} original English vocabulary flashcards for topic "{topic}" at CEFR level {level}.
            Return only a JSON array. Every item must contain: word_en, ipa_en, meaning_vi, example_en, example_meaning_vi, difficulty.
            Use a concise Vietnamese meaning, a natural English example sentence, and its accurate Vietnamese translation.
            difficulty must be the requested CEFR level. Do not repeat any of these existing words: {excludedWords}.
            Do not include markdown or text outside the JSON array.
            """;

        var cards = await GenerateJsonAsync<List<GeneratedVocabCard>>(prompt, cancellationToken);
        if (cards is null)
            throw new InvalidOperationException("Gemini không trả về danh sách flashcard.");
        if (cards.Count != count)
            throw new InvalidOperationException($"Gemini trả về {cards.Count} flashcard; yêu cầu {count}.");
        if (cards.Any(card => string.IsNullOrWhiteSpace(card.Word_En)
            || string.IsNullOrWhiteSpace(card.Meaning_Vi)
            || string.IsNullOrWhiteSpace(card.Example_En)
            || string.IsNullOrWhiteSpace(card.Example_Meaning_Vi)))
            throw new InvalidOperationException("Gemini trả về flashcard thiếu từ, nghĩa hoặc câu ví dụ.");

        var distinctWords = cards.Select(card => card.Word_En.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (distinctWords != cards.Count || cards.Any(card => existingWords.Contains(card.Word_En.Trim(), StringComparer.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Gemini trả về flashcard bị trùng từ.");

        return cards;
    }

    public async Task<SkillAssignmentDraft> GenerateSkillAssignmentAsync(
        string topic,
        string skill,
        string cefrLevel,
        int questionCount,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(topic) || topic.Length > 160)
            throw new InvalidOperationException("Đề tài phải có từ 1 đến 160 ký tự.");
        if (skill is not ("reading" or "listening"))
            throw new InvalidOperationException("Kỹ năng chỉ hỗ trợ reading hoặc listening.");
        if (questionCount is < 1 or > 20)
            throw new InvalidOperationException("Số câu hỏi phải từ 1 đến 20.");
        if (cefrLevel is not ("A1" or "A2" or "B1" or "B2" or "C1" or "C2"))
            throw new InvalidOperationException("Cấp độ CEFR không hợp lệ.");

        var prompt = $"""
            Create a {skill} English assignment about "{topic}" for CEFR {cefrLevel}.
            Return one JSON object with fields topic, skill, target_level, title, instructions, content, questions.
            questions must contain exactly {questionCount} objects, each with integer id, question, options (four strings), and correct_answer (the exact text of one option).
            Make the passage or listening script in content appropriate to the skill and level. Ensure all questions are answerable from that content.
            Use English for the exercise and options. Return JSON only without markdown.
            """;
        var draft = await GenerateJsonAsync<SkillAssignmentDraft>(prompt, cancellationToken);
        if (draft.Questions is null || draft.Questions.Count != questionCount
            || string.IsNullOrWhiteSpace(draft.Title)
            || string.IsNullOrWhiteSpace(draft.Instructions)
            || string.IsNullOrWhiteSpace(draft.Content)
            || draft.Questions.Any(question => question is null
                || string.IsNullOrWhiteSpace(question.Question)
                || question.Options is not { Count: 4 }
                || !question.Options.Contains(question.Correct_Answer, StringComparer.Ordinal)))
            throw new InvalidOperationException("Gemini trả về đề bài không đủ câu hỏi hoặc không đúng cấu trúc.");

        draft.Topic = topic;
        draft.Skill = skill;
        draft.Target_Level = cefrLevel;
        return draft;
    }

    public async Task<ExamStructure> GenerateExamAsync(
        ExamGenerationRequestDto request,
        User student,
        IReadOnlyCollection<string> topicNames,
        IReadOnlyCollection<string> vocabulary,
        CancellationToken cancellationToken)
    {
        var topicDescription = topicNames.Count > 0 ? string.Join(", ", topicNames) : "general English";
        var vocabularyDescription = vocabulary.Count > 0
            ? string.Join("\n", vocabulary)
            : "No student vocabulary cards are available; use suitable vocabulary for the topic and CEFR level.";
        if (request.Cefr_Level is not ("A1" or "A2" or "B1" or "B2" or "C1" or "C2"))
            throw new InvalidOperationException("Cấp độ CEFR không hợp lệ.");
        if (request.Duration_Minutes is < 1 or > 300)
            throw new InvalidOperationException("Thời lượng đề thi phải từ 1 đến 300 phút.");
        if (request.Include_Listening && (request.Listening_Count is < 1 or > 20 || request.Listening_Points <= 0)
            || request.Include_Signs && (request.Signs_Count is < 1 or > 20 || request.Signs_Points <= 0)
            || request.Include_Vocabulary && (request.Vocabulary_Count is < 1 or > 20 || request.Vocabulary_Points <= 0)
            || request.Include_Cloze && (request.Cloze_Count is < 1 or > 20 || request.Cloze_Points <= 0)
            || request.Include_Word_Ordering && (request.Word_Ordering_Count is < 1 or > 20 || request.Word_Ordering_Points <= 0))
            throw new InvalidOperationException("Số câu phải từ 1 đến 20 và điểm mỗi phần phải lớn hơn 0.");

        var requestedSections = new List<string>();
        if (request.Include_Listening) requestedSections.Add($"listening, exactly {request.Listening_Count} questions, {request.Listening_Points} points per question");
        if (request.Include_Signs) requestedSections.Add($"warnings, exactly {request.Signs_Count} questions, {request.Signs_Points} points per question");
        if (request.Include_Vocabulary) requestedSections.Add($"vocabulary, exactly {request.Vocabulary_Count} questions, {request.Vocabulary_Points} points per question");
        if (request.Include_Cloze) requestedSections.Add($"cloze, exactly {request.Cloze_Count} questions, {request.Cloze_Points} points per question");
        if (request.Include_Word_Ordering) requestedSections.Add($"word_ordering, exactly {request.Word_Ordering_Count} questions, {request.Word_Ordering_Points} points per question");
        if (requestedSections.Count == 0)
            throw new InvalidOperationException("Hãy chọn ít nhất một phần thi trước khi sinh đề.");

        var customTopic = string.IsNullOrWhiteSpace(request.Custom_Topic) ? "none" : request.Custom_Topic.Trim();
        var prompt = $"""
            Create a complete English assessment as a JSON object with these fields: header_notice, exam_title, student_name, student_id, duration_minutes, total_score, and sections.
            Each section must contain section_id, section_number, section_type, title, instructions, points, passage, and questions.
            Each question must contain question_number, question_text, sign_type, sign_icon, options, correct_answer, scrambled_words, explanation, and points.
            Student: {student.Name} (id {student.Id}). Target CEFR: {request.Cefr_Level}. Duration: {request.Duration_Minutes} minutes.
            All topics created by the student: {topicDescription}. Additional requested topic: {customTopic}.
            Use the following complete set of the student's flashcards, including English words, Vietnamese meanings and examples: {vocabularyDescription}.
            Include only these sections and question counts: {string.Join("; ", requestedSections)}.
            Use English questions and four distinct options for multiple-choice questions. correct_answer must match one option label (A/B/C/D), except word-ordering questions where it must be the complete correctly ordered sentence and scrambled_words must contain the shuffled words.
            For listening, provide a natural spoken English script in passage and questions answerable from that script. For cloze, provide one coherent passage and questions whose answers fit its blanks. Each section points value must equal the sum of its question points. Set exam total_score to the sum of all section points.
            Use valid JSON only, no markdown or explanatory text outside the JSON object.
            """;

        var exam = await GenerateJsonAsync<ExamStructure>(prompt, cancellationToken);
        if (exam.Sections is null || exam.Sections.Count != requestedSections.Count)
            throw new InvalidOperationException("Gemini trả về số phần thi không đúng với cấu hình.");

        var expectedSections = new List<(string Type, int Count)>();
        if (request.Include_Listening) expectedSections.Add(("listening", request.Listening_Count));
        if (request.Include_Signs) expectedSections.Add(("warnings", request.Signs_Count));
        if (request.Include_Vocabulary) expectedSections.Add(("vocabulary", request.Vocabulary_Count));
        if (request.Include_Cloze) expectedSections.Add(("cloze", request.Cloze_Count));
        if (request.Include_Word_Ordering) expectedSections.Add(("word_ordering", request.Word_Ordering_Count));

        for (var index = 0; index < expectedSections.Count; index++)
        {
            var (expectedType, expectedCount) = expectedSections[index];
            var section = exam.Sections[index];
            if (section is null || !string.Equals(section.Section_Type, expectedType, StringComparison.OrdinalIgnoreCase)
                || section.Questions is null || section.Questions.Count != expectedCount
                || expectedType == "listening" && string.IsNullOrWhiteSpace(section.Passage))
                throw new InvalidOperationException($"Gemini trả về cấu trúc câu hỏi không hợp lệ cho phần {expectedType}.");
            if (section.Questions.Any(question => question is null
                || string.IsNullOrWhiteSpace(question.Question_Text)
                || string.IsNullOrWhiteSpace(question.Correct_Answer)
                || (expectedType == "word_ordering"
                    ? question.Scrambled_Words is not { Count: >= 2 }
                    : question.Options is not { Count: 4 })))
                throw new InvalidOperationException($"Phần {expectedType} có câu hỏi thiếu đáp án hoặc lựa chọn.");
        }

        exam.Student_Id = student.Student_Id ?? student.Id;
        exam.Student_Name = student.Name;
        exam.Duration_Minutes = request.Duration_Minutes;
        exam.Total_Score = exam.Sections.Sum(section => section.Questions.Sum(question => question.Points));
        return exam;
    }

    private async Task<T> GenerateJsonAsync<T>(string prompt, CancellationToken cancellationToken)
    {
        var geminiApiKey = _configuration["GEMINI_API_KEY"];
        var groqApiKey = _configuration["GROQ_API_KEY"];
        if (string.IsNullOrWhiteSpace(geminiApiKey))
        {
            if (string.IsNullOrWhiteSpace(groqApiKey))
                throw new InvalidOperationException("Chưa cấu hình GEMINI_API_KEY hoặc GROQ_API_KEY trên máy chạy server. Thêm ít nhất một khóa vào .env rồi khởi động lại server.");

            _logger.LogInformation("Gemini key is not configured; generating content with Groq.");
            return await GenerateJsonWithGroqAsync<T>(prompt, groqApiKey, cancellationToken);
        }

        try
        {
            return await GenerateJsonWithGeminiAsync<T>(prompt, geminiApiKey, cancellationToken);
        }
        catch (ProviderUnavailableException ex) when (!string.IsNullOrWhiteSpace(groqApiKey))
        {
            _logger.LogWarning("Gemini is temporarily unavailable ({Reason}); retrying generation with Groq.", ex.Message);
            _logHub?.AddError("AI/Gemini", ServerLogEventHub.CurrentFeature, "FallbackToGroq", ex.Message);
            return await GenerateJsonWithGroqAsync<T>(prompt, groqApiKey, cancellationToken);
        }
        catch (HttpRequestException ex) when (!string.IsNullOrWhiteSpace(groqApiKey))
        {
            _logger.LogWarning("Gemini could not be reached ({ExceptionType}); retrying generation with Groq.", ex.GetType().Name);
            _logHub?.AddError("AI/Gemini", ServerLogEventHub.CurrentFeature, ex.GetType().Name, ex.Message, ex.ToString());
            return await GenerateJsonWithGroqAsync<T>(prompt, groqApiKey, cancellationToken);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested && !string.IsNullOrWhiteSpace(groqApiKey))
        {
            _logger.LogWarning("Gemini request timed out ({ExceptionType}); retrying generation with Groq.", ex.GetType().Name);
            _logHub?.AddError("AI/Gemini", ServerLogEventHub.CurrentFeature, "Timeout", ex.Message, ex.ToString());
            return await GenerateJsonWithGroqAsync<T>(prompt, groqApiKey, cancellationToken);
        }
    }

    private async Task<T> GenerateJsonWithGeminiAsync<T>(string prompt, string apiKey, CancellationToken cancellationToken)
    {
        var model = _configuration["GEMINI_MODEL"];
        if (string.IsNullOrWhiteSpace(model)) model = "gemini-2.5-flash";
        var requestUri = string.Format(CultureInfo.InvariantCulture, GeminiEndpoint, Uri.EscapeDataString(model));
        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        request.Headers.Add("x-goog-api-key", apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            contents = new[] { new { parts = new[] { new { text = prompt } } } },
            generationConfig = new
            {
                responseMimeType = "application/json",
                temperature = 0.4,
                maxOutputTokens = 8192
            }
        }), Encoding.UTF8, "application/json");

        using var response = await HttpClient.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var statusCode = (int)response.StatusCode;
            if (statusCode == 408 || statusCode == 429 || statusCode >= 500)
            {
                _logger.LogWarning("Gemini generation failed with temporary HTTP status {StatusCode}.", statusCode);
                throw new ProviderUnavailableException($"Gemini tạm thời không khả dụng (HTTP {statusCode}).");
            }

            var errorMessage = TryGetGeminiError(responseBody);
            _logger.LogWarning("Gemini generation failed with HTTP status {StatusCode}.", statusCode);
            throw new InvalidOperationException($"Gemini từ chối yêu cầu ({statusCode}): {errorMessage}");
        }

        using var responseDocument = JsonDocument.Parse(responseBody);
        if (!responseDocument.RootElement.TryGetProperty("candidates", out var candidates)
            || candidates.GetArrayLength() == 0
            || !candidates[0].TryGetProperty("content", out var content)
            || !content.TryGetProperty("parts", out var parts)
            || parts.GetArrayLength() == 0
            || !parts[0].TryGetProperty("text", out var textElement))
            throw new InvalidOperationException("Gemini không trả về nội dung có thể đọc được.");

        var json = textElement.GetString();
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Gemini trả về nội dung trống.");
        return DeserializeGeneratedJson<T>(json, unwrapItems: false, providerName: "Gemini");
    }

    private async Task<T> GenerateJsonWithGroqAsync<T>(string prompt, string apiKey, CancellationToken cancellationToken)
    {
        var model = _configuration["GROQ_MODEL"];
        if (string.IsNullOrWhiteSpace(model)) model = "openai/gpt-oss-120b";
        var isList = typeof(T).IsGenericType && typeof(T).GetGenericTypeDefinition() == typeof(List<>);
        var groqPrompt = isList
            ? $"{prompt}\nReturn a JSON object with one property named items. Its value must be the requested JSON array. Do not return an array at the root."
            : prompt;
        using var request = new HttpRequestMessage(HttpMethod.Post, GroqEndpoint);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            model,
            messages = new[] { new { role = "user", content = groqPrompt } },
            temperature = 0.4,
            max_tokens = 8192,
            response_format = new { type = "json_object" }
        }), Encoding.UTF8, "application/json");

        using var response = await HttpClient.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var statusCode = (int)response.StatusCode;
            _logger.LogWarning("Groq generation failed with HTTP status {StatusCode}.", statusCode);
            throw new InvalidOperationException($"Gemini tạm thời không khả dụng; Groq từ chối yêu cầu ({statusCode}): {TryGetGroqError(responseBody)}");
        }

        using var responseDocument = JsonDocument.Parse(responseBody);
        if (!responseDocument.RootElement.TryGetProperty("choices", out var choices)
            || choices.GetArrayLength() == 0
            || !choices[0].TryGetProperty("message", out var message)
            || !message.TryGetProperty("content", out var contentElement))
            throw new InvalidOperationException("Groq không trả về nội dung có thể đọc được.");

        var json = contentElement.GetString();
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Groq trả về nội dung trống.");
        return DeserializeGeneratedJson<T>(json, unwrapItems: isList, providerName: "Groq");
    }

    private static T DeserializeGeneratedJson<T>(string json, bool unwrapItems, string providerName)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var resultElement = document.RootElement;
            if (unwrapItems && resultElement.ValueKind == JsonValueKind.Object
                && resultElement.TryGetProperty("items", out var items))
                resultElement = items;
            return JsonSerializer.Deserialize<T>(resultElement.GetRawText(), JsonOptions)
                ?? throw new JsonException($"{providerName} returned an empty JSON result.");
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"{providerName} trả về JSON không đúng cấu trúc mong đợi.", ex);
        }
    }

    private sealed class ProviderUnavailableException : InvalidOperationException
    {
        public ProviderUnavailableException(string reason) : base(reason) { }
    }

    private sealed class NumberToStringJsonConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString() ?? string.Empty,
                JsonTokenType.Number => reader.GetDouble().ToString("G", CultureInfo.InvariantCulture),
                _ => throw new JsonException($"Expected a string or number, but found {reader.TokenType}.")
            };

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

    private static string TryGetGeminiError(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            if (document.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("message", out var message))
                return message.GetString() ?? "Lỗi dịch vụ Gemini.";
        }
        catch (JsonException)
        {
        }
        return "Kiểm tra API key, quyền truy cập model và hạn mức Gemini.";
    }

    private static string TryGetGroqError(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object
                    && error.TryGetProperty("message", out var message))
                    return message.GetString() ?? "Lỗi dịch vụ Groq.";
                if (error.ValueKind == JsonValueKind.String)
                    return error.GetString() ?? "Lỗi dịch vụ Groq.";
            }
        }
        catch (JsonException)
        {
        }
        return "Kiểm tra GROQ_API_KEY, GROQ_MODEL và hạn mức Groq.";
    }
}

public sealed class GeneratedVocabCard
{
    public string Word_En { get; set; } = string.Empty;
    public string? Ipa_En { get; set; }
    public string Meaning_Vi { get; set; } = string.Empty;
    public string Example_En { get; set; } = string.Empty;
    public string Example_Meaning_Vi { get; set; } = string.Empty;
    public string Difficulty { get; set; } = string.Empty;
}
