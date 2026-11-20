using System.Diagnostics;

namespace WaveEye.Analysis;

/// <summary>
/// 휴대폰 분석 계산의 버전. 서버(POST /measurements/{id}/device-result)는 이 값이 DB에 등록한 휴대폰 모델
/// (model_versions: ONDEVICE_POS_CHEST_OF / analysis-0.2, backend/sql/2026-11-13_models_ondevice_0_2.sql)과
/// 같을 때만 결과를 받는다(백엔드 appsettings.json의 DeviceAnalysis:CodeVersion).
///
/// 계산이 바뀌면(설정값·순서·OpenCV 버전 등) 세 곳을 함께 바꾼다:
///   ① DB에 새 모델 행 추가(code_version을 올림) ② 백엔드 DeviceAnalysis:CodeVersion ③ 여기 Version.
/// 테스트(DeviceReportTests)가 ②와 ③이 같은지 확인한다.
/// </summary>
public static class OnDeviceEngine
{
    public const string Version = "analysis-0.2";

    /// <summary>analysis-0.2 = 서버 engine-0.2와 같은 설정(구간 20초·간격 5초, 호흡 0.12~0.5Hz·1/f 가중)</summary>
    public static AnalysisConfig Config => AnalysisConfig.Default;
}

/// <summary>서버로 보내는 구간 1개(백엔드 DeviceSegmentDto와 같은 이름). signal_quality는 서버 분석과 같게 비워 둔다.</summary>
public sealed record DeviceSegment(string SignalType, int StartMs, int EndMs, string Status, double? Value, string? HoldReason);

/// <summary>
/// 서버로 보내는 휴대폰 분석 결과(POST /measurements/{id}/device-result 요청 본문, 백엔드 DeviceResultRequest와 같은 이름).
/// 평균은 보내지 않는다(서버가 구간 값으로 계산).
/// </summary>
public sealed record DeviceReport(
    string EngineVersion, double Fps, double DurationSec, int FrameCount, int DroppedFrames, int ProcessingMs,
    IReadOnlyList<DeviceSegment> Segments)
{
    /// <summary>
    /// 기록기가 모은 것을 분석해 서버로 보낼 결과를 만든다. 계산에 수백 ms가 걸리므로 화면 스레드가 아닌 곳에서 부른다.
    /// 분석이 실패하면(너무 짧음 등) Report는 null이고 Result.ErrorCode에 이유가 있다.
    /// </summary>
    public static DeviceAnalysis Build(OnDeviceCaptureData data)
    {
        var watch = Stopwatch.StartNew();
        var cfg = OnDeviceEngine.Config;
        int n = data.FrameCount;
        var times = n > 0 ? data.TimesSec() : [];
        double seconds = n >= 2 ? times[^1] : 0;
        if (n < 2 || !(seconds > 0))
        {
            return new DeviceAnalysis(new AnalysisResult("FAILED", "VIDEO_UNREADABLE", [], []), null);
        }

        // 실제 초당 장 수 = (장 수 - 1) / (마지막 - 첫 프레임 시각). 측정 길이는 서버 엔진처럼 "장 수 ÷ fps"
        double fps = (n - 1) / seconds;
        bool anyChest = data.ChestPresent.Any(p => p);

        var result = RppgAnalyzer.Analyze(
            new AnalysisInput(fps, n, data.Rgb, FaceChecks: null, ChestMotion: anyChest ? data.ChestMotion : null, TimestampsSec: times),
            cfg);
        if (result.Status != "SUCCEEDED")
        {
            return new DeviceAnalysis(result, null);
        }

        result = HoldRrWithoutChest(result, times, data.ChestPresent, cfg.FaceDetOkMin);
        watch.Stop();

        var report = new DeviceReport(
            OnDeviceEngine.Version,
            Math.Round(fps, 4),
            Math.Round(n / fps, 4),
            n,
            CountDroppedFrames(times),
            (int)Math.Min(watch.ElapsedMilliseconds, int.MaxValue),
            result.Segments.Select(s => new DeviceSegment(s.SignalType, s.StartMs, s.EndMs, s.Status, s.Value, s.HoldReason)).ToList());
        return new DeviceAnalysis(result, report);
    }

    /// <summary>
    /// 구간 안에서 가슴 움직임을 쓸 수 있던 프레임이 절반(FaceDetOkMin)에 못 미치면 그 구간 호흡은 "얼굴 인식 부족"(ROI_LOST)으로 보류.
    /// 서버 엔진이 얼굴을 놓친 구간을 보류하는 것과 같은 기준이다. 심박은 가슴과 상관없으므로 건드리지 않는다.
    /// (가슴이 아예 없으면 분석기가 이미 모든 호흡 구간을 ROI_LOST로 둔다)
    /// </summary>
    internal static AnalysisResult HoldRrWithoutChest(AnalysisResult result, double[] times, bool[] present, double okMin)
    {
        bool changed = false;
        var segments = new List<SegmentResult>(result.Segments.Count);
        foreach (var s in result.Segments)
        {
            if (s.SignalType == "RR" && s.Status == SegmentStatus.Valid)
            {
                double start = s.StartMs / 1000.0, end = s.EndMs / 1000.0;
                int total = 0, ok = 0;
                for (int i = 0; i < times.Length && i < present.Length; i++)
                {
                    if (times[i] < start || times[i] >= end) continue;
                    total++;
                    if (present[i]) ok++;
                }
                double rate = total == 0 ? 0 : (double)ok / total;
                if (rate < okMin)
                {
                    segments.Add(s with { Status = SegmentStatus.Hold, Value = null, HoldReason = HoldReason.RoiLost, FaceDetRate = rate });
                    changed = true;
                    continue;
                }
            }
            segments.Add(s);
        }
        if (!changed) return result;

        var summary = new List<SummaryResult>();
        foreach (var type in new[] { "HR", "RR" })
        {
            var segs = segments.Where(x => x.SignalType == type).ToList();
            var vals = segs.Where(x => x.Status == SegmentStatus.Valid).Select(x => x.Value!.Value).ToArray();
            double? mean = vals.Length > 0 ? NumPyMath.PyRound(NumPyMath.Mean(vals), 1) : null;
            summary.Add(new SummaryResult(type, mean, vals.Length, segs.Count));
        }
        return result with { Segments = segments, Summary = summary };
    }

    /// <summary>
    /// 빠진 프레임 수 추정: 프레임 간격이 보통 간격(중앙값)의 몇 배인지 보고, 2배면 1장, 3배면 2장 빠진 것으로 센다.
    /// 서버가 "프레임 수가 fps × 길이와 비슷한지" 확인할 때 참고하고, 운영 현황에서 기기별 끊김을 보는 데 쓴다.
    /// </summary>
    internal static int CountDroppedFrames(double[] times)
    {
        if (times.Length < 3) return 0;
        var gaps = new double[times.Length - 1];
        for (int i = 1; i < times.Length; i++) gaps[i - 1] = times[i] - times[i - 1];
        var sorted = (double[])gaps.Clone();
        Array.Sort(sorted);
        double median = sorted[sorted.Length / 2];
        if (!(median > 0)) return 0;
        long dropped = 0;
        foreach (var g in gaps) dropped += Math.Max(0, (long)Math.Round(g / median) - 1);
        return (int)Math.Min(dropped, times.Length);
    }
}

/// <summary>분석 결과(화면·기록용 전체 정보)와 서버로 보낼 결과(실패하면 null)</summary>
public sealed record DeviceAnalysis(AnalysisResult Result, DeviceReport? Report);
