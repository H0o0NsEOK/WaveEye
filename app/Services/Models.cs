namespace WaveEye.Services;

/// <summary>
/// 측정 1회의 요약. DB 요구사항 정의서의 measurement_sessions + measurement_summaries에 대응한다.
/// - MeasuredAt        ↔ measurement_sessions.measured_at
/// - HrBpm / RrPerMin  ↔ measurement_summaries.mean_value (signal_type = HR / RR). 판단 보류면 null
/// - HrValidRatio 등    ↔ measurement_summaries.valid_ratio
/// - HrValidCount·HrTotalCount 등 ↔ measurement_summaries.valid_count·total_count (측정 안정도 표시용. 0 = 모름)
/// - HrHoldReason 등    ↔ analysis_segments.hold_reason (대표 사유)
/// </summary>
public sealed class MeasurementRecord
{
    public Guid SessionId { get; set; } = Guid.NewGuid();
    public DateTime MeasuredAt { get; set; }
    public double? HrBpm { get; set; }
    public double? RrPerMin { get; set; }
    public double HrValidRatio { get; set; }
    public double RrValidRatio { get; set; }
    public int HrValidCount { get; set; }
    public int HrTotalCount { get; set; }
    public int RrValidCount { get; set; }
    public int RrTotalCount { get; set; }

    /// <summary>구간 개수를 알고 있는지(서버 결과를 받은 기록만 앎. 기록 목록 API는 평균값만 준다)</summary>
    public bool HasSegmentCounts => HrTotalCount > 0 || RrTotalCount > 0;

    /// <summary>
    /// 휴대폰 분석으로 잰 결과인지(이번 측정 직후에만 앎). 결과 화면의 "다시 측정하기"가 같은 방식(휴대폰/서버)으로 돌아가게 한다.
    /// 휴대폰 분석 결과도 서버에 저장되므로(device-result) 삭제·조회는 서버 분석 결과와 똑같이 한다.
    /// </summary>
    public bool OnDevice { get; set; }
    public string? HrHoldReason { get; set; }
    public string? RrHoldReason { get; set; }

    /// <summary>
    /// "왜 이렇게 나왔는지" 안내(2026-11-23, MeasurementGuide). 서버 결과의 구간으로 정하므로 측정 직후와 기록 상세가 같다.
    /// Level이 Ok면 안내 없음. 결과를 받기 전(기록 목록만 받은 기록)은 null → 기록 상세가 결과를 다시 받을 때 채운다.
    /// </summary>
    public WaveEye.Analysis.MeasurementGuideResult? Guide { get; set; }

    /// <summary>측정 메모: 고른 상황 태그 코드(WaveEye.Analysis.MeasurementNote.Tags, 화면 순서). 없으면 빈 목록. 2026-11-24</summary>
    public List<string> Tags { get; set; } = new();
    /// <summary>측정 메모: 컨디션 1(아주 나쁨)~5(아주 좋음). 고르지 않았으면 null</summary>
    public int? Condition { get; set; }
    public bool HasNote => Tags.Count > 0 || Condition is not null;

    public bool IsValid => HrBpm.HasValue || RrPerMin.HasValue;
    public bool QualityGood => HrBpm.HasValue && RrPerMin.HasValue;
}

/// <summary>
/// 기록 탭 맨 위에 보여 줄 "아직 결과가 없는" 측정. 서버 measurements.status에 대응한다.
/// - UPLOADED  → Waiting(분석 대기: 작업자가 아직 가져가지 않음)
/// - ANALYZING → 분석 중
/// - FAILED    → Failed(최근 24시간 안에 실패한 측정만. 결과가 없어 기록 목록에는 없으므로 여기서 알려 준다)
/// </summary>
public sealed class PendingMeasurement
{
    public Guid MeasurementId { get; init; }
    public DateTime MeasuredAt { get; init; }
    public bool Waiting { get; init; }
    public bool Failed { get; init; }
}

/// <summary>판단 보류 사유 코드(DB: analysis_segments.hold_reason).</summary>
public static class HoldReason
{
    public const string FaceNotDetected = "FACE_NOT_DETECTED";
    public const string ExcessiveMotion = "EXCESSIVE_MOTION";
    public const string LowLight = "LOW_LIGHT";
    public const string LowSnr = "LOW_SNR";
    public const string FrameDrop = "FRAME_DROP";
}

