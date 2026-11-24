using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Options;

namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /measurements 요청 본문.
/// 예: { "clientRequestId": "a1b2...", "captureInfo": { "appVersion": "0.1.0", "device": "SM-S921N" } }
/// </summary>
public class CreateMeasurementRequest
{
    /// <summary>
    /// 앱이 "측정 시작" 1번마다 새로 만드는 UUID. 네트워크 문제로 같은 요청을 다시 보내도
    /// 같은 값이면 측정이 하나만 생긴다(중복 방지).
    /// </summary>
    [Required]
    public Guid? ClientRequestId { get; set; }

    /// <summary>촬영 조건·앱 버전 등 자유 형식 JSON 객체 (선택). DB jsonb 컬럼에 저장된다.</summary>
    public JsonElement? CaptureInfo { get; set; }

    /// <summary>
    /// 분석 방식 (선택). "SERVER"(기본값): 영상을 올려 서버가 분석. "DEVICE": 휴대폰이 분석하고
    /// 결과만 POST /measurements/{id}/device-result로 보냄 → 영상 경로를 만들지 않는다.
    /// </summary>
    public string? AnalysisMode { get; set; }

    /// <summary>
    /// 측정을 시작한 시각 (선택, 시간대 포함 ISO 8601 예: "2026-11-23T14:53:22+09:00"). 2026-11-23 추가.
    /// 인터넷이 끊겼다가 나중에 저장해도 실제로 잰 시각으로 남기려고 받는다.
    /// 없거나 24시간보다 오래됐거나 5분 넘게 미래면 서버가 받은 시각을 쓴다(휴대폰 시계가 틀려도 저장은 된다).
    /// </summary>
    public DateTimeOffset? MeasuredAt { get; set; }
}

/// <summary>
/// POST /measurements/{id}/upload-complete 요청 본문. 앱이 촬영한 영상의 메타데이터.
/// 여기서는 "숫자 형태가 말이 되는지"만 보고, 허용 범위 검사는 MeasurementService가 한다.
/// </summary>
public class CompleteUploadRequest
{
    [Required, Range(0.01, 9999.99)]
    public decimal? DurationSec { get; set; }

    [Required, Range(0.01, 999.99)]
    public decimal? Fps { get; set; }

    [Required, Range(1, 10000)]
    public int? Width { get; set; }

    [Required, Range(1, 10000)]
    public int? Height { get; set; }
}

/// <summary>
/// 측정 응답. 앱은 uploadBucket·videoPath로 Storage에 영상을 올린다.
/// 휴대폰 분석 측정(videoStatus = NONE)은 올릴 영상이 없어 uploadBucket·videoPath가 null.
/// </summary>
public record MeasurementResponse(
    Guid MeasurementId,
    Guid ClientRequestId,
    string Status,
    string VideoStatus,
    string? UploadBucket,
    string? VideoPath,
    long? FileSizeBytes,
    decimal? DurationSec,
    decimal? Fps,
    short? Width,
    short? Height,
    DateTime CreatedAt,
    DateTime MeasuredAt,
    IReadOnlyList<string> Tags,   // 측정 메모: 상황 태그(없으면 빈 배열)
    int? Condition)               // 측정 메모: 컨디션 1~5(없으면 null)
{
    public static MeasurementResponse From(Measurement m) => new(
        m.MeasurementId, m.ClientRequestId, m.Status, m.VideoStatus,
        m.VideoPath is null ? null : MeasurementOptions.Bucket, m.VideoPath,
        m.FileSizeBytes, m.DurationSec, m.Fps, m.Width, m.Height, m.CreatedAt, m.MeasuredAt,
        m.ContextTags ?? [], m.ConditionScore);
}

// ── PUT /measurements/{id}/note (측정 메모) ──────────────────

/// <summary>
/// 측정 메모 저장(2026-11-24). 결과 화면에서 고른 상황 태그와 컨디션. 보낼 때마다 통째로 바꾼다(덮어쓰기).
/// 예: { "tags": ["CAFFEINE", "TENSE"], "condition": 3 } / 지우기: { "tags": [], "condition": null }
/// </summary>
public class SaveNoteRequest
{
    /// <summary>상황 태그 코드 목록(EXERCISE, CAFFEINE, SLEEP_LACK, TENSE, AFTER_MEAL, RESTED). 없거나 빈 배열이면 태그 없음</summary>
    public List<string>? Tags { get; set; }

