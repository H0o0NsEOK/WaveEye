using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;

namespace WaveEye.Api.Services;

/// <summary>
/// 휴대폰 분석 결과 검사(DB에 가기 전). 서버는 영상이 없어 값을 다시 계산할 수 없으므로,
/// "말이 되는 결과인가"를 형식·범위로 확인하고, 평균은 구간 값으로 서버가 직접 계산한다.
///
/// 규칙 (서버 엔진·DB 제약과 같게)
///   - 분석 버전: 등록된 휴대폰 모델 버전과 같아야 함                                   → 400 UNKNOWN_ENGINE
///   - 촬영 정보: fps는 영상 검사와 같은 범위(Measurement 설정), 길이는 휴대폰 분석 범위(DeviceAnalysis 설정, 30초~5분),
///                프레임 수가 fps × 길이와 비슷                                         → 400 INVALID_CAPTURE
///   - 구간: 종류 HR/RR, 판정 VALID/HOLD, 0 ≤ 시작 < 끝 ≤ 길이, 같은 종류·시작 중복 없음, 종류마다 개수 제한,
///           VALID는 값이 범위 안(HR 40~180, RR 8~28)이고 이유 없음, HOLD는 값 없이 정해진 이유 코드,
///           signal_quality는 0~1, 심박 구간은 1개 이상                                → 400 INVALID_SEGMENTS
/// </summary>
internal static class DeviceResultRules
{
    public static readonly IReadOnlySet<string> SignalTypes = new HashSet<string> { "HR", "RR" };

    /// <summary>값을 내지 못한 이유. 서버 엔진(ai/engine/analyze.py HOLD_REASONS)·휴대폰 라이브러리와 같은 코드</summary>
    public static readonly IReadOnlySet<string> HoldReasons = new HashSet<string>
        { "ROI_LOST", "LOW_PERIODICITY", "OUT_OF_RANGE", "ANALYSIS_ERROR" };

    /// <summary>VALID 값의 범위(분당 횟수). 엔진 hr.bpm_range / rr.bpm_range(engine-0.2)</summary>
    public static readonly IReadOnlyDictionary<string, (double Min, double Max)> ValueRanges =
        new Dictionary<string, (double, double)> { ["HR"] = (40, 180), ["RR"] = (8, 28) };

    /// <summary>프레임 수가 fps × 길이에서 이만큼(비율) 벗어나면 잘못된 값으로 본다(끊김을 고려해 넉넉히)</summary>
    public const double FrameCountTolerance = 0.25;

    public const int MaxProcessingMs = 60_000;

    /// <summary>검사를 통과한 결과: 저장할 구간과 서버가 계산한 요약</summary>
    public sealed record Checked(IReadOnlyList<CheckedSegment> Segments, IReadOnlyList<CheckedSummary> Summaries);

    public sealed record CheckedSegment(string SignalType, int StartMs, int EndMs, string Status, decimal? Value, string? HoldReason, decimal? SignalQuality);

    /// <summary>요약. 구간이 하나도 없는 신호(예: 호흡을 재지 않음)는 0/0으로 저장 → 앱에서 "측정하지 않음"</summary>
    public sealed record CheckedSummary(string SignalType, decimal? MeanValue, short ValidCount, short TotalCount);

