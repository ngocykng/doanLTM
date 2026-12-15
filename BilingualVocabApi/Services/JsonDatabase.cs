using System.Text.Json;
using BilingualVocabApi.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BilingualVocabApi.Services;

public class JsonDatabase
{
    private readonly string _dbPath;
    private readonly MySqlPersistence _mysql;
    private readonly ILogger<JsonDatabase> _logger;
    private readonly object _sync = new();
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    private DatabaseSchema _data;
    public string StorageMode { get; private set; } = "JSON";

    public JsonDatabase(IHostEnvironment env, IConfiguration configuration, ILogger<JsonDatabase> logger, ServerLogEventHub? logHub = null)
    {
        _dbPath = Path.Combine(env.ContentRootPath, "vocab_database.json");
        _mysql = new MySqlPersistence(configuration, env, logHub);
        _logger = logger;
        var mysqlAvailable = _mysql.TryLoad(out var mysqlData, out var error) && mysqlData is not null;
        var jsonOnlyMode = env.IsEnvironment("Testing")
            || string.Equals(Environment.GetEnvironmentVariable("DISABLE_MYSQL"), "true", StringComparison.OrdinalIgnoreCase);

        if (mysqlAvailable)
        {
            StorageMode = "MySQL";
            if (HasStoredData(mysqlData!))
            {
                _data = mysqlData!;
            }
            else
            {
                _data = Load();
                if (HasStoredData(_data))
                    _logger.LogInformation("Importing existing JSON data into the empty MySQL database.");
                _mysql.Save(_data);
            }
            _logger.LogInformation("Database storage: MySQL.");
        }
        else if (jsonOnlyMode)
        {
            _data = Load();
            _logger.LogInformation("Database storage: isolated JSON for testing.");
        }
        else
        {
            throw new InvalidOperationException($"MySQL is required but unavailable. TCP server startup stopped to prevent writing data to JSON. {error}");
        }

        EnsureFixedAdmin();
        EnsureDefaultSpecialist();
        EnsureDefaultFeatureToggles();
        EnsureLegacyTopicOwners();
    }

    private void EnsureLegacyTopicOwners()
    {
        var defaultStudent = _data.Users.FirstOrDefault(u => u.Id == "user-student-root" && u.Role == "student");
        if (defaultStudent is null) return;
        foreach (var topic in _data.Topics.Where(t => string.IsNullOrWhiteSpace(t.Owner_User_Id)))
        {
            topic.Owner_User_Id = defaultStudent.Id;
            if (StorageMode == "MySQL")
                _mysql.UpdateColumns("topics", "id", topic.Id, new Dictionary<string, object?> { ["owner_user_id"] = defaultStudent.Id });
            else
                Save("topics");
        }
    }

    private void EnsureFixedAdmin()
    {
        using var _ = ServerLogEventHub.BeginFeatureScope("Startup");
        var admin = _data.Users.FirstOrDefault(u => u.Email.Equals("admin@123", StringComparison.OrdinalIgnoreCase))
            ?? _data.Users.FirstOrDefault(u => u.Id == "user-admin-root" && u.Role == "admin");
        if (admin is null)
        {
            admin = new User
            {
                Id = "user-admin-root", Email = "admin@123", Password = PasswordSecurity.HashPassword("123456"),
                Name = "Quản trị viên", Role = "admin", Department = "DAU", Status = "active"
            };
            _data.Users.Add(admin);
            if (StorageMode == "MySQL") _mysql.InsertRow("users", admin);
            else Save("users");
        }
        else
        {
            var changed = false;
            var updates = new Dictionary<string, object?>();
            if (!PasswordSecurity.VerifyPassword("123456", admin.Password) || !PasswordSecurity.IsHashed(admin.Password))
            {
                admin.Password = PasswordSecurity.HashPassword("123456");
                updates["password"] = admin.Password;
                changed = true;
            }
            if (admin.Email != "admin@123") { admin.Email = "admin@123"; updates["email"] = admin.Email; changed = true; }
            if (admin.Role != "admin") { admin.Role = "admin"; updates["role"] = admin.Role; changed = true; }
            if (admin.Status != "active") { admin.Status = "active"; updates["status"] = admin.Status; changed = true; }
            if (admin.Name != "Quản trị viên") { admin.Name = "Quản trị viên"; updates["name"] = admin.Name; changed = true; }
            if (changed)
            {
                if (StorageMode == "MySQL") _mysql.UpdateColumns("users", "id", admin.Id, updates);
                else Save("users");
            }
        }
        foreach (var user in _data.Users.Where(u => u.Id != admin!.Id && string.IsNullOrWhiteSpace(u.Password)))
        {
            user.Password = PasswordSecurity.HashPassword("123456");
            _logger.LogWarning("User {Email} had no stored password and was assigned the temporary recovery password.", user.Email);
            if (StorageMode == "MySQL")
                _mysql.UpdateColumns("users", "id", user.Id, new Dictionary<string, object?> { ["password"] = user.Password });
            else
                Save("users");
        }
    }

    private void EnsureDefaultSpecialist()
    {
        if (_data.Users.Any(u => u.Role.Equals("specialist", StringComparison.OrdinalIgnoreCase)
            || u.Email.Equals("chuyengia@123", StringComparison.OrdinalIgnoreCase)))
            return;

        using var _ = ServerLogEventHub.BeginFeatureScope("Startup");
        var specialist = new User
        {
            Id = "user-specialist-root",
            Email = "chuyengia@123",
            Password = PasswordSecurity.HashPassword("123456"),
            Name = "Chuyên gia thẩm định",
            Role = "specialist",
            Department = "DAU",
            Expertise = "Thẩm định đề thi & Tư vấn lộ trình CEFR",
            Status = "active"
        };
        _data.Users.Add(specialist);
        if (StorageMode == "MySQL") _mysql.InsertRow("users", specialist);
        else Save("users");
    }

    private void EnsureDefaultFeatureToggles()
    {
        var defaults = new[]
        {
            new FeatureToggle { Key = "vocab_flashcards", Name = "Học từ vựng & Flashcard 3D", Role_Scope = "Sinh viên", Description = "Xem chủ đề, học thẻ từ vựng 3D và ôn tập lặp lại ngắt quãng." },
            new FeatureToggle { Key = "student_exams", Name = "Làm bài kiểm tra & Nộp bài", Role_Scope = "Sinh viên", Description = "Nhận đề thi, làm bài khảo thí và xem kết quả chấm điểm." },
            new FeatureToggle { Key = "ai_generation", Name = "Sinh đề & Flashcard bằng AI", Role_Scope = "Giảng viên / Sinh viên", Description = "Gọi Gemini/Groq AI để tạo chủ đề flashcard và sinh đề kiểm tra tự động." },
            new FeatureToggle { Key = "expert_management", Name = "Soạn, giao đề & Chấm thi CEFR", Role_Scope = "Giảng viên", Description = "Soạn thảo đề kiểm tra, gửi duyệt chuyên gia và chấm bài nộp của sinh viên." },
            new FeatureToggle { Key = "specialist_review", Name = "Thẩm định & duyệt đề kiểm tra", Role_Scope = "Chuyên gia", Description = "Xem bài kiểm tra giảng viên giao để đồng ý hoặc từ chối kèm lý do." },
            new FeatureToggle { Key = "student_consultation", Name = "Tư vấn lộ trình học tập", Role_Scope = "Giảng viên / Chuyên gia / Sinh viên", Description = "Gửi nhận xét, kế hoạch học tập và xem lịch sử tư vấn." },
            new FeatureToggle { Key = "student_registration", Name = "Đăng ký tài khoản sinh viên mới", Role_Scope = "Hệ thống", Description = "Cho phép sinh viên tự đăng ký tài khoản mới từ màn hình đăng nhập." }
        };

        var added = new List<FeatureToggle>();
        foreach (var item in defaults)
        {
            if (_data.Feature_Toggles.Any(f => f.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)))
                continue;
            _data.Feature_Toggles.Add(item);
            added.Add(item);
        }

