using System.Net.Http.Json;
using System.Text.Json;

namespace WaveEye.Services;

/// <summary>
/// Supabase Auth 로그인·회원가입·토큰 갱신. (SDK 없이 Supabase Auth REST API를 직접 호출)
///
/// - access token: 백엔드·Storage 호출에 붙이는 출입증. 1시간 정도면 만료된다.
/// - refresh token: 만료된 access token을 새로 받는 데 쓰는 값. 한 번 쓰면 새 값으로 바뀐다.
/// 두 토큰은 SecureStorage(기기의 암호화 저장소)에, 로그인 여부 표시와 이메일만 Preferences에 둔다.
/// </summary>
public static class SupabaseAuth
{
    const string AccessKey = "auth_access_token";
    const string RefreshKey = "auth_refresh_token";
    const string ExpiresKey = "auth_expires_at";
    const string UserIdKey = "auth_user_id";
    const string EmailKey = "auth_email";

    static readonly HttpClient Http = new() { BaseAddress = new Uri(AppConfig.SupabaseUrl), Timeout = TimeSpan.FromSeconds(30) };
    static readonly SemaphoreSlim RefreshLock = new(1, 1);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>로그인 기록이 있는지 (앱 시작 화면 결정용. 토큰 유효성은 API 호출 때 확인)</summary>
    public static bool IsSignedIn => Preferences.Default.ContainsKey(UserIdKey);
    public static string? Email => Preferences.Default.Get<string?>(EmailKey, null);

    public static Task SignInAsync(string email, string password) =>
        RequestSessionAsync("/auth/v1/token?grant_type=password", new { email = email.Trim(), password });

    /// <summary>
    /// 회원가입. Supabase에서 "Confirm email"을 꺼 두었으므로 가입 즉시 로그인 상태가 된다.
    /// (켜져 있으면 세션 없이 응답 → 메일 확인 안내)
    /// </summary>
    public static async Task SignUpAsync(string email, string password)
    {
        using var response = await Send(HttpMethod.Post, "/auth/v1/signup", new { email = email.Trim(), password });
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw ToAuthError(response, body);

        var session = JsonSerializer.Deserialize<AuthSession>(body, Json);
        if (session?.AccessToken is null)
            throw new ApiException(400, "EMAIL_CONFIRMATION_REQUIRED", "가입 확인 메일을 보냈어요. 메일의 링크를 누른 뒤 로그인해 주세요.");
        await SaveSessionAsync(session);
    }

    /// <summary>
    /// 로그아웃. 기기의 로그인 정보를 "먼저" 지운 뒤(화면이 바로 로그인 화면으로 바뀌어도 안전하도록)
    /// 서버에 refresh token 무효화를 요청한다.
    /// </summary>
    public static async Task SignOutAsync()
    {
        string? token = null;
        try { token = await SecureStorage.Default.GetAsync(AccessKey); } catch { }
        ClearSession();
        try
        {
            if (token is not null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/v1/logout");
                request.Headers.Add("apikey", AppConfig.SupabasePublishableKey);
                request.Headers.Authorization = new("Bearer", token);
                using var _ = await Http.SendAsync(request);
            }
        }
        catch { /* 서버 로그아웃이 실패해도 기기의 로그인 정보는 이미 지웠다 */ }
    }

    /// <summary>기기에서 로그인 정보 삭제 (로그아웃·탈퇴·토큰 만료 시)</summary>
    public static void ClearSession()
    {
        SecureStorage.Default.Remove(AccessKey);
        SecureStorage.Default.Remove(RefreshKey);
        Preferences.Default.Remove(ExpiresKey);
        Preferences.Default.Remove(UserIdKey);
        Preferences.Default.Remove(EmailKey);
    }