    public static Checked Validate(DeviceResultRequest request, MeasurementOptions capture, DeviceAnalysisOptions device)
    {
        // 1) 분석 버전
        if (string.IsNullOrWhiteSpace(request.EngineVersion) || request.EngineVersion != device.CodeVersion)
        {
            throw ApiException.BadRequest("UNKNOWN_ENGINE",
                $"알 수 없는 분석 버전입니다(서버는 {device.CodeVersion}을 받습니다). 앱을 최신으로 업데이트하세요.");
        }

        // 2) 촬영 정보
        var captureErrors = new List<string>();
        double fps = request.Fps ?? double.NaN, duration = request.DurationSec ?? double.NaN;
        if (!double.IsFinite(fps) || fps < (double)capture.MinFps || fps > (double)capture.MaxFps)
            captureErrors.Add($"fps는 {capture.MinFps}~{capture.MaxFps}여야 합니다.");
        // 길이는 휴대폰 분석 범위(DeviceAnalysis 설정, 30초~5분)로 본다. 서버 분석의 25~35초는 영상 업로드 용량 때문
        if (!double.IsFinite(duration) || duration < (double)device.MinDurationSec || duration > (double)device.MaxDurationSec)
            captureErrors.Add($"측정 길이는 {device.MinDurationSec}~{device.MaxDurationSec}초여야 합니다.");
        if (request.FrameCount is not { } frames || frames <= 0)
        {
            captureErrors.Add("프레임 수가 필요합니다.");
        }
        else if (captureErrors.Count == 0)
        {
            double expected = fps * duration;
            if (Math.Abs(frames - expected) > expected * FrameCountTolerance)
                captureErrors.Add($"프레임 수({frames})가 fps × 길이({expected:0})와 너무 다릅니다.");
        }
        if (request.DroppedFrames is { } dropped && (dropped < 0 || (request.FrameCount is { } f && dropped > f)))
            captureErrors.Add("빠진 프레임 수가 올바르지 않습니다.");
        if (request.ProcessingMs is { } ms && (ms < 0 || ms > MaxProcessingMs))
            captureErrors.Add($"계산 시간은 0~{MaxProcessingMs}ms여야 합니다.");
        if (captureErrors.Count > 0)
            throw ApiException.BadRequest("INVALID_CAPTURE", string.Join(" ", captureErrors));

        // 3) 구간
        var segments = request.Segments ?? [];
        var errors = new List<string>();
        var seen = new HashSet<(string, int)>();
        var counts = new Dictionary<string, int>();
        int maxEndMs = (int)Math.Round(duration * 1000) + device.EndToleranceMs;
        var checkedSegments = new List<CheckedSegment>();

        for (int i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            string where = $"{i + 1}번째 구간";
            if (s is null) { errors.Add($"{where}: 비어 있습니다."); continue; }

            if (s.SignalType is not { } type || !SignalTypes.Contains(type)) { errors.Add($"{where}: 종류는 HR 또는 RR이어야 합니다."); continue; }
            if (s.StartMs is not { } start || s.EndMs is not { } end || start < 0 || end <= start || end > maxEndMs)
            {
                errors.Add($"{where}: 시작·끝 시각이 올바르지 않습니다(0 ≤ 시작 < 끝 ≤ 측정 길이).");
                continue;
            }
            if (!seen.Add((type, start))) { errors.Add($"{where}: {type} {start}ms 구간이 두 번 있습니다."); continue; }
            counts[type] = counts.GetValueOrDefault(type) + 1;

            decimal? quality = null;
            if (s.SignalQuality is { } q)
            {
                if (!double.IsFinite(q) || q < 0 || q > 1) { errors.Add($"{where}: signal_quality는 0~1이어야 합니다."); continue; }
                quality = Math.Round((decimal)q, 3);
            }

            if (s.Status == "VALID")
            {
                var (min, max) = ValueRanges[type];
                if (s.Value is not { } v || !double.IsFinite(v) || v < min || v > max)
                {
                    errors.Add($"{where}: {type} 값은 {min}~{max}여야 합니다.");
                    continue;
                }
                if (s.HoldReason is not null) { errors.Add($"{where}: 유효(VALID) 구간에는 이유를 넣지 않습니다."); continue; }
                checkedSegments.Add(new CheckedSegment(type, start, end, "VALID", Math.Round((decimal)v, 2), null, quality));
            }
            else if (s.Status == "HOLD")
            {
                if (s.Value is not null) { errors.Add($"{where}: 값을 내지 못한(HOLD) 구간에는 값을 넣지 않습니다."); continue; }
                if (s.HoldReason is not { } reason || !HoldReasons.Contains(reason))
                {
                    errors.Add($"{where}: 이유는 {string.Join(", ", HoldReasons)} 중 하나여야 합니다.");
                    continue;
                }
                checkedSegments.Add(new CheckedSegment(type, start, end, "HOLD", null, reason, quality));
            }
            else
            {
                errors.Add($"{where}: 판정은 VALID 또는 HOLD여야 합니다.");
            }
        }

        foreach (var (type, count) in counts)
        {
            if (count > device.MaxSegmentsPerSignal)
                errors.Add($"{type} 구간이 너무 많습니다(최대 {device.MaxSegmentsPerSignal}개).");
        }
        if (!counts.ContainsKey("HR")) errors.Add("심박(HR) 구간이 하나 이상 있어야 합니다.");
        if (errors.Count > 0)
            throw ApiException.BadRequest("INVALID_SEGMENTS", string.Join(" ", errors.Take(5)));

        return new Checked(checkedSegments, Summarize(checkedSegments));
    }

    /// <summary>
    /// 요약 계산(엔진과 같게): 유효 구간 값의 평균을 소수 1자리로, 유효 개수 / 전체 개수.
    /// 앱이 보낸 평균은 쓰지 않는다(같은 값을 두 곳에서 따로 계산해 어긋나는 것을 막음).
    /// </summary>
    internal static IReadOnlyList<CheckedSummary> Summarize(IReadOnlyList<CheckedSegment> segments)
    {
        var result = new List<CheckedSummary>();
        foreach (var type in new[] { "HR", "RR" })
        {
            var all = segments.Where(s => s.SignalType == type).ToList();
            var values = all.Where(s => s.Status == "VALID").Select(s => s.Value!.Value).ToList();
            decimal? mean = values.Count > 0 ? Math.Round(values.Average(), 1, MidpointRounding.ToEven) : null;
            result.Add(new CheckedSummary(type, mean, (short)values.Count, (short)all.Count));
        }
        return result;
    }
}
