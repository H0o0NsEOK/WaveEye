using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace WaveEye.Services;

/// <summary>
/// WaveEye 백엔드 API 호출 (docs/백엔드_API_명세.md).
/// 모든 요청에 로그인 토큰(Authorization: Bearer)을 붙이고, 401이면 토큰을 한 번 갱신해 다시 시도한다.
/// 오류는 백엔드의 { code, detail } 형식을 읽어 ApiException(Code, 한국어 메시지)으로 바꾼다.
/// </summary>
public static class ApiClient
{
    // 무료 서버는 잠들어 있으면 첫 요청에 최대 1분 걸리므로 여유 있게 90초
    static readonly HttpClient Http = new() { BaseAddress = new Uri(AppConfig.ApiBaseUrl), Timeout = TimeSpan.FromSeconds(90) };
    // 영상 업로드(최대 100MB)는 오래 걸릴 수 있어 따로
    static readonly HttpClient UploadHttp = new() { BaseAddress = new Uri(AppConfig.SupabaseUrl), Timeout = TimeSpan.FromMinutes(10) };
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ── 동의 ────────────────────────────────────────────
    public static Task<ConsentStatus> GetConsentsAsync() => Send<ConsentStatus>(HttpMethod.Get, "/consents");

    public static Task GiveConsentAsync(string purpose) =>
        Send<object>(HttpMethod.Post, "/consents", new { purpose, textVersion = AppConfig.ConsentTextVersion });

    /// <summary>동의 문구가 따로 있는 동의(예: AI 해설)는 그 문구의 버전으로 기록한다</summary>
    public static Task GiveConsentAsync(string purpose, string textVersion) =>
        Send<object>(HttpMethod.Post, "/consents", new { purpose, textVersion });