    /// <summary>컨디션 1(아주 나쁨)~5(아주 좋음). null이면 고르지 않음</summary>
    public int? Condition { get; set; }
}

/// <summary>저장된 측정 메모</summary>
public record MeasurementNoteResponse(Guid MeasurementId, IReadOnlyList<string> Tags, int? Condition);

// ── GET /measurements (목록) ───────────────────────────────

/// <summary>목록의 측정 1건. 분석이 끝나지 않았으면 hrMean·rrMean은 null. 목록 순서·기간·커서는 measuredAt 기준.</summary>
public record MeasurementListItemResponse(
    Guid MeasurementId,
    string Status,
    decimal? DurationSec,
    decimal? HrMean,
    decimal? RrMean,
    DateTime CreatedAt,
    DateTime MeasuredAt,
    IReadOnlyList<string> Tags,   // 측정 메모: 상황 태그(없으면 빈 배열)
    int? Condition)               // 측정 메모: 컨디션 1~5(없으면 null)
{
    public static MeasurementListItemResponse From(MeasurementListRow r) =>
        new(r.MeasurementId, r.Status, r.DurationSec, r.HrMean, r.RrMean, r.CreatedAt, r.MeasuredAt,
            r.ContextTags ?? [], r.ConditionScore);
}

/// <summary>
/// 목록 응답. 다음 페이지가 있으면 nextBefore에 값이 있고,
/// 앱은 GET /measurements?before={nextBefore} 로 그다음(더 오래된) 목록을 받는다. 마지막 페이지면 null.
/// nextBefore는 그 페이지 마지막 측정의 measuredAt이다.
/// </summary>
public record MeasurementListResponse(
    IReadOnlyList<MeasurementListItemResponse> Items,
    DateTime? NextBefore);

// ── GET /measurements/daily-summary (날짜별 평균) ─────────

/// <summary>하루치 요약. 그날 분석이 끝난 측정이 없으면 목록에 그 날짜가 없다(앱에서 빈 칸으로 그림).</summary>
public record DailySummaryItemResponse(string Date, int MeasurementCount, decimal? HrMean, decimal? RrMean)
{
    public static DailySummaryItemResponse From(DailySummaryRow r) =>
        new(r.Date, r.MeasurementCount, r.HrMean, r.RrMean);
}

public record DailySummaryResponse(string From, string To, string TimeZone, IReadOnlyList<DailySummaryItemResponse> Items);

// ── GET /measurements/{id}/result (결과) ──────────────────

/// <summary>
/// 측정 결과. status가 COMPLETED일 때만 hr·rr이 채워진다.
/// - CREATED / UPLOADED / ANALYZING: 아직 결과 없음(앱은 잠시 후 다시 조회)
/// - FAILED: failureCode에 실패 이유(예: 작업자가 기록한 오류 코드)
/// tags·condition은 측정 메모(2026-11-24): 상태와 관계없이 저장된 값을 준다(없으면 빈 배열·null).
/// </summary>
public record MeasurementResultResponse(
    Guid MeasurementId,
    string Status,
    string? FailureCode,
    DateTime? AnalyzedAt,
    SignalResultResponse? Hr,
    SignalResultResponse? Rr,
    IReadOnlyList<string> Tags,
    int? Condition);

/// <summary>신호(HR 또는 RR) 하나의 요약 + 구간별 결과</summary>
public record SignalResultResponse(
    decimal? MeanValue,   // 유효(VALID) 구간 평균. 유효 구간이 없으면 null
    int ValidCount,
    int TotalCount,
    decimal ValidRatio,   // 유효 구간 비율 0~1
    IReadOnlyList<SegmentResponse> Segments);

public record SegmentResponse(
    int StartMs,
    int EndMs,
    decimal? Value,
    string Status,        // VALID / HOLD
    decimal? SignalQuality,
    string? HoldReason)
{
    public static SegmentResponse From(AnalysisSegment s) =>
        new(s.StartMs, s.EndMs, s.Value, s.Status, s.SignalQuality, s.HoldReason);
}
