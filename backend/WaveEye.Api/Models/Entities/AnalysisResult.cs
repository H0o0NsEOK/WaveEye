namespace WaveEye.Api.Models.Entities;

/// <summary>측정 목록 1행: measurements + (있으면) 서비스 결과의 HR·RR 평균</summary>
public class MeasurementListRow
{
    public Guid MeasurementId { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal? DurationSec { get; set; }
    public decimal? HrMean { get; set; }
    public decimal? RrMean { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime MeasuredAt { get; set; }
    public string[] ContextTags { get; set; } = [];   // 측정 메모(2026-11-24)
    public short? ConditionScore { get; set; }
}

/// <summary>날짜별 요약 1행 (추세 그래프용)</summary>
public class DailySummaryRow
{
    public string Date { get; set; } = string.Empty; // yyyy-MM-dd (사용자 시간대 기준)
    public int MeasurementCount { get; set; }
    public decimal? HrMean { get; set; }
    public decimal? RrMean { get; set; }
}

/// <summary>public.analysis_jobs 중 결과 조회에 필요한 컬럼</summary>
public class AnalysisJob
{
    public Guid JobId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }
    public DateTime? FinishedAt { get; set; }
}

/// <summary>public.measurement_summaries 행 (신호별 요약)</summary>
public class MeasurementSummary
{
    public string SignalType { get; set; } = string.Empty; // HR / RR
    public decimal? MeanValue { get; set; }
    public short ValidCount { get; set; }   // smallint
    public short TotalCount { get; set; }
    public decimal ValidRatio { get; set; } // DB가 계산하는 컬럼(GENERATED)
}

/// <summary>public.analysis_segments 행 (구간별 결과)</summary>
public class AnalysisSegment
{
    public string SignalType { get; set; } = string.Empty;
    public int StartMs { get; set; }
    public int EndMs { get; set; }
    public decimal? Value { get; set; }          // HOLD면 NULL
    public string Status { get; set; } = string.Empty; // VALID / HOLD
    public decimal? SignalQuality { get; set; }  // 0~1
    public string? HoldReason { get; set; }      // HOLD일 때 이유
}