    /// <summary>
    /// AI 리포트 해설. from·to는 리포트에서 고른 날짜(둘 다 포함, 한국 시간). 처음이면 서버가 Claude를 불러 2~5초 걸릴 수 있다.
    /// 오류 코드: AI_CONSENT_REQUIRED(동의 필요) / AI_SUMMARY_LIMIT(하루 한도) / AI_SUMMARY_UNAVAILABLE(서버 준비 안 됨)
    /// </summary>
    public static Task<AiSummary> GetAiSummaryAsync(DateTime from, DateTime to) =>
        Send<AiSummary>(HttpMethod.Post, "/reports/ai-summary",
            new { from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd"), timeZone = "Asia/Seoul" });

    /// <summary>
    /// 고른 날짜(기록 탭 달력에서 하루씩)의 AI 해설. 띄엄띄엄 골라도 그 날짜의 측정만 쓴다.
    /// wholeMonth: [이번 달 전체 선택]으로 고른 그대로면 true → 서버가 "이번 달"로 해설하고 지난달과 비교(지시문 v6)
    /// </summary>
    public static Task<AiSummary> GetAiSummaryAsync(IReadOnlyCollection<DateTime> dates, bool wholeMonth = false) =>
        Send<AiSummary>(HttpMethod.Post, "/reports/ai-summary",
            new { dates = dates.Select(d => d.ToString("yyyy-MM-dd")).ToArray(), timeZone = "Asia/Seoul", wholeMonth });

    /// <summary>오늘의 건강 상식(홈 카드). 한국 날짜마다 바뀌고, 그날은 모든 사용자에게 같다</summary>
    public static Task<TodayTip> GetTodayTipAsync() => Send<TodayTip>(HttpMethod.Get, "/tips/today");

    public static Task WithdrawConsentAsync(string purpose) =>
        Send<object>(HttpMethod.Post, $"/consents/{purpose}/withdraw");

    // ── 측정 ────────────────────────────────────────────
    /// <summary>
    /// 측정 생성. clientRequestId는 측정마다 새로 만들고, 재시도할 때는 같은 값을 쓴다(중복 방지).
    /// analysisMode: null 또는 "SERVER"면 영상 업로드 → 서버 분석, "DEVICE"면 휴대폰 분석(업로드 경로 없음).
    /// startedAt: 측정을 시작한 시각. 인터넷이 끊겼다가 나중에 저장해도 기록이 잰 시각으로 남는다(서버가 검사).
    /// </summary>
    public static Task<Measurement> CreateMeasurementAsync(Guid clientRequestId, string? analysisMode = null, DateTime? startedAt = null) =>
        Send<Measurement>(HttpMethod.Post, "/measurements", new
        {
            clientRequestId,
            analysisMode,
            measuredAt = startedAt is { } s && s != default ? new DateTimeOffset(s) : (DateTimeOffset?)null,
            captureInfo = new
            {
                appVersion = AppInfo.Current.VersionString,
                device = $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}",
                os = $"{DeviceInfo.Current.Platform} {DeviceInfo.Current.VersionString}",
            },
        });

    public static Task<Measurement> CompleteUploadAsync(Guid measurementId, VideoInfo video) =>
        Send<Measurement>(HttpMethod.Post, $"/measurements/{measurementId}/upload-complete", new
        {
            durationSec = video.DurationSec,
            fps = video.Fps,
            width = video.Width,
            height = video.Height,
        });

    /// <summary>
    /// 휴대폰 분석 결과 저장(analysisMode: DEVICE로 만든 측정). 응답은 결과 조회와 같은 모양이며 바로 COMPLETED다.
    /// 응답을 못 받아 다시 보내도 서버가 저장된 결과를 그대로 돌려준다(두 번 저장되지 않음).
    /// </summary>
    public static Task<MeasurementResult> SaveDeviceResultAsync(Guid measurementId, WaveEye.Analysis.DeviceReport report) =>
        Send<MeasurementResult>(HttpMethod.Post, $"/measurements/{measurementId}/device-result", report);

    /// <summary>
    /// 측정 메모 저장(2026-11-24): 결과 화면·기록 상세에서 고른 상황 태그와 컨디션. 보낼 때마다 통째로 덮어쓴다(빈 목록 + null = 지우기).
    /// 분석이 끝난 측정에만 저장된다. 오류: INVALID_TAG·INVALID_CONDITION(400), MEASUREMENT_NOT_COMPLETED(409)
    /// </summary>
    public static Task<MeasurementNoteResult> SaveNoteAsync(Guid measurementId, IEnumerable<string> tags, int? condition) =>
        Send<MeasurementNoteResult>(HttpMethod.Put, $"/measurements/{measurementId}/note",
            new { tags = WaveEye.Analysis.MeasurementNote.Normalize(tags), condition });

    public static Task<Measurement> GetMeasurementAsync(Guid id) => Send<Measurement>(HttpMethod.Get, $"/measurements/{id}");
    public static Task<MeasurementResult> GetResultAsync(Guid id) => Send<MeasurementResult>(HttpMethod.Get, $"/measurements/{id}/result");
    public static Task DeleteMeasurementAsync(Guid id) => Send<object>(HttpMethod.Delete, $"/measurements/{id}");

    /// <summary>측정 목록(최신순). from(이상)·to(미만)는 기간 필터.</summary>
    public static Task<MeasurementList> ListMeasurementsAsync(int limit = 20, DateTimeOffset? from = null, DateTimeOffset? to = null, DateTime? before = null)
    {
        var q = new List<string> { $"limit={limit}" };
        if (from is not null) q.Add("from=" + Uri.EscapeDataString(from.Value.ToString("o")));
        if (to is not null) q.Add("to=" + Uri.EscapeDataString(to.Value.ToString("o")));
        if (before is not null) q.Add("before=" + Uri.EscapeDataString(before.Value.ToUniversalTime().ToString("o")));
        return Send<MeasurementList>(HttpMethod.Get, "/measurements?" + string.Join("&", q));
    }

    /// <summary>날짜별 평균 (추세·리포트). 날짜는 둘 다 포함, 한국 시간 기준.</summary>
    public static Task<DailySummary> GetDailySummaryAsync(DateTime from, DateTime to) =>
        Send<DailySummary>(HttpMethod.Get, $"/measurements/daily-summary?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&timeZone=Asia/Seoul");

    // ── 계정 ────────────────────────────────────────────
    /// <summary>회원 탈퇴. 영상·동의·측정·결과·계정이 모두 영구 삭제된다.</summary>
    public static Task DeleteAccountAsync() => Send<object>(HttpMethod.Delete, "/me");

    // ── 영상 업로드 (백엔드가 아니라 Supabase Storage로 직접) ─────────
    /// <summary>
    /// 측정 생성 응답의 uploadBucket / videoPath로 영상을 올린다. 사용자 본인 토큰을 쓰며,
    /// Storage 정책상 본인 폴더({user_id}/...)에만 올릴 수 있다.
    /// 같은 파일이 이미 올라가 있으면(재시도) 성공으로 본다 → 서버가 upload-complete에서 크기를 다시 확인한다.
    /// </summary>
    public static async Task UploadVideoAsync(Measurement m, string filePath, IProgress<double>? progress = null)
    {
        var token = await SupabaseAuth.GetAccessTokenAsync();
        await using var file = File.OpenRead(filePath);
        if (m.UploadBucket is null || m.VideoPath is null)
            throw new InvalidOperationException("휴대폰 분석 측정에는 영상 업로드 경로가 없습니다.");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/storage/v1/object/{m.UploadBucket}/{m.VideoPath}")
        {
            Content = new ProgressStreamContent(file, progress),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("apikey", AppConfig.SupabasePublishableKey);

        HttpResponseMessage response;
        try { response = await UploadHttp.SendAsync(request); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ApiException(0, "NETWORK_ERROR", "영상 업로드 중 연결이 끊겼어요. 인터넷 연결을 확인하고 다시 시도해 주세요.");
        }

        using (response)
        {
            if (response.IsSuccessStatusCode) return;
            var body = await response.Content.ReadAsStringAsync();
            if (body.Contains("Duplicate", StringComparison.OrdinalIgnoreCase) || body.Contains("already exists", StringComparison.OrdinalIgnoreCase)) return;
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge || body.Contains("too large", StringComparison.OrdinalIgnoreCase) || body.Contains("maximum allowed size", StringComparison.OrdinalIgnoreCase))
                throw new ApiException(413, "VIDEO_TOO_LARGE", $"영상 파일이 너무 커요(최대 {AppConfig.MaxUploadBytes / 1024 / 1024}MB). 다시 측정해 주세요.");
            throw new ApiException((int)response.StatusCode, "UPLOAD_FAILED", "영상 업로드에 실패했어요. 잠시 후 다시 시도해 주세요.");
        }
    }

    // ── 주변 병원·약국·응급실('지도' 탭) ───────────────────
    public static Task<PlacesConfig> GetPlacesConfigAsync() => Send<PlacesConfig>(HttpMethod.Get, "/places/config");

    /// <summary>
    /// type: hospital / pharmacy / emergency. 위치는 검색에만 쓰이고 서버에 저장되지 않는다.
    /// 위치를 주소(?lat=)가 아니라 본문으로 보낸다: 주소는 서버·프록시 요청 기록에 남을 수 있다(서버 POST /places/nearby).
    /// </summary>
    public static Task<PlacesResult> GetNearbyPlacesAsync(string type, double lat, double lng) =>
        Send<PlacesResult>(HttpMethod.Post, "/places/nearby", new { type, latitude = lat, longitude = lng });

    // ── 공통 ────────────────────────────────────────────
    static async Task<T> Send<T>(HttpMethod method, string path, object? body = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await SupabaseAuth.GetAccessTokenAsync(forceRefresh: attempt > 0);
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null) request.Content = JsonContent.Create(body, options: Json);

            HttpResponseMessage response;
            try { response = await Http.SendAsync(request); }
            catch (TaskCanceledException)
            {
                throw new ApiException(0, "TIMEOUT", "서버 응답이 늦어요. 서버가 깨어나는 중일 수 있으니 잠시 후 다시 시도해 주세요.");
            }
            catch (HttpRequestException)
            {
                throw new ApiException(0, "NETWORK_ERROR", "인터넷 연결을 확인해 주세요.");
            }

            using (response)
            {
                // 토큰이 막 만료된 경우 한 번만 갱신해서 다시 시도
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue;

                var text = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) throw ToApiError(response, text);
                if (typeof(T) == typeof(object) || string.IsNullOrWhiteSpace(text)) return default!;
                return JsonSerializer.Deserialize<T>(text, Json)!;
            }
        }
    }

    /// <summary>백엔드 오류 응답 { status, title, detail, code } → ApiException</summary>
    static ApiException ToApiError(HttpResponseMessage response, string text)
    {
        var status = (int)response.StatusCode;
        string? code = null, detail = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("code", out var c)) code = c.GetString();
            if (doc.RootElement.TryGetProperty("detail", out var d)) detail = d.GetString();
        }
        catch (JsonException) { }

        if (status == 401)
        {
            SupabaseAuth.ClearSession();
            return new ApiException(401, code ?? "SESSION_EXPIRED", detail ?? "로그인이 만료됐어요. 다시 로그인해 주세요.");
        }
        return new ApiException(status, code ?? $"HTTP_{status}", detail ?? (status >= 500
            ? "서버에 일시적인 문제가 있어요. 잠시 후 다시 시도해 주세요."
            : "요청을 처리하지 못했어요."));
    }

    /// <summary>업로드 진행률을 알려 주는 HttpContent</summary>
    sealed class ProgressStreamContent(Stream stream, IProgress<double>? progress) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream target, TransportContext? context)
        {
            var buffer = new byte[81920];
            long total = stream.Length, sent = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read));
                sent += read;
                progress?.Report(total == 0 ? 1 : (double)sent / total);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = stream.Length;
            return true;
        }
    }
}
