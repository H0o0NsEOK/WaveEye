namespace WaveEye.Api.Models.Entities;

/// <summary>public.measurements 테이블의 행 1개 (capture_info 제외).</summary>
public class Measurement
{
    public Guid MeasurementId { get; set; }
    public Guid UserId { get; set; }
    public Guid ClientRequestId { get; set; }
    public string Status { get; set; } = string.Empty;
    /// <summary>Storage 영상 경로. 휴대폰 분석 측정(video_status = NONE)은 영상이 없어 null.</summary>
    public string? VideoPath { get; set; }
    public string VideoStatus { get; set; } = string.Empty;

    // 아래 값들은 업로드 확인 후에 채워진다 (그 전에는 NULL).
    public long? FileSizeBytes { get; set; }
    public decimal? DurationSec { get; set; }  // numeric(6,2)
    public decimal? Fps { get; set; }          // numeric(5,2)
    public short? Width { get; set; }          // smallint
    public short? Height { get; set; }

    /// <summary>개발용 보관 동의(DEV_RETENTION) ID. NULL이면 분석 후 영상을 삭제한다.</summary>
    public Guid? ConsentId { get; set; }

    public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>측정 시각(앱이 측정을 시작한 시각, 없으면 받은 시각). 목록·날짜별 평균·AI 리포트 기준</summary>
    public DateTime MeasuredAt { get; set; }

    /// <summary>측정 메모: 상황 태그(MeasurementNoteRules.Tags 코드, 없으면 빈 배열). 2026-11-24</summary>
    public string[] ContextTags { get; set; } = [];
    /// <summary>측정 메모: 컨디션 1~5(고르지 않았으면 null). 2026-11-24</summary>
    public short? ConditionScore { get; set; }
}

/// <summary>storage.objects에서 읽은 업로드 파일 정보</summary>
public class StoredVideo
{
    public long Size { get; set; }
    public string? Mimetype { get; set; }
}
