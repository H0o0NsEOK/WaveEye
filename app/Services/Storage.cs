using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WaveEye.Services;

/// <summary>키-값 저장소 추상화. 기본은 기기 Preferences, 백엔드 연결 시 서버 저장소로 교체한다.</summary>
public interface IKeyValueStore
{
    string? Get(string key);
    void Set(string key, string? value);
}

public sealed class PreferencesStore : IKeyValueStore
{
    public string? Get(string key) => Preferences.Default.Get<string?>(key, null);
    public void Set(string key, string? value)
    {
        if (value is null) Preferences.Default.Remove(key);
        else Preferences.Default.Set(key, value);
    }
}

/// <summary>회원가입·로그인. Supabase Auth 연결 시 이 인터페이스의 구현만 바꾸면 된다.</summary>
public interface IAuthService
{
    string? CurrentEmail { get; }
    bool IsSignedIn { get; }
    Task<AuthResult> SignInAsync(string emailOrId, string password);
    Task<AuthResult> SignUpAsync(string email, string password);
    void SignOut();
}

/// <summary>NetworkError: 인터넷 연결 문제, Unknown: 그 밖의 서버 오류(서버 구현에서만 발생)</summary>
public enum AuthResult { Success, InvalidCredentials, EmailInUse, WeakPassword, InvalidEmail, NetworkError, Unknown }

/// <summary>기기 내 계정 저장(비밀번호는 솔트+SHA-256 해시로만 보관).</summary>
public sealed class LocalAuthService : IAuthService
{
    const string AccountsKey = "auth.accounts";
    const string SessionKey = "auth.session";
    readonly IKeyValueStore store;

    public LocalAuthService(IKeyValueStore store) => this.store = store;

    public string? CurrentEmail => store.Get(SessionKey);
    public bool IsSignedIn => !string.IsNullOrEmpty(CurrentEmail);

    Dictionary<string, string> Accounts()
        => JsonSerializer.Deserialize<Dictionary<string, string>>(store.Get(AccountsKey) ?? "{}") ?? new();

    static string Hash(string email, string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"waveeye:{email.ToLowerInvariant()}:{password}"));
        return Convert.ToHexString(bytes);
    }

    public static bool IsValidEmail(string email)
        => email.Length >= 5 && email.Contains('@') && email.IndexOf('@') > 0 && email.LastIndexOf('.') > email.IndexOf('@') + 1 && !email.EndsWith('.');

    /// <summary>비밀번호 기준(검토용 제안): 8자 이상, 영문과 숫자 포함.</summary>
    public static bool IsStrongPassword(string pw)
        => pw.Length >= 8 && pw.Any(char.IsLetter) && pw.Any(char.IsDigit);

    public Task<AuthResult> SignInAsync(string emailOrId, string password)
    {
        var key = emailOrId.Trim().ToLowerInvariant();
        var accounts = Accounts();
        if (!accounts.TryGetValue(key, out var hash) || hash != Hash(key, password))
            return Task.FromResult(AuthResult.InvalidCredentials);
        store.Set(SessionKey, key);
        return Task.FromResult(AuthResult.Success);
    }

    public Task<AuthResult> SignUpAsync(string email, string password)
    {
        var key = email.Trim().ToLowerInvariant();
        if (!IsValidEmail(key)) return Task.FromResult(AuthResult.InvalidEmail);
        if (!IsStrongPassword(password)) return Task.FromResult(AuthResult.WeakPassword);
        var accounts = Accounts();
        if (accounts.ContainsKey(key)) return Task.FromResult(AuthResult.EmailInUse);
        accounts[key] = Hash(key, password);
        store.Set(AccountsKey, JsonSerializer.Serialize(accounts));
        store.Set(SessionKey, key);
        return Task.FromResult(AuthResult.Success);
    }

    public void SignOut() => store.Set(SessionKey, null);
}

/// <summary>프로필(연령대·성별, 선택 정보).</summary>
public sealed class ProfileService
{
    readonly IKeyValueStore store;
    public ProfileService(IKeyValueStore store) => this.store = store;

    public UserProfile Load(string email)
        => JsonSerializer.Deserialize<UserProfile>(store.Get($"profile.{email}") ?? "null") ?? new UserProfile { Email = email };

    public void Save(UserProfile profile) => store.Set($"profile.{profile.Email}", JsonSerializer.Serialize(profile));
}

/// <summary>측정 기록 저장소. 서버 연결 시 measurement_sessions / measurement_summaries 조회로 교체.</summary>
public interface IRecordRepository
{
    IReadOnlyList<MeasurementRecord> All(string userEmail);
    Task SaveAsync(string userEmail, MeasurementRecord record);
    /// <summary>서버에서 목록을 새로 받아온다(기기 내 구현은 할 일 없음).</summary>
    Task RefreshAsync();
    Task DeleteAsync(string userEmail, MeasurementRecord record);

    /// <summary>분석 대기·분석 중·최근 실패한 측정(RefreshAsync 때 함께 받음). 기기 내 구현은 항상 비어 있다.</summary>
    IReadOnlyList<PendingMeasurement> Pending => Array.Empty<PendingMeasurement>();

    /// <summary>결과가 없는 측정 삭제(실패 카드 지우기). 기기 내 구현은 할 일 없음.</summary>
    Task DeletePendingAsync(PendingMeasurement pending) => Task.CompletedTask;

    /// <summary>
    /// 측정 메모(상황 태그 코드 + 컨디션 1~5) 저장. 덮어쓰기이며, 성공하면 record.Tags·Condition이 저장된 값으로 바뀐다(2026-11-24).
    /// 서버 구현은 PUT /measurements/{id}/note, 기기 내 구현은 기록에 바로 저장.
    /// </summary>
    Task SaveNoteAsync(string userEmail, MeasurementRecord record, IReadOnlyList<string> tags, int? condition);
}

public sealed class LocalRecordRepository : IRecordRepository
{
    readonly IKeyValueStore store;
    public LocalRecordRepository(IKeyValueStore store) => this.store = store;

    public IReadOnlyList<MeasurementRecord> All(string userEmail)
        => (JsonSerializer.Deserialize<List<MeasurementRecord>>(store.Get($"records.{userEmail}") ?? "[]") ?? new())
            .OrderByDescending(r => r.MeasuredAt).ToList();

    public Task SaveAsync(string userEmail, MeasurementRecord record)
    {
        var list = All(userEmail).ToList();
        list.RemoveAll(r => r.SessionId == record.SessionId);
        list.Add(record);
        store.Set($"records.{userEmail}", JsonSerializer.Serialize(list));
        return Task.CompletedTask;
    }

    public Task RefreshAsync() => Task.CompletedTask;

    public Task DeleteAsync(string userEmail, MeasurementRecord record)
    {
        var list = All(userEmail).ToList();
        list.RemoveAll(r => r.SessionId == record.SessionId);
        store.Set($"records.{userEmail}", JsonSerializer.Serialize(list));
        return Task.CompletedTask;
    }

    public Task SaveNoteAsync(string userEmail, MeasurementRecord record, IReadOnlyList<string> tags, int? condition)
    {
        if (condition is < WaveEye.Analysis.MeasurementNote.ConditionMin or > WaveEye.Analysis.MeasurementNote.ConditionMax)
            throw new ArgumentOutOfRangeException(nameof(condition));
        record.Tags = WaveEye.Analysis.MeasurementNote.Normalize(tags);
        record.Condition = condition;
        return SaveAsync(userEmail, record);
    }
}