        if (added.Count > 0)
        {
            if (StorageMode == "MySQL") _mysql.InsertRows("feature_toggles", added);
            else Save("feature_toggles");
        }
    }

    public List<FeatureToggle> GetFeatureToggles() =>
        _data.Feature_Toggles.Select(f => new FeatureToggle
        {
            Key = f.Key,
            Name = f.Name,
            Role_Scope = f.Role_Scope,
            Description = f.Description,
            Is_Enabled = f.Is_Enabled,
            Updated_At = f.Updated_At
        }).ToList();

    public FeatureToggle? GetFeatureToggle(string key) =>
        _data.Feature_Toggles.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public bool IsFeatureEnabled(string key) =>
        GetFeatureToggle(key)?.Is_Enabled ?? true;

    public FeatureToggle? SetFeatureToggle(string key, bool isEnabled)
    {
        lock (_sync)
        {
            var feature = _data.Feature_Toggles.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (feature is null) return null;
            feature.Is_Enabled = isEnabled;
            feature.Updated_At = DateTime.UtcNow.ToString("O");
            if (StorageMode == "MySQL")
            {
                _mysql.UpdateColumns("feature_toggles", "key", feature.Key, new Dictionary<string, object?>
                {
                    ["is_enabled"] = feature.Is_Enabled,
                    ["updated_at"] = feature.Updated_At
                });
            }
            else
            {
                Save("feature_toggles");
            }
            return feature;
        }
    }

    public bool TrySyncToMySql(out string message)
    {
        lock (_sync)
        {
            if (_mysql.TrySync(_data, out message))
            {
                StorageMode = "MySQL";
                return true;
            }
            return false;
        }
    }

    public void UpgradePasswordHash(string userId, string plainPassword)
    {
        lock (_sync)
        {
            var u = _data.Users.FirstOrDefault(x => x.Id == userId);
            if (u is null || PasswordSecurity.IsHashed(u.Password)) return;
            u.Password = PasswordSecurity.HashPassword(plainPassword);
            if (StorageMode == "MySQL")
                _mysql.UpdateColumns("users", "id", u.Id, new Dictionary<string, object?> { ["password"] = u.Password });
            else
                Save("users");
        }
    }

    private DatabaseSchema Load()
    {
        if (File.Exists(_dbPath))
        {
            try
            {
                var text = File.ReadAllText(_dbPath);
                var parsed = JsonSerializer.Deserialize<DatabaseSchema>(text, _jsonOptions);
                if (parsed is not null) return parsed;
            }
            catch { }
        }

        return new DatabaseSchema();
    }

    private void Save(params string[] changedTables)
    {
        if (StorageMode == "MySQL")
        {
            if (changedTables.Length == 0) _mysql.Save(_data);
            else _mysql.SaveTables(_data, changedTables);
            return;
        }

        if (StorageMode == "JSON")
            File.WriteAllText(_dbPath, JsonSerializer.Serialize(_data, _jsonOptions));
    }

    private static bool HasStoredData(DatabaseSchema data) =>
        data.Users.Count + data.Topics.Count + data.Vocab_Cards.Count + data.Video_Sessions.Count
        + data.Video_Words.Count + data.Assignments.Count + data.Submissions.Count
        + data.Consultations.Count + data.Api_Logs.Count > 0;

    public DatabaseSchema Snapshot() => _data;

    public List<Topic> GetTopics()
    {
        var topics = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Topic>("topics")
            : _data.Topics;
        return topics.Select(t =>
        {
            t.Card_Count = _data.Vocab_Cards.Count(c => c.Topic_Id == t.Id);
            return t;
        }).ToList();
    }

    public List<Topic> GetTopicsForUser(string userId)
    {
        var topics = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Topic>("topics", "`owner_user_id` = @uid", new Dictionary<string, object?> { ["@uid"] = userId })
            : _data.Topics.Where(t => string.Equals(t.Owner_User_Id, userId, StringComparison.Ordinal)).ToList();
        return topics.Select(t =>
        {
            t.Card_Count = _data.Vocab_Cards.Count(c => c.Topic_Id == t.Id);
            return t;
        }).ToList();
    }

    public List<Topic> GetAdminCurriculumTopics() => GetTopics()
        .Select(topic => new Topic
        {
            Id = topic.Id,
            Name = (topic.Is_Dau_Curriculum || topic.Name.StartsWith("DAU:", StringComparison.OrdinalIgnoreCase))
                && topic.Name.StartsWith("DAU:", StringComparison.OrdinalIgnoreCase)
                    ? topic.Name[4..].Trim()
                    : topic.Name,
            Created_At = topic.Created_At,
            Card_Count = topic.Card_Count,
            Level = topic.Level,
            Is_Dau_Curriculum = topic.Is_Dau_Curriculum || topic.Name.StartsWith("DAU:", StringComparison.OrdinalIgnoreCase),
            Department = topic.Department
        })
        .ToList();

    public List<Topic> ReplaceDauCurriculum(List<Topic> topics)
    {
        lock (_sync)
        {
            var existingIds = _data.Topics.Where(t => t.Is_Dau_Curriculum || t.Name.StartsWith("DAU:", StringComparison.OrdinalIgnoreCase)).Select(t => t.Id).ToHashSet();
            var incomingIds = topics.Select(t => t.Id).ToHashSet();
            _data.Vocab_Cards = _data.Vocab_Cards.Where(c => !existingIds.Contains(c.Topic_Id) || incomingIds.Contains(c.Topic_Id)).ToList();
            _data.Topics = _data.Topics.Where(t => !existingIds.Contains(t.Id)).ToList();
            foreach (var topic in topics)
            {
                topic.Is_Dau_Curriculum = true;
                if (!topic.Name.StartsWith("DAU:", StringComparison.OrdinalIgnoreCase)) topic.Name = "DAU: " + topic.Name;
                if (string.IsNullOrWhiteSpace(topic.Level)) topic.Level = "B1";
                _data.Topics.Add(topic);
            }
            Save("topics", "vocab_cards");
            return topics;
        }
    }

    public Topic? GetTopic(string id) => _data.Topics.FirstOrDefault(t => t.Id == id);
    public Topic? GetTopicForUser(string id, string userId) => _data.Topics.FirstOrDefault(t => t.Id == id && t.Owner_User_Id == userId);
    public bool IsCardOwnedByUser(string cardId, string userId)
    {
        var card = _data.Vocab_Cards.FirstOrDefault(c => c.Id == cardId);
        return card is not null && GetTopicForUser(card.Topic_Id, userId) is not null;
    }
    public void AddTopic(Topic topic)
    {
        lock (_sync)
        {
            _data.Topics.Insert(0, topic);
            if (StorageMode == "MySQL") _mysql.InsertRow("topics", topic);
            else Save("topics");
        }
    }

    public void DeleteTopic(string topicId)
    {
        lock (_sync)
        {
            _data.Topics = _data.Topics.Where(t => t.Id != topicId).ToList();
            _data.Vocab_Cards = _data.Vocab_Cards.Where(c => c.Topic_Id != topicId).ToList();
            if (StorageMode == "MySQL")
            {
                _mysql.DeleteWhere("vocab_cards", "`topic_id` = @tid", new Dictionary<string, object?> { ["@tid"] = topicId });
                _mysql.DeleteWhere("topics", "`id` = @tid", new Dictionary<string, object?> { ["@tid"] = topicId });
            }
            else
            {
                Save("topics", "vocab_cards");
            }
        }
    }

    public void UpdateTopicCardCount(string topicId)
    {
        lock (_sync)
        {
            var topic = _data.Topics.FirstOrDefault(item => item.Id == topicId);
            if (topic is null) return;
            topic.Card_Count = _data.Vocab_Cards.Count(card => card.Topic_Id == topicId);
            if (StorageMode != "MySQL") Save("topics");
        }
    }

    public List<VocabCard> GetCardsByTopic(string topicId) => StorageMode == "MySQL"
        ? _mysql.SelectWhere<VocabCard>("vocab_cards", "`topic_id` = @tid", new Dictionary<string, object?> { ["@tid"] = topicId })
        : _data.Vocab_Cards.Where(c => c.Topic_Id == topicId).ToList();

    public List<VocabCard> GetAllCards() => _data.Vocab_Cards;

    public void AddCards(IEnumerable<VocabCard> cards)
    {
        var list = cards.ToList();
        lock (_sync)
        {
            _data.Vocab_Cards.AddRange(list);
            if (StorageMode == "MySQL") _mysql.InsertRows("vocab_cards", list);
            else Save("vocab_cards");
        }
    }

    public VocabCard AddCard(VocabCard card)
    {
        lock (_sync)
        {
            _data.Vocab_Cards.Insert(0, card);
            if (StorageMode == "MySQL") _mysql.InsertRow("vocab_cards", card);
            else Save("vocab_cards");
            return card;
        }
    }

    public VocabCard? UpdateCard(string cardId, VocabCard patch)
    {
        lock (_sync)
        {
            var card = _data.Vocab_Cards.FirstOrDefault(c => c.Id == cardId);
            if (card is null) return null;
            card.Word_En = patch.Word_En ?? card.Word_En;
            card.Ipa_En = patch.Ipa_En ?? card.Ipa_En;
            card.Word_Zh = patch.Word_Zh ?? card.Word_Zh;
            card.Pinyin = patch.Pinyin ?? card.Pinyin;
            card.Word_Ja = patch.Word_Ja ?? card.Word_Ja;
            card.Reading_Ja = patch.Reading_Ja ?? card.Reading_Ja;
            card.Meaning_Vi = patch.Meaning_Vi ?? card.Meaning_Vi;
            card.Example_En = patch.Example_En ?? card.Example_En;
            card.Example_Zh = patch.Example_Zh ?? card.Example_Zh;
            card.Example_Ja = patch.Example_Ja ?? card.Example_Ja;
            card.Example_Meaning_Vi = patch.Example_Meaning_Vi ?? card.Example_Meaning_Vi;
            card.Difficulty = patch.Difficulty ?? card.Difficulty;
            if (patch.Note is not null) card.Note = patch.Note;
            if (StorageMode == "MySQL")
            {
                _mysql.UpdateColumns("vocab_cards", "id", card.Id, new Dictionary<string, object?>
                {
                    ["word_en"] = card.Word_En,
                    ["ipa_en"] = card.Ipa_En,
                    ["word_zh"] = card.Word_Zh,
                    ["pinyin"] = card.Pinyin,
                    ["word_ja"] = card.Word_Ja,
                    ["reading_ja"] = card.Reading_Ja,
                    ["meaning_vi"] = card.Meaning_Vi,
                    ["example_en"] = card.Example_En,
                    ["example_zh"] = card.Example_Zh,
                    ["example_ja"] = card.Example_Ja,
                    ["example_meaning_vi"] = card.Example_Meaning_Vi,
                    ["difficulty"] = card.Difficulty,
                    ["note"] = card.Note
                });
            }
            else Save("vocab_cards");
            return card;
        }
    }

    public VocabCard? UpdateCardReview(
        string cardId,
        bool? learned,
        string? note,
        int? reviewCount,
        string? lastReviewedAt,
        string? nextReviewAt,
        int? intervalDays,
        double? easeFactor)
    {
        lock (_sync)
        {
            var card = _data.Vocab_Cards.FirstOrDefault(c => c.Id == cardId);
            if (card is null) return null;
            var updates = new Dictionary<string, object?>();
            if (learned.HasValue) { card.Learned = learned.Value; updates["learned"] = card.Learned; }
            if (note is not null) { card.Note = note; updates["note"] = card.Note; }
            if (reviewCount.HasValue) { card.Review_Count = reviewCount.Value; updates["review_count"] = card.Review_Count; }
            if (lastReviewedAt is not null) { card.Last_Reviewed_At = lastReviewedAt; updates["last_reviewed_at"] = card.Last_Reviewed_At; }
            if (nextReviewAt is not null) { card.Next_Review_At = nextReviewAt; updates["next_review_at"] = card.Next_Review_At; }
            if (intervalDays.HasValue) { card.Interval_Days = intervalDays.Value; updates["interval_days"] = card.Interval_Days; }
            if (easeFactor.HasValue && easeFactor.Value >= 1.3) { card.Ease_Factor = easeFactor.Value; updates["ease_factor"] = card.Ease_Factor; }
            if (StorageMode == "MySQL") _mysql.UpdateColumns("vocab_cards", "id", card.Id, updates);
            else Save("vocab_cards");
            return card;
        }
    }

    public bool DeleteCard(string cardId)
    {
        lock (_sync)
        {
            var c = _data.Vocab_Cards.RemoveAll(c => c.Id == cardId);
            if (StorageMode == "MySQL")
                _mysql.DeleteWhere("vocab_cards", "`id` = @cid", new Dictionary<string, object?> { ["@cid"] = cardId });
            else
                Save("vocab_cards");
            return c > 0;
        }
    }

    public VocabCard? ToggleCardLearned(string cardId)
    {
        lock (_sync)
        {
            var card = _data.Vocab_Cards.FirstOrDefault(c => c.Id == cardId);
            if (card is null) return null;
            card.Learned = !card.Learned;
            if (StorageMode == "MySQL")
                _mysql.UpdateColumns("vocab_cards", "id", card.Id, new Dictionary<string, object?> { ["learned"] = card.Learned });
            else
                Save("vocab_cards");
            return card;
        }
    }

    private static User ToSafeUser(User u) => new()
    {
        Id = u.Id,
        Email = u.Email,
        Name = u.Name,
        Role = u.Role,
        Student_Id = u.Student_Id,
        Department = u.Department,
        Expertise = u.Expertise,
        Target_Cefr = u.Target_Cefr,
        Created_At = u.Created_At,
        Status = u.Status,
        Last_Active = u.Last_Active
    };

    public List<User> GetUsers()
    {
        var users = StorageMode == "MySQL"
            ? _mysql.SelectWhere<User>("users")
            : _data.Users;
        return users.Select(ToSafeUser).ToList();
    }

    public User? GetUser(string id) => _data.Users.FirstOrDefault(x => x.Id == id) is { } user ? ToSafeUser(user) : null;

    public User? GetUserByEmail(string email)
    {
        if (StorageMode == "MySQL")
        {
            var matched = _mysql.SelectWhere<User>("users", "LOWER(`email`) = LOWER(@email)", new Dictionary<string, object?> { ["@email"] = email.Trim() }).FirstOrDefault();
            if (matched is not null) return matched;
        }
        return _data.Users.FirstOrDefault(u => u.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
    }

    public User AddUser(User user)
    {
        lock (_sync)
        {
            _data.Users.RemoveAll(u => u.Email.Equals(user.Email, StringComparison.OrdinalIgnoreCase));
            _data.Users.Add(user);
            if (StorageMode == "MySQL")
            {
                _mysql.DeleteWhere("users", "LOWER(`email`) = LOWER(@email)", new Dictionary<string, object?> { ["@email"] = user.Email });
                _mysql.InsertRow("users", user);
            }
            else Save("users");
            return GetUser(user.Id)!;
        }
    }

    public User? UpdateUser(string id, Dictionary<string, object?> updates)
    {
        lock (_sync)
        {
            var u = _data.Users.FirstOrDefault(x => x.Id == id);
            if (u is null) return null;
            var sqlUpdates = new Dictionary<string, object?>();
            if (updates.TryGetValue("name", out var name) && name is not null) { u.Name = name.ToString()!; sqlUpdates["name"] = u.Name; }
            if (updates.TryGetValue("role", out var role) && role is not null) { u.Role = role.ToString()!; sqlUpdates["role"] = u.Role; }
            if (updates.TryGetValue("department", out var dep)) { u.Department = dep?.ToString(); sqlUpdates["department"] = u.Department; }
            if (updates.TryGetValue("status", out var status) && status is not null) { u.Status = status.ToString()!; sqlUpdates["status"] = u.Status; }
            if (updates.TryGetValue("last_active", out var lastActive)) { u.Last_Active = lastActive?.ToString(); sqlUpdates["last_active"] = u.Last_Active; }
            if (StorageMode == "MySQL") _mysql.UpdateColumns("users", "id", u.Id, sqlUpdates);
            else Save("users");
            return GetUser(id);
        }
    }

    public bool DeleteUser(string id)
    {
        lock (_sync)
        {
            var c = _data.Users.RemoveAll(x => x.Id == id);
            if (StorageMode == "MySQL")
                _mysql.DeleteWhere("users", "`id` = @uid", new Dictionary<string, object?> { ["@uid"] = id });
            else
                Save("users");
            return c > 0;
        }
    }

    public List<Assignment> GetAssignments(string? expertId = null)
    {
        var list = StorageMode == "MySQL"
            ? string.IsNullOrWhiteSpace(expertId)
                ? _mysql.SelectWhere<Assignment>("assignments", null, null, MySqlPersistence.TransformAssignmentRow)
                : _mysql.SelectWhere<Assignment>("assignments", "`expert_id` = @eid", new Dictionary<string, object?> { ["@eid"] = expertId }, MySqlPersistence.TransformAssignmentRow)
            : string.IsNullOrWhiteSpace(expertId)
                ? _data.Assignments
                : _data.Assignments.Where(a => a.Expert_Id == expertId).ToList();
        return list.Select(a =>
        {
            a.Submission_Count = _data.Submissions.Count(s => s.Assignment_Id == a.Id);
            return a;
        }).ToList();
    }

    public List<Assignment> GetStudentAssignments(string studentId)
    {
        var list = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Assignment>(
                "assignments",
                "(`status` = 'published' OR `status` = '' OR `status` IS NULL) AND (`approval_status` = 'approved' OR `approval_status` = '' OR `approval_status` IS NULL) AND (`target_student_id` IS NULL OR `target_student_id` = '' OR `target_student_id` = @sid)",
                new Dictionary<string, object?> { ["@sid"] = studentId },
                MySqlPersistence.TransformAssignmentRow)
            : _data.Assignments
                .Where(a => (a.Status == "published" || string.IsNullOrWhiteSpace(a.Status)) &&
                            (string.IsNullOrWhiteSpace(a.Approval_Status) || a.Approval_Status.Equals("approved", StringComparison.OrdinalIgnoreCase)) &&
                            (string.IsNullOrWhiteSpace(a.Target_Student_Id) || a.Target_Student_Id == studentId))
                .ToList();

        return list.Select(a => SanitizeAssignmentForStudent(a)).ToList();
    }

    public Assignment? GetSanitizedAssignmentForStudent(string id, string studentId)
    {
        var a = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Assignment>("assignments", "`id` = @aid", new Dictionary<string, object?> { ["@aid"] = id }, MySqlPersistence.TransformAssignmentRow).FirstOrDefault()
            : _data.Assignments.FirstOrDefault(x => x.Id == id);
        if (a is null) return null;
        if (a.Status != "published" && !string.IsNullOrWhiteSpace(a.Status)) return null;
        if (!string.IsNullOrWhiteSpace(a.Approval_Status) && !a.Approval_Status.Equals("approved", StringComparison.OrdinalIgnoreCase)) return null;
        if (!string.IsNullOrWhiteSpace(a.Target_Student_Id) && a.Target_Student_Id != studentId) return null;
        return SanitizeAssignmentForStudent(a);
    }

    public List<Assignment> GetAssignmentsForSpecialist()
    {
        var list = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Assignment>(
                "assignments",
                "`status` = 'published' OR `status` = '' OR `status` IS NULL",
                null,
                MySqlPersistence.TransformAssignmentRow)
            : _data.Assignments
                .Where(a => a.Status == "published" || string.IsNullOrWhiteSpace(a.Status))
                .ToList();

        return list
            .OrderBy(a => a.Approval_Status switch
            {
                "pending" => 0,
                "rejected" => 1,
                _ => 2
            })
            .Select(a =>
            {
                a.Submission_Count = _data.Submissions.Count(s => s.Assignment_Id == a.Id);
                return a;
            })
            .ToList();
    }

    public Assignment? ReviewAssignmentApproval(string id, string decision, string? rejectionReason, string reviewerName)
    {
        lock (_sync)
        {
            var a = _data.Assignments.FirstOrDefault(x => x.Id == id);
            if (a is null) return null;
            a.Approval_Status = decision;
            a.Rejection_Reason = decision == "rejected" ? rejectionReason?.Trim() : null;
            a.Reviewed_By = reviewerName;
            a.Reviewed_At = DateTime.UtcNow.ToString("O");
            if (StorageMode == "MySQL")
            {
                _mysql.UpdateColumns("assignments", "id", a.Id, new Dictionary<string, object?>
                {
                    ["approval_status"] = a.Approval_Status,
                    ["rejection_reason"] = a.Rejection_Reason,
                    ["reviewed_by"] = a.Reviewed_By,
                    ["reviewed_at"] = a.Reviewed_At
                });
            }
            else
            {
                Save("assignments");
            }
            return a;
        }
    }

    private static Assignment SanitizeAssignmentForStudent(Assignment source)
    {
        // Tạo bản copy không chứa đáp án đúng để gửi cho sinh viên làm bài
        var copy = JsonSerializer.Deserialize<Assignment>(JsonSerializer.Serialize(source))!;
        if (copy.Exam_Structure is not null)
        {
            foreach (var section in copy.Exam_Structure.Sections)
            {
                foreach (var q in section.Questions)
                {
                    q.Correct_Answer = string.Empty;
                    q.Explanation = null;
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(copy.Reading_Quiz))
        {
            try
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
                var quiz = JsonSerializer.Deserialize<List<ReadingQuizQuestion>>(copy.Reading_Quiz, opts);
                if (quiz is not null)
                {
                    foreach (var q in quiz) q.Correct_Answer = string.Empty;
                    copy.Reading_Quiz = JsonSerializer.Serialize(quiz, opts);
                }
            }
            catch { }
        }
        return copy;
    }

    public Assignment? GetAssignment(string id) => _data.Assignments.FirstOrDefault(a => a.Id == id);

    public Assignment AddAssignment(Assignment assignment)
    {
        lock (_sync)
        {
            _data.Assignments.Insert(0, assignment);
            if (StorageMode == "MySQL") _mysql.InsertRow("assignments", assignment);
            else Save("assignments");
            return assignment;
        }
    }

    public Assignment? UpdateAssignment(string id, AssignmentUpdateDto updates)
    {
        lock (_sync)
        {
            var a = _data.Assignments.FirstOrDefault(x => x.Id == id);
            if (a is null) return null;
            var sqlUpdates = new Dictionary<string, object?>();
            if (!string.IsNullOrWhiteSpace(updates.Title)) { a.Title = updates.Title.Trim(); sqlUpdates["title"] = a.Title; }
            if (!string.IsNullOrWhiteSpace(updates.Skill)) { a.Skill = updates.Skill.Trim().ToLowerInvariant(); sqlUpdates["skill"] = a.Skill; }
            if (!string.IsNullOrWhiteSpace(updates.Target_Level)) { a.Target_Level = updates.Target_Level.Trim(); sqlUpdates["target_level"] = a.Target_Level; }
            if (updates.Duration_Minutes.HasValue && updates.Duration_Minutes.Value > 0) { a.Duration_Minutes = updates.Duration_Minutes.Value; sqlUpdates["duration_minutes"] = a.Duration_Minutes; }
            if (updates.Content is not null) { a.Content = updates.Content.Trim(); sqlUpdates["content"] = a.Content; }
            if (updates.Instructions is not null) { a.Instructions = updates.Instructions.Trim(); sqlUpdates["instructions"] = a.Instructions; }
            if (updates.Reference_Media_Url is not null)
            {
                a.Reference_Media_Url = string.IsNullOrWhiteSpace(updates.Reference_Media_Url) ? null : updates.Reference_Media_Url.Trim();
                sqlUpdates["reference_media_url"] = a.Reference_Media_Url;
            }
            if (updates.Due_Date is not null) { a.Due_Date = updates.Due_Date.Trim(); sqlUpdates["due_date"] = a.Due_Date; }
            if (updates.Max_Score.HasValue && updates.Max_Score.Value > 0) { a.Max_Score = updates.Max_Score.Value; sqlUpdates["max_score"] = a.Max_Score; }
            if (updates.Reading_Quiz is not null) { a.Reading_Quiz = updates.Reading_Quiz; sqlUpdates["reading_quiz"] = a.Reading_Quiz; }
            if (updates.Target_Student_Id is not null) { a.Target_Student_Id = updates.Target_Student_Id; sqlUpdates["target_student_id"] = a.Target_Student_Id; }
            if (updates.Target_Student_Name is not null) { a.Target_Student_Name = updates.Target_Student_Name; sqlUpdates["target_student_name"] = a.Target_Student_Name; }
            if (updates.Topic_Ids is not null) { a.Topic_Ids = updates.Topic_Ids; sqlUpdates["topic_ids_json"] = JsonSerializer.Serialize(a.Topic_Ids); }
            if (updates.Topic_Names is not null) { a.Topic_Names = updates.Topic_Names; sqlUpdates["topic_names_json"] = JsonSerializer.Serialize(a.Topic_Names); }
            if (!string.IsNullOrWhiteSpace(updates.Status)) { a.Status = updates.Status; sqlUpdates["status"] = a.Status; }
            if (updates.Show_Answers.HasValue) { a.Show_Answers = updates.Show_Answers.Value; sqlUpdates["show_answers"] = a.Show_Answers; }
            if (updates.Exam_Structure is not null) { a.Exam_Structure = updates.Exam_Structure; sqlUpdates["exam_structure_json"] = JsonSerializer.Serialize(a.Exam_Structure); }
            if (string.Equals(a.Approval_Status, "rejected", StringComparison.OrdinalIgnoreCase))
            {
                a.Approval_Status = "pending";
                a.Rejection_Reason = null;
                a.Reviewed_By = null;
                a.Reviewed_At = null;
                sqlUpdates["approval_status"] = "pending";
                sqlUpdates["rejection_reason"] = null;
                sqlUpdates["reviewed_by"] = null;
                sqlUpdates["reviewed_at"] = null;
            }
            if (StorageMode == "MySQL") _mysql.UpdateColumns("assignments", "id", a.Id, sqlUpdates);
            else Save("assignments");
            return a;
        }
    }

    public Assignment? PublishAssignment(string id)
    {
        lock (_sync)
        {
            var a = _data.Assignments.FirstOrDefault(x => x.Id == id);
            if (a is null) return null;
            a.Status = "published";
            a.Approval_Status = "pending";
            a.Rejection_Reason = null;
            a.Reviewed_By = null;
            a.Reviewed_At = null;
            if (StorageMode == "MySQL")
                _mysql.UpdateColumns("assignments", "id", a.Id, new Dictionary<string, object?>
                {
                    ["status"] = "published",
                    ["approval_status"] = "pending",
                    ["rejection_reason"] = null,
                    ["reviewed_by"] = null,
                    ["reviewed_at"] = null
                });
            else
                Save("assignments");
            return a;
        }
    }

    public Assignment? SetShowAnswers(string id, bool showAnswers)
    {
        lock (_sync)
        {
            var a = _data.Assignments.FirstOrDefault(x => x.Id == id);
            if (a is null) return null;
            a.Show_Answers = showAnswers;
            if (StorageMode == "MySQL")
                _mysql.UpdateColumns("assignments", "id", a.Id, new Dictionary<string, object?> { ["show_answers"] = showAnswers });
            else
                Save("assignments");
            return a;
        }
    }

    public bool DeleteAssignment(string id)
    {
        lock (_sync)
        {
            var c = _data.Assignments.RemoveAll(a => a.Id == id);
            if (StorageMode == "MySQL")
                _mysql.DeleteWhere("assignments", "`id` = @aid", new Dictionary<string, object?> { ["@aid"] = id });
            else
                Save("assignments");
            return c > 0;
        }
    }

    public List<Submission> GetSubmissions(string? studentId = null, string? assignmentId = null, string? status = null)
    {
        var list = _data.Submissions.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(studentId)) list = list.Where(s => s.Student_Id == studentId);
        if (!string.IsNullOrWhiteSpace(assignmentId)) list = list.Where(s => s.Assignment_Id == assignmentId);
        if (!string.IsNullOrWhiteSpace(status)) list = list.Where(s => s.Status == status);
        return list.Select(s =>
        {
            var assign = GetAssignment(s.Assignment_Id);
            s.Show_Answers = assign?.Show_Answers ?? false;
            if (s.Exam_Review is null && assign?.Exam_Structure is not null)
                s.Exam_Review = assign.Exam_Structure;
            if (assign?.Exam_Structure is not null)
                PopulateExamAnswerQuestions(s, assign.Exam_Structure);
            return s;
        }).ToList();
    }

    public List<Submission> GetSubmissionsForStudent(string studentId)
    {
        var list = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Submission>("submissions", "`student_id` = @sid", new Dictionary<string, object?> { ["@sid"] = studentId }, MySqlPersistence.TransformSubmissionRow)
            : _data.Submissions.Where(s => s.Student_Id == studentId).ToList();
        return list.Select(s => SanitizeSubmissionForStudent(s)).ToList();
    }

    public List<Submission> GetSubmissionsForExpert(string expertId)
    {
        var list = StorageMode == "MySQL"
            ? _mysql.SelectWhere<Submission>("submissions", null, null, MySqlPersistence.TransformSubmissionRow)
            : _data.Submissions;
        return list
            .Where(submission => GetAssignment(submission.Assignment_Id)?.Expert_Id == expertId)
            .Select(s =>
            {
                var assign = GetAssignment(s.Assignment_Id);
                s.Show_Answers = assign?.Show_Answers ?? false;
                if (s.Exam_Review is null && assign?.Exam_Structure is not null)
                    s.Exam_Review = assign.Exam_Structure;
                if (assign?.Exam_Structure is not null)
                    PopulateExamAnswerQuestions(s, assign.Exam_Structure);
                return s;
            })
            .ToList();
    }

    public Submission? GetSanitizedSubmissionForStudent(string id, string studentId)
    {
        var s = _data.Submissions.FirstOrDefault(x => x.Id == id && x.Student_Id == studentId);
        if (s is null) return null;
        return SanitizeSubmissionForStudent(s);
    }

    private static void PopulateExamAnswerQuestions(Submission submission, ExamStructure exam)
    {
        foreach (var answer in submission.Exam_Answers)
        {
            var section = exam.Sections.FirstOrDefault(item => item.Section_Id == answer.Section_Id)
                ?? exam.Sections.FirstOrDefault(item => item.Questions.Any(question => question.Question_Number == answer.Question_Number));
            var question = section?.Questions.FirstOrDefault(item => item.Question_Number == answer.Question_Number);
            if (section is null || question is null) continue;
            answer.Section_Title = section.Title;
            answer.Question_Text = question.Question_Text;
            answer.Options = question.Options;
        }
    }

    private Submission SanitizeSubmissionForStudent(Submission source)
    {
        var copy = JsonSerializer.Deserialize<Submission>(JsonSerializer.Serialize(source))!;
        var assign = GetAssignment(copy.Assignment_Id);
        bool isSubmittedExam = copy.Skill.Equals("exam", StringComparison.OrdinalIgnoreCase)
            && copy.Status.Equals("submitted", StringComparison.OrdinalIgnoreCase);
        bool showAnswers = assign?.Show_Answers == true || isSubmittedExam;
        copy.Show_Answers = showAnswers;
        if (assign?.Exam_Structure is not null)
            PopulateExamAnswerQuestions(copy, assign.Exam_Structure);

        if (showAnswers)
        {
            copy.Exam_Review = assign?.Exam_Structure;
        }
        else
        {
            copy.Exam_Review = null;
            if (copy.Exam_Answers is not null)
            {
                foreach (var a in copy.Exam_Answers)
                {
                    a.Correct_Answer = null;
                }
            }
        }
        return copy;
    }

    public Submission? GetSubmission(string id)
    {
        var s = _data.Submissions.FirstOrDefault(x => x.Id == id);
        if (s is not null)
        {
            var assign = GetAssignment(s.Assignment_Id);
            s.Show_Answers = assign?.Show_Answers ?? false;
            if (s.Exam_Review is null && assign?.Exam_Structure is not null)
                s.Exam_Review = assign.Exam_Structure;
        }
        return s;
    }

    public Submission? AddExamSubmissionOnce(Submission submission)
    {
        lock (_sync)
        {
            if (_data.Submissions.Any(existing => existing.Assignment_Id == submission.Assignment_Id
                && existing.Student_Id == submission.Student_Id))
                return null;
            return AddSubmission(submission);
        }
    }

    public Submission AddSubmission(Submission submission)
    {
        lock (_sync)
        {
            var assign = GetAssignment(submission.Assignment_Id);
            if (assign?.Exam_Structure is not null)
            {
                submission.Skill = "exam";
                submission.Assignment_Title = assign.Title;
                double totalPoints = 0;
                var gradedAnswers = new List<StudentExamAnswer>();
                var sectionPoints = new Dictionary<string, double>();

                var submittedAnswerList = submission.Exam_Answers ?? new List<StudentExamAnswer>();
                var submittedAnswers = submittedAnswerList
                    .GroupBy(answer => (answer.Section_Id, answer.Question_Number))
                    .ToDictionary(group => group.Key, group => group.First());

                foreach (var section in assign.Exam_Structure.Sections)
                {
                    double secEarned = 0;
                    foreach (var q in section.Questions)
                    {
                        submittedAnswers.TryGetValue((section.Section_Id, q.Question_Number), out var submittedAnswer);
                        if (submittedAnswer is null)
                            submittedAnswer = submittedAnswerList.FirstOrDefault(answer =>
                                answer.Question_Number == q.Question_Number && string.IsNullOrWhiteSpace(answer.Section_Id));
                        var studentAns = submittedAnswer?.Selected_Answer?.Trim() ?? "";

                        bool isCorrect = false;
                        if (section.Section_Type.Equals("word_ordering", StringComparison.OrdinalIgnoreCase))
                        {
                            var normStudent = NormalizeSentence(studentAns);
                            var normCorrect = NormalizeSentence(q.Correct_Answer);
                            isCorrect = !string.IsNullOrWhiteSpace(normStudent) && normStudent.Equals(normCorrect, StringComparison.OrdinalIgnoreCase);
                        }
                        else
                        {
                            var cleanStudent = CleanOptionLetter(studentAns);
                            var cleanCorrect = CleanOptionLetter(q.Correct_Answer);
                            isCorrect = !string.IsNullOrWhiteSpace(cleanStudent) && cleanStudent.Equals(cleanCorrect, StringComparison.OrdinalIgnoreCase);
                        }

                        double earned = isCorrect ? q.Points : 0.0;
                        secEarned += earned;
                        totalPoints += earned;

                        gradedAnswers.Add(new StudentExamAnswer
                        {
                            Question_Number = q.Question_Number,
                            Section_Id = section.Section_Id,
                            Section_Title = section.Title,
                            Question_Text = q.Question_Text,
                            Options = q.Options,
                            Selected_Answer = studentAns,
                            Correct_Answer = q.Correct_Answer,
                            Is_Correct = isCorrect,
                            Earned_Points = Math.Round(earned, 2),
                            Max_Points = q.Points
                        });
                    }
                    sectionPoints[section.Section_Id] = Math.Round(secEarned, 2);
                }

                submission.Exam_Answers = gradedAnswers;
                submission.Section_Scores = sectionPoints;
                submission.Auto_Score = Math.Round(totalPoints, 2);
                submission.Score = submission.Auto_Score;
                submission.Status = "submitted";
                submission.Exam_Review = assign.Exam_Structure;
            }
            else if (submission.Skill.Equals("reading", StringComparison.OrdinalIgnoreCase)
                     || submission.Skill.Equals("listening", StringComparison.OrdinalIgnoreCase))
            {
                if (assign is not null && !string.IsNullOrWhiteSpace(assign.Reading_Quiz) && !string.IsNullOrWhiteSpace(submission.Reading_Answers))
                {
                    try
                    {
                        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
                        var questions = JsonSerializer.Deserialize<List<ReadingQuizQuestion>>(assign.Reading_Quiz, opts);
                        var answers = JsonSerializer.Deserialize<Dictionary<string, string>>(submission.Reading_Answers, opts);
                        if (questions is not null && questions.Count > 0 && answers is not null)
                        {
                            int correct = 0;
                            foreach (var q in questions)
                            {
                                if (answers.TryGetValue(q.Id.ToString(), out var ans)
                                    && CleanOptionLetter(ans).Equals(CleanOptionLetter(q.Correct_Answer), StringComparison.OrdinalIgnoreCase))
                                {
                                    correct++;
                                }
                            }
                            submission.Reading_Auto_Score = Math.Round((double)correct / questions.Count * 5.0, 1);
                        }
                    }
                    catch { }
                }
            }

            _data.Submissions.Insert(0, submission);
            if (StorageMode == "MySQL") _mysql.InsertRow("submissions", submission);
            else Save("submissions");
            return submission;
        }
    }

    private static string CleanOptionLetter(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var t = input.Trim();
        if (t.Length >= 2 && (t[1] == '.' || t[1] == ')' || t[1] == ' ' || t[1] == ':'))
            return t[..1].ToUpperInvariant();
        if (t.Length == 1) return t.ToUpperInvariant();
        return t;
    }

    private static string NormalizeSentence(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var trimmed = s.Trim().TrimEnd('.', '!', '?', ';', ',');
        return System.Text.RegularExpressions.Regex.Replace(trimmed, @"\s+", " ");
    }

    public Submission? GradeSubmission(string id, double score, string feedback, string gradedBy, string? assessedLevel)
    {
        lock (_sync)
        {
            var s = _data.Submissions.FirstOrDefault(x => x.Id == id);
            if (s is null) return null;
            s.Score = Math.Clamp(score, 0.0, 10.0);
            s.Feedback = feedback;
            s.Graded_By = gradedBy;
            s.Graded_At = DateTime.UtcNow.ToString("O");
            s.Status = "graded";
            s.Assessed_Level = assessedLevel ?? "B2";
            if (StorageMode == "MySQL")
            {
                _mysql.UpdateColumns("submissions", "id", s.Id, new Dictionary<string, object?>
                {
                    ["score"] = s.Score,
                    ["feedback"] = s.Feedback,
                    ["graded_by"] = s.Graded_By,
                    ["graded_at"] = s.Graded_At,
                    ["status"] = s.Status,
                    ["assessed_level"] = s.Assessed_Level
                });
            }
            else Save("submissions");
            return s;
        }
    }

    public List<Consultation> GetConsultations(string? studentId = null)
    {
        if (StorageMode == "MySQL")
        {
            return string.IsNullOrWhiteSpace(studentId)
                ? _mysql.SelectWhere<Consultation>("consultations", null, null, MySqlPersistence.TransformConsultationRow)
                : _mysql.SelectWhere<Consultation>("consultations", "`student_id` = @sid", new Dictionary<string, object?> { ["@sid"] = studentId }, MySqlPersistence.TransformConsultationRow);
        }
        if (string.IsNullOrWhiteSpace(studentId)) return _data.Consultations;
        return _data.Consultations.Where(c => c.Student_Id == studentId).ToList();
    }

    public Consultation AddConsultation(Consultation consultation)
    {
        lock (_sync)
        {
            _data.Consultations.Insert(0, consultation);
            if (StorageMode == "MySQL") _mysql.InsertRow("consultations", consultation);
            else Save("consultations");
            return consultation;
        }
    }

    public List<object> GetStudentProgress()
    {
        var students = StorageMode == "MySQL"
            ? _mysql.SelectWhere<User>("users", "`role` = 'student'")
            : _data.Users.Where(u => u.Role == "student").ToList();
        return students.Select(s =>
        {
            var topicIds = _data.Topics
                .Where(t => string.Equals(t.Owner_User_Id, s.Id, StringComparison.Ordinal))
                .Select(t => t.Id)
                .ToHashSet();
            var studentCards = _data.Vocab_Cards.Where(c => topicIds.Contains(c.Topic_Id)).ToList();
            var allCards = studentCards.Count;
            var learned = studentCards.Count(c => c.Learned);
            var subs = _data.Submissions.Where(x => x.Student_Id == s.Id).ToList();
            var graded = subs.Where(x => x.Score.HasValue).ToList();
            var avg = graded.Count > 0 ? graded.Average(x => x.Score!.Value) : 0;
            return new
            {
                user = GetUser(s.Id),
                total_cards = allCards,
                learned_cards = learned,
                retention_rate = allCards == 0 ? 0 : (int)Math.Round((double)learned / allCards * 100),
                submissions_count = subs.Count,
                average_score = Math.Round(avg, 1),
                assessed_cefr = graded.FirstOrDefault()?.Assessed_Level ?? s.Target_Cefr ?? "B2",
                recent_activity = s.Last_Active ?? "Gần đây"
            };
        }).Cast<object>().ToList();
    }

    public AiConfig GetAiConfig()
    {
        if (string.IsNullOrWhiteSpace(_data.Ai_Config.Model_Name))
            _data.Ai_Config.Model_Name = "gemini-2.5-flash";
        return _data.Ai_Config;
    }
    public AiConfig UpdateAiConfig(AiConfig cfg) { lock (_sync) { _data.Ai_Config = cfg; Save("ai_config"); return _data.Ai_Config; } }

    public List<ApiLog> GetApiLogs(int limit = 500) => _data.Api_Logs
        .Take(Math.Clamp(limit, 0, 500))
        .ToList();

    public void AddApiLog(ApiLog log)
    {
        bool trimNeeded;
        lock (_sync)
        {
            _data.Api_Logs.Insert(0, log);
            trimNeeded = _data.Api_Logs.Count > 500;
            if (trimNeeded) _data.Api_Logs = _data.Api_Logs.Take(500).ToList();
            if (StorageMode == "JSON")
                File.WriteAllText(_dbPath, JsonSerializer.Serialize(_data, _jsonOptions));
        }

        if (StorageMode == "MySQL")
        {
            if (trimNeeded) lock (_sync) _mysql.SaveTables(_data, "api_logs");
            else _mysql.InsertApiLog(log);
        }
    }

    public object GetAdminStats()
    {
        if (StorageMode == "MySQL")
        {
            var students = _mysql.SelectCount("users", "`role` = 'student'");
            var experts = _mysql.SelectCount("users", "`role` = 'expert'");
            var specialists = _mysql.SelectCount("users", "`role` = 'specialist'");
            return new
            {
                total_students = students,
                total_experts = experts,
                total_specialists = specialists,
                total_topics = _mysql.SelectCount("topics"),
                total_cards = _mysql.SelectCount("vocab_cards"),
                total_assignments = _mysql.SelectCount("assignments"),
                total_submissions = _mysql.SelectCount("submissions"),
                total_api_calls = _mysql.SelectCount("api_logs"),
                active_users_today = students + experts + specialists + 1
            };
        }
        var localStudents = _data.Users.Count(u => u.Role == "student");
        var localExperts = _data.Users.Count(u => u.Role == "expert");
        var localSpecialists = _data.Users.Count(u => u.Role == "specialist");
        return new
        {
            total_students = localStudents,
            total_experts = localExperts,
            total_specialists = localSpecialists,
            total_topics = _data.Topics.Count,
            total_cards = _data.Vocab_Cards.Count,
            total_assignments = _data.Assignments.Count,
            total_submissions = _data.Submissions.Count,
            total_api_calls = _data.Api_Logs.Count,
            active_users_today = localStudents + localExperts + localSpecialists + 1
        };
    }

    public List<object> GetRoleActivities(int limit = 250)
    {
        var users = StorageMode == "MySQL" ? _mysql.SelectWhere<User>("users") : _data.Users;
        var topics = StorageMode == "MySQL" ? _mysql.SelectWhere<Topic>("topics") : _data.Topics;
        var cards = StorageMode == "MySQL" ? _mysql.SelectWhere<VocabCard>("vocab_cards") : _data.Vocab_Cards;
        var assignments = StorageMode == "MySQL" ? _mysql.SelectWhere<Assignment>("assignments", null, null, MySqlPersistence.TransformAssignmentRow) : _data.Assignments;
        var submissions = StorageMode == "MySQL" ? _mysql.SelectWhere<Submission>("submissions", null, null, MySqlPersistence.TransformSubmissionRow) : _data.Submissions;
        var consultations = StorageMode == "MySQL" ? _mysql.SelectWhere<Consultation>("consultations", null, null, MySqlPersistence.TransformConsultationRow) : _data.Consultations;

        var usersById = users.ToDictionary(u => u.Id, StringComparer.Ordinal);
        var usersByName = users
            .GroupBy(u => u.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var topicsById = topics.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var items = new List<(DateTimeOffset SortTime, object Payload)>();

        void AddItem(string? timestamp, string role, string roleLabel, string actorName, string? actorEmail, string actionType, string targetName, string description)
        {
            var parsed = DateTimeOffset.TryParse(timestamp, out var dt) ? dt : DateTimeOffset.MinValue;
            items.Add((parsed, new
            {
                timestamp = timestamp ?? string.Empty,
                role,
                role_label = roleLabel,
                actor_name = actorName,
                actor_email = actorEmail,
                action_type = actionType,
                target_name = targetName,
                description
            }));
        }

        // 1. Hoạt động của Sinh viên: tạo chủ đề & ôn tập flashcard & nộp bài
        foreach (var topic in topics)
        {
            if (string.IsNullOrWhiteSpace(topic.Owner_User_Id)) continue;
            usersById.TryGetValue(topic.Owner_User_Id, out var owner);
            var cardCount = cards.Count(c => c.Topic_Id == topic.Id);
            AddItem(
                topic.Created_At,
                "student",
                "Sinh viên",
                owner?.Name ?? "Sinh viên",
                owner?.Email,
                "Tạo chủ đề từ vựng",
                topic.Name,
                $"Chủ đề «{topic.Name}» ({topic.Level ?? "B1"}), {cardCount} thẻ từ vựng.");
        }

        foreach (var card in cards.Where(c => !string.IsNullOrWhiteSpace(c.Last_Reviewed_At)))
        {
            topicsById.TryGetValue(card.Topic_Id, out var topic);
            User? owner = null;
            if (topic?.Owner_User_Id is not null) usersById.TryGetValue(topic.Owner_User_Id, out owner);
            AddItem(
                card.Last_Reviewed_At,
                "student",
                "Sinh viên",
                owner?.Name ?? "Sinh viên",
                owner?.Email,
                "Ôn tập Flashcard",
                card.Word_En,
                $"Từ «{card.Word_En}» ({topic?.Name ?? "Chủ đề"}) • Lượt ôn: {card.Review_Count} • {(card.Learned ? "Đã thuộc" : "Đang học")}");
        }

        foreach (var sub in submissions)
        {
            usersById.TryGetValue(sub.Student_Id, out var student);
            var scoreText = sub.Score.HasValue ? $" • Điểm: {sub.Score.Value:F1}" : "";
            AddItem(
                sub.Submitted_At,
                "student",
                "Sinh viên",
                sub.Student_Name,
                student?.Email,
                "Nộp bài kiểm tra",
                sub.Assignment_Title,
                $"Kỹ năng: {sub.Skill} • Trạng thái: {sub.Status}{scoreText}");

            if (!string.IsNullOrWhiteSpace(sub.Graded_At))
            {
                User? grader = null;
                if (!string.IsNullOrWhiteSpace(sub.Graded_By)) usersByName.TryGetValue(sub.Graded_By.Trim(), out grader);
                AddItem(
                    sub.Graded_At,
                    "expert",
                    "Giảng viên",
                    sub.Graded_By ?? "Giảng viên",
                    grader?.Email,
                    "Chấm bài & đánh giá",
                    $"{sub.Student_Name} - {sub.Assignment_Title}",
                    $"Điểm: {sub.Score?.ToString("F1") ?? "-"} • CEFR: {sub.Assessed_Level ?? "B2"} • {sub.Feedback}");
            }
        }

        // 2. Hoạt động của Giảng viên (giao đề) & Chuyên gia (thẩm định đề)
        foreach (var assign in assignments)
        {
            usersById.TryGetValue(assign.Expert_Id, out var lecturer);
            var targetStudent = string.IsNullOrWhiteSpace(assign.Target_Student_Name) ? "Toàn bộ sinh viên" : assign.Target_Student_Name;
            AddItem(
                assign.Created_At,
                "expert",
                "Giảng viên",
                assign.Expert_Name,
                lecturer?.Email,
                assign.Status == "draft" ? "Tạo đề nháp" : "Giao bài kiểm tra",
                $"{assign.Title} → {targetStudent}",
                $"Kỹ năng: {assign.Skill} • CEFR: {assign.Target_Level} • Duyệt: {assign.Approval_Status}");

            if (!string.IsNullOrWhiteSpace(assign.Reviewed_At))
            {
                User? reviewer = null;
                if (!string.IsNullOrWhiteSpace(assign.Reviewed_By)) usersByName.TryGetValue(assign.Reviewed_By.Trim(), out reviewer);
                var isRejected = string.Equals(assign.Approval_Status, "rejected", StringComparison.OrdinalIgnoreCase);
                AddItem(
                    assign.Reviewed_At,
                    "specialist",
                    "Chuyên gia",
                    assign.Reviewed_By ?? "Chuyên gia",
                    reviewer?.Email,
                    isRejected ? "Từ chối bài kiểm tra" : "Đồng ý bài kiểm tra",
                    assign.Title,
                    isRejected
                        ? $"Từ chối đề của {assign.Expert_Name}. Lý do: {assign.Rejection_Reason}"
                        : $"Phê duyệt đề của {assign.Expert_Name} giao cho {targetStudent}");
            }
        }

        // 3. Hoạt động Tư vấn của Giảng viên hoặc Chuyên gia
        foreach (var consult in consultations)
        {
            usersById.TryGetValue(consult.Expert_Id, out var sender);
            var senderRole = sender?.Role?.ToLowerInvariant() == "specialist" ? "specialist" : "expert";
            var senderRoleLabel = senderRole == "specialist" ? "Chuyên gia" : "Giảng viên";
            AddItem(
                consult.Created_At,
                senderRole,
                senderRoleLabel,
                consult.Expert_Name,
                sender?.Email,
                "Tư vấn sinh viên",
                consult.Student_Name,
                $"CEFR: {consult.Current_Level} → {consult.Recommended_Level} • {consult.Advice}");
        }

        return items
            .OrderByDescending(x => x.SortTime)
            .Take(Math.Clamp(limit, 1, 500))
            .Select(x => x.Payload)
            .ToList();
    }

    public List<VideoSession> GetVideoSessions() => _data.Video_Sessions.Select(s =>
    {
        s.Words_Count = _data.Video_Words.Count(w => w.Session_Id == s.Id);
        return s;
    }).ToList();

    public VideoSession? GetVideoSession(string sessionOrVideoId) => _data.Video_Sessions.FirstOrDefault(s => s.Id == sessionOrVideoId || s.Video_Id == sessionOrVideoId);
    public List<VideoWord> GetVideoWords(string sessionId) => _data.Video_Words.Where(w => w.Session_Id == sessionId).OrderBy(w => w.Timestamp_Sec).ToList();
    public VideoSession AddVideoSession(VideoSession session) { lock (_sync) { _data.Video_Sessions.RemoveAll(x => x.Id == session.Id); _data.Video_Sessions.Insert(0, session); Save("video_sessions"); return session; } }
    public void AddVideoWords(IEnumerable<VideoWord> words) { lock (_sync) { var ids = words.Select(w => w.Id).ToHashSet(); _data.Video_Words = _data.Video_Words.Where(w => !ids.Contains(w.Id)).ToList(); _data.Video_Words.AddRange(words); Save("video_words"); } }
    public VideoSession? UpdateVideoSubtitles(string sessionId, List<SubtitleItem> subtitles)
    {
        lock (_sync)
        {
            var s = GetVideoSession(sessionId);
            if (s is null) return null;
            s.Subtitles = subtitles;
            Save("video_sessions");
            return s;
        }
    }
}