    /// <summary>
    /// API 호출에 쓸 access token. 만료 1분 전부터는 refresh token으로 새로 받는다.
    /// 여러 화면이 동시에 갱신하지 않도록 잠금(SemaphoreSlim)을 건다(refresh token은 1회용이라 동시 사용 시 실패).
    /// 갱신이 안 되면(오래 안 썼거나 탈퇴) 로그인 정보를 지우고 401을 던진다 → 화면에서 로그인으로 보낸다.
    /// </summary>
    public static async Task<string> GetAccessTokenAsync(bool forceRefresh = false)
    {
        await RefreshLock.WaitAsync();
        try
        {
            var token = await SecureStorage.Default.GetAsync(AccessKey);
            var expiresAt = Preferences.Default.Get(ExpiresKey, 0L);
            var stillValid = DateTimeOffset.UtcNow.ToUnixTimeSeconds() < expiresAt - 60;
            if (token is not null && stillValid && !forceRefresh) return token;

            var refresh = await SecureStorage.Default.GetAsync(RefreshKey);
            if (refresh is null) throw SessionExpired();

            try
            {
                await RequestSessionAsync("/auth/v1/token?grant_type=refresh_token", new { refresh_token = refresh });
            }
            catch (ApiException ex) when (ex.StatusCode is 400 or 401)
            {
                ClearSession();
                throw SessionExpired();
            }
            return await SecureStorage.Default.GetAsync(AccessKey) ?? throw SessionExpired();
        }
        finally
        {
            RefreshLock.Release();
        }
    }

    static ApiException SessionExpired() => new(401, "SESSION_EXPIRED", "로그인이 만료됐어요. 다시 로그인해 주세요.");

    static async Task RequestSessionAsync(string path, object payload)
    {
        using var response = await Send(HttpMethod.Post, path, payload);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw ToAuthError(response, body);
        var session = JsonSerializer.Deserialize<AuthSession>(body, Json) ?? throw new ApiException(500, "AUTH_ERROR", "로그인 응답을 읽지 못했어요.");
        await SaveSessionAsync(session);
    }

    static async Task SaveSessionAsync(AuthSession s)
    {
        await SecureStorage.Default.SetAsync(AccessKey, s.AccessToken);
        await SecureStorage.Default.SetAsync(RefreshKey, s.RefreshToken);
        Preferences.Default.Set(ExpiresKey, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + s.ExpiresIn);
        if (s.User is not null)
        {
            Preferences.Default.Set(UserIdKey, s.User.Id.ToString());
            if (s.User.Email is not null) Preferences.Default.Set(EmailKey, s.User.Email);
        }
    }

    static async Task<HttpResponseMessage> Send(HttpMethod method, string path, object payload)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("apikey", AppConfig.SupabasePublishableKey);
        try { return await Http.SendAsync(request); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ApiException(0, "NETWORK_ERROR", "인터넷 연결을 확인해 주세요.");
        }
    }

    /// <summary>Supabase Auth 오류를 한국어 안내로 바꾼다</summary>
    static ApiException ToAuthError(HttpResponseMessage response, string body)
    {
        string? code = null, msg = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            code = root.TryGetProperty("error_code", out var c) ? c.GetString() : root.TryGetProperty("error", out var e) ? e.GetString() : null;
            msg = root.TryGetProperty("msg", out var m) ? m.GetString() : root.TryGetProperty("error_description", out var d) ? d.GetString() : null;
        }
        catch (JsonException) { }

        var korean = code switch
        {
            "invalid_credentials" => "이메일 또는 비밀번호가 맞지 않아요.",
            "user_already_exists" or "email_exists" => "이미 가입된 이메일이에요. 로그인해 주세요.",
            "weak_password" => "비밀번호가 너무 짧거나 쉬워요. 6자 이상으로 입력해 주세요.",
            "email_address_invalid" or "validation_failed" => "이메일 형식을 확인해 주세요.",
            "over_email_send_rate_limit" or "over_request_rate_limit" => "요청이 너무 많아요. 잠시 후 다시 시도해 주세요.",
            "email_not_confirmed" => "이메일 확인이 필요해요. 가입 메일의 링크를 눌러 주세요.",
            _ => msg ?? "로그인 중 문제가 생겼어요. 잠시 후 다시 시도해 주세요.",
        };
        return new ApiException((int)response.StatusCode, code ?? "AUTH_ERROR", korean);
    }
}