/// <summary>촬영 단계에서 앱이 수집하는 정보(분석 서버로 전달할 입력).</summary>
public sealed class MeasurementCapture
{
    public Guid ClientRequestId { get; } = Guid.NewGuid();   // measurement_sessions.client_request_id
    public DateTime StartedAt { get; set; }
    public int PlannedDurationSec { get; set; }
    public bool PreviewRunning { get; set; }                  // 촬영 내내 카메라 프레임이 들어왔는지
    public string? VideoPath { get; set; }                    // 업로드할 임시 영상(분석 후 삭제)
    public Action<string>? OnStatus { get; set; }             // 업로드·분석 진행 문구를 화면에 알림
    public Guid? Attempted { get; set; }                      // 서버에 만든 측정 ID(재시도 판단용)

    /// <summary>
    /// 휴대폰 분석용으로 모은 것(얼굴 색·시각·가슴 움직임, OnDeviceRecorder.FinishAsync 결과).
    /// 값이 있으면 휴대폰 분석(DeviceAnalysisService), 없으면 영상 업로드 → 서버 분석(ServerAnalysisService).
    /// </summary>
    public WaveEye.Analysis.OnDeviceCaptureData? OnDevice { get; set; }

    /// <summary>휴대폰 분석 계산 결과. 저장(서버 전송)이 실패해 다시 시도할 때 다시 계산하지 않도록 보관한다.</summary>
    public WaveEye.Analysis.DeviceAnalysis? DeviceResult { get; set; }
}

public sealed class AnalysisOutcome
{
    public MeasurementRecord? Record { get; init; }
    public string? HoldReason { get; init; }
    public bool IsHold => Record is null || !Record.IsValid;
}

public enum LightingLevel { Unknown, Low, Ok, High }

public sealed class UserProfile
{
    public string Email { get; set; } = string.Empty;
    public string? AgeBand { get; set; }
    public string? Gender { get; set; }
}

public static class ProfileOptions
{
    public static readonly string[] AgeBands = { "19세 이하", "20대", "30대", "40대", "50대", "60세 이상" };
    public static readonly string[] Genders = { "여성", "남성", "답변하지 않음" };
}

public static class MeasurementConfig
{
    /// <summary>
    /// 서버 분석(로고 7번, 영상 업로드) 촬영 길이. 팀 결정(2026-11-09): 30초(60초에서 변경, 업로드 용량 때문).
    /// 서버는 25~35초 영상만 받는다. 휴대폰 분석은 아래 선택 길이를 쓴다.
    /// </summary>
    public const int DurationSeconds = 30;

    /// <summary>
    /// 휴대폰 분석 측정 길이 선택(2026-12-01 멘토링: 30초·1분·3분·5분).
    /// 영상을 올리지 않으므로 업로드 용량 제한이 없다. 서버는 25~305초를 받는다(백엔드 DeviceAnalysis:MaxDurationSec).
    /// </summary>
    public static readonly int[] DeviceDurationChoices = [30, 60, 180, 300];

    const string DurationKey = "measure.durationSec";

    /// <summary>마지막으로 고른 휴대폰 분석 측정 길이(처음은 30초). 목록에 없는 값이 저장돼 있으면 30초</summary>
    public static int DeviceDurationSeconds
    {
        get
        {
            int sec = Preferences.Default.Get(DurationKey, DurationSeconds);
            return DeviceDurationChoices.Contains(sec) ? sec : DurationSeconds;
        }
        set => Preferences.Default.Set(DurationKey, value);
    }

    /// <summary>30 → "30초", 60 → "1분", 300 → "5분"</summary>
    public static string DurationLabel(int seconds) => seconds < 60 || seconds % 60 != 0 ? $"{seconds}초" : $"{seconds / 60}분";

    /// <summary>남은 시간 표시: 59 → "59초", 125 → "2분 5초"</summary>
    public static string RemainLabel(int seconds) => seconds < 60 ? $"{seconds}초" : seconds % 60 == 0 ? $"{seconds / 60}분" : $"{seconds / 60}분 {seconds % 60}초";
}
