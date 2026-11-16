namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /measurements/{id}/device-result 요청: 휴대폰이 계산한 분석 결과.
/// 서버는 영상을 보지 않으므로 값을 다시 계산할 수 없다 → 형식·범위를 꼼꼼히 검사하고(DeviceResultRules),
/// 평균(요약)은 앱이 보낸 값을 믿지 않고 구간 값으로 서버가 다시 계산한다.
/// </summary>
/// <param name="EngineVersion">휴대폰 분석 버전(예: "analysis-0.2"). 등록된 휴대폰 모델과 같아야 한다</param>
/// <param name="Fps">실제 평균 fps</param>
/// <param name="DurationSec">측정 길이(초)</param>
/// <param name="FrameCount">분석에 쓴 프레임 수</param>
/// <param name="DroppedFrames">끊김으로 빠진 프레임 수(선택)</param>
/// <param name="ProcessingMs">촬영 종료 → 결과까지 계산 시간(ms)</param>
/// <param name="Segments">구간 결과(HR·RR 각각 20초 구간 3개가 보통)</param>
public sealed record DeviceResultRequest(
    string? EngineVersion,
    double? Fps,
    double? DurationSec,
    int? FrameCount,
    int? DroppedFrames,
    int? ProcessingMs,
    IReadOnlyList<DeviceSegmentDto>? Segments);

/// <summary>구간 하나. DB analysis_segments와 같은 뜻(VALID면 값, HOLD면 이유).</summary>
public sealed record DeviceSegmentDto(
    string? SignalType,
    int? StartMs,
    int? EndMs,
    string? Status,
    double? Value,
    string? HoldReason,
    double? SignalQuality = null);
