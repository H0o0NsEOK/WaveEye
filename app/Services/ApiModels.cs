using System.Text.Json.Serialization;

namespace WaveEye.Services;

// 백엔드 응답 형식 (docs/백엔드_API_명세.md). JSON 이름은 camelCase → System.Text.Json Web 기본값으로 자동 매핑된다.

public record ConsentItem(Guid ConsentId, string Purpose, string TextVersion, DateTime ConsentedAt);
public record ConsentStatus(bool RequiredSatisfied, List<ConsentItem> Active);

/// <summary>측정. 휴대폰 분석 측정(videoStatus = NONE)은 올릴 영상이 없어 uploadBucket·videoPath가 null.</summary>
public record Measurement(
    Guid MeasurementId, Guid ClientRequestId, string Status, string VideoStatus,
    string? UploadBucket, string? VideoPath, long? FileSizeBytes, decimal? DurationSec,
    decimal? Fps, int? Width, int? Height, DateTime CreatedAt, DateTime? MeasuredAt = null,
    List<string>? Tags = null, int? Condition = null);

public record Segment(int StartMs, int EndMs, decimal? Value, string Status, decimal? SignalQuality, string? HoldReason);
public record SignalResult(decimal? MeanValue, int ValidCount, int TotalCount, decimal ValidRatio, List<Segment> Segments);

/// <summary>결과. Tags·Condition = 측정 메모(2026-11-24 서버부터, 예전 서버면 null)</summary>
public record MeasurementResult(Guid MeasurementId, string Status, string? FailureCode, DateTime? AnalyzedAt, SignalResult? Hr, SignalResult? Rr,
    List<string>? Tags = null, int? Condition = null);

/// <summary>목록 1건. MeasuredAt = 측정 시각(2026-11-23 서버부터, 예전 서버면 null → CreatedAt을 쓴다). Tags·Condition = 측정 메모</summary>
public record MeasurementListItem(Guid MeasurementId, string Status, decimal? DurationSec, decimal? HrMean, decimal? RrMean, DateTime CreatedAt, DateTime? MeasuredAt = null,
    List<string>? Tags = null, int? Condition = null);

/// <summary>PUT /measurements/{id}/note 응답: 서버에 저장된 측정 메모</summary>
public record MeasurementNoteResult(Guid MeasurementId, List<string> Tags, int? Condition);
public record MeasurementList(List<MeasurementListItem> Items, DateTime? NextBefore);

public record DailySummaryItem(string Date, int MeasurementCount, decimal? HrMean, decimal? RrMean);
public record DailySummary(string From, string To, string TimeZone, List<DailySummaryItem> Items);

/// <summary>
/// AI 리포트 해설(POST /reports/ai-summary). Source: AI(Claude 해설) / FALLBACK(서버 기본 문구) / FIXED(측정이 적거나 값이 이상해 Claude를 부르지 않은 고정 문장).
/// Cached: 같은 기록으로 전에 만든 해설을 다시 받은 것
/// </summary>
public record AiSummary(string Summary, string Source, bool Cached, DateTimeOffset GeneratedAt, int MeasurementCount);

/// <summary>오늘의 건강 상식 (GET /tips/today). Date는 한국 날짜 yyyy-MM-dd</summary>
public record TodayTip(string Date, string Id, string Topic, string Tip, TipQuiz Quiz, string Source);

/// <summary>OX 퀴즈. Answer는 "O" 또는 "X"</summary>
public record TipQuiz(string Question, string Answer, string Explanation);

/// <summary>영상 정보 (upload-complete에 보냄)</summary>
public record VideoInfo(decimal DurationSec, decimal Fps, int Width, int Height);

/// <summary>측정 상태 값 (백엔드와 같아야 함)</summary>
public static class MeasurementStatus
{
    public const string Created = "CREATED";
    public const string Uploaded = "UPLOADED";
    public const string Analyzing = "ANALYZING";
    public const string Completed = "COMPLETED";
    public const string Failed = "FAILED";

    public static string ToKorean(string status) => status switch
    {
        Created => "업로드 대기",
        Uploaded => "분석 대기 중",
        Analyzing => "분석 중",
        Completed => "분석 완료",
        Failed => "측정 실패",
        _ => status,
    };
}

// Supabase Auth 응답은 snake_case
public record AuthSession(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("user")] AuthUser? User);

public record AuthUser(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("email")] string? Email);

/// <summary>
/// 서버가 돌려준 오류. Code는 백엔드의 고정 오류 코드(예: CONSENT_REQUIRED)이며 앱은 이것으로 분기한다.
/// Message는 사용자에게 보여줄 한국어 설명.
/// </summary>
public class ApiException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
