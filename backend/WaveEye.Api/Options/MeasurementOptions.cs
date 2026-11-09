namespace WaveEye.Api.Options;

/// <summary>
/// appsettings.json의 "Measurement" 섹션. 측정 한도와 영상 검증 기준.
/// 실제 값은 appsettings.json이 정한다(아래 기본값은 설정이 없을 때만 쓰임).
/// 팀 결정(2026-11-09): 촬영 30초(60초에서 변경, 업로드 용량 때문), 60FPS. 한도·해상도는 임시값.
/// </summary>
public class MeasurementOptions
{
    public const string SectionName = "Measurement";

    /// <summary>Storage 버킷 이름 (SQL의 storage.buckets와 같아야 함)</summary>
    public const string Bucket = "measurement-videos";

    /// <summary>버킷에서 허용하는 형식 (SQL의 allowed_mime_types와 같아야 함)</summary>
    public static readonly IReadOnlyList<string> AllowedMimeTypes = ["video/mp4", "video/quicktime"];

    /// <summary>동시에 진행 중(CREATED·UPLOADED·ANALYZING)일 수 있는 최근 24시간 내 측정 수</summary>
    public int MaxInProgress { get; set; } = 3;

    /// <summary>최근 24시간 동안 만들 수 있는 측정 수</summary>
    public int MaxPerDay { get; set; } = 20;

    /// <summary>영상 최대 크기 (버킷 file_size_limit = 100MB)</summary>
    public long MaxFileSizeBytes { get; set; } = 104_857_600;

    /// <summary>영상 길이 범위. 촬영 길이 30초 기준 ±5초</summary>
    public decimal MinDurationSec { get; set; } = 25;
    public decimal MaxDurationSec { get; set; } = 35;

    /// <summary>FPS 범위. 60FPS 촬영 기준, 기기마다 59.94처럼 조금씩 달라 넓게 허용</summary>
    public decimal MinFps { get; set; } = 24;
    public decimal MaxFps { get; set; } = 65;

    /// <summary>해상도의 짧은 변 최소 픽셀</summary>
    public int MinShortSide { get; set; } = 480;
}
