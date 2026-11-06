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

/// <summary>측정 응답. 앱은 uploadBucket·videoPath로 Storage에 영상을 올린다.</summary>
public record MeasurementResponse(
    Guid MeasurementId,
    Guid ClientRequestId,
    string Status,
    string VideoStatus,
    string UploadBucket,
    string VideoPath,
    long? FileSizeBytes,
    decimal? DurationSec,
    decimal? Fps,
    short? Width,
    short? Height,
    DateTime CreatedAt)
{
    public static MeasurementResponse From(Measurement m) => new(
        m.MeasurementId, m.ClientRequestId, m.Status, m.VideoStatus,
        MeasurementOptions.Bucket, m.VideoPath,
        m.FileSizeBytes, m.DurationSec, m.Fps, m.Width, m.Height, m.CreatedAt);
}
