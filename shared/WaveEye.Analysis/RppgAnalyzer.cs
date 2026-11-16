namespace WaveEye.Analysis;

/// <summary>구간 판정 결과. 서버 DB(analysis_segments)와 같은 값을 쓴다.</summary>
public static class SegmentStatus
{
    public const string Valid = "VALID";
    public const string Hold = "HOLD";
}

/// <summary>값을 내지 못한 이유. 서버 엔진과 같은 코드.</summary>
public static class HoldReason
{
    public const string RoiLost = "ROI_LOST";               // 얼굴 인식 부족
    public const string LowPeriodicity = "LOW_PERIODICITY"; // 신호가 약함
    public const string OutOfRange = "OUT_OF_RANGE";        // 값이 범위를 벗어남
    public const string AnalysisError = "ANALYSIS_ERROR";   // 계산 오류
}

/// <summary>
/// 분석 입력.
/// </summary>
/// <param name="Fps">초당 프레임 수</param>
/// <param name="FrameCount">영상 전체 프레임 수(길이 계산용). 보통 Rgb.Count와 같다</param>
/// <param name="Rgb">프레임마다 얼굴 영역 평균 색</param>
/// <param name="FaceChecks">얼굴 검출 결과(프레임 번호, 찾았는지). null이면 모든 구간을 얼굴이 있는 것으로 본다</param>
/// <param name="ChestMotion">프레임 k와 k+1 사이 가슴 세로 움직임(길이 = 프레임 수 - 1). null이면 호흡은 "얼굴 인식 부족"</param>
/// <param name="TimestampsSec">
/// 프레임마다 실제 시각(초, 카메라 센서 시각). 주면 끊김·흔들림을 보정해 1/Fps 간격으로 다시 채운 뒤 분석한다(휴대폰 카메라용).
/// null이면 프레임이 일정한 간격이라고 보고 그대로 분석한다(영상 파일·정답지와 같음).
/// </param>
public sealed record AnalysisInput(
    double Fps, int FrameCount, IReadOnlyList<Rgb> Rgb,
    IReadOnlyList<(int Frame, bool Detected)>? FaceChecks = null,
    IReadOnlyList<double>? ChestMotion = null,
    IReadOnlyList<double>? TimestampsSec = null);

public sealed record SegmentResult(
    string SignalType, int StartMs, int EndMs, string Status, double? Value, string? HoldReason,
    double? RateRaw, double? PeakRatio, double FaceDetRate);

public sealed record SummaryResult(string SignalType, double? MeanValue, int ValidCount, int TotalCount);

public sealed record AnalysisResult(
    string Status, string? ErrorCode,
    IReadOnlyList<SegmentResult> Segments, IReadOnlyList<SummaryResult> Summary);

/// <summary>
/// 휴대폰 분석의 본체. 서버 엔진 analyze()의 구간 처리와 같은 순서:
///   구간 나누기(20초 창, 5초 간격) → 구간마다 얼굴 인식률 확인 → 심박(POS) · 호흡(가슴 움직임) 계산 → 판정 → 평균
/// </summary>
public static class RppgAnalyzer
{
    public static AnalysisResult Analyze(AnalysisInput input, AnalysisConfig? config = null)
    {
        var cfg = config ?? AnalysisConfig.Default;
        if (input.TimestampsSec is not null && input.Fps > 0 && double.IsFinite(input.Fps) && input.Rgb.Count >= 2)
        {
            input = ToUniformInput(input);
        }
        double fps = input.Fps;
        int n = input.FrameCount;
        if (!(fps > 0) || !double.IsFinite(fps) || n < 2)
            return Failed("VIDEO_UNREADABLE");
        double dur = n / fps;
        if (dur < cfg.MinSegSec)
            return Failed("VIDEO_TOO_SHORT");

        int nUsed = Math.Min(n, input.Rgb.Count);
        var rgb = input.Rgb is Rgb[] arr ? arr : input.Rgb.ToArray();
        double[]? chest = input.ChestMotion switch { null => null, double[] c => c, var c => c.ToArray() };

        // 구간 시작점: 0, 5, 10, ... (최소 길이가 들어가는 동안)
        var starts = new List<double>();
        for (double s = 0.0; s + cfg.MinSegSec <= dur + 1e-9; s += cfg.HopSec) starts.Add(s);

        var segments = new List<SegmentResult>();
        foreach (double s in starts)
        {
            double e = Math.Min(s + cfg.WinSec, dur);
            int i0 = (int)Math.Round(s * fps);                       // 파이썬 round와 같이 .5는 짝수 쪽
            int i1 = Math.Min((int)Math.Round(e * fps), nUsed);
            int startMs = (int)Math.Round(s * 1000), endMs = (int)Math.Round(e * 1000);
            double det = FaceDetRate(input.FaceChecks, i0, i1);

            // 심박
            segments.Add(det < cfg.FaceDetOkMin
                ? Hold("HR", startMs, endMs, HoldReason.RoiLost, det)
                : Measure("HR", startMs, endMs, det, cfg.Hr,
                    () => RateEstimator.Run(Pos.Compute(rgb.AsSpan(i0, Math.Max(0, i1 - i0)), fps), fps, cfg.Hr)));

            // 호흡 (가슴 움직임 신호의 [i0, max(i0+1, i1-1)) 구간, 파이썬 슬라이스처럼 범위 밖은 잘라 냄)
            if (chest is null || det < cfg.FaceDetOkMin)
            {
                segments.Add(Hold("RR", startMs, endMs, HoldReason.RoiLost, det));
            }
            else
            {
                int j0 = Math.Min(i0, chest.Length), j1 = Math.Min(Math.Max(i0 + 1, i1 - 1), chest.Length);
                segments.Add(Measure("RR", startMs, endMs, det, cfg.Rr,
                    () => RateEstimator.Run(chest.AsSpan(j0, Math.Max(0, j1 - j0)), fps, cfg.Rr)));
            }
        }

        var summary = new List<SummaryResult>();
        foreach (var type in new[] { "HR", "RR" })
        {
            var segs = segments.Where(x => x.SignalType == type).ToList();
            var vals = segs.Where(x => x.Status == SegmentStatus.Valid).Select(x => x.Value!.Value).ToArray();
            double? mean = vals.Length > 0 ? NumPyMath.PyRound(NumPyMath.Mean(vals), 1) : null;
            summary.Add(new SummaryResult(type, mean, vals.Length, segs.Count));
        }
        return new AnalysisResult("SUCCEEDED", null, segments, summary);
    }

    /// <summary>
    /// 판정 (엔진 _judge): 계산 실패 → 계산 오류, 리듬이 뚜렷하지 않음 → 신호가 약함, 범위 밖 → 값이 범위를 벗어남
    /// </summary>
    public static (string Status, string? Reason) Judge(double? rate, double ratio, BandConfig p)
    {
        if (rate is null || !double.IsFinite(rate.Value)) return (SegmentStatus.Hold, HoldReason.AnalysisError);
        if (ratio < p.PeakRatioMin) return (SegmentStatus.Hold, HoldReason.LowPeriodicity);
        if (!(p.RateMin <= rate && rate <= p.RateMax)) return (SegmentStatus.Hold, HoldReason.OutOfRange);
        return (SegmentStatus.Valid, null);
    }

    private static SegmentResult Measure(string type, int startMs, int endMs, double det, BandConfig p, Func<RateEstimator.Estimate> run)
    {
        try
        {
            var est = run();
            var (status, reason) = Judge(est.Rate, est.PeakRatio, p);
            double? value = status == SegmentStatus.Valid ? NumPyMath.PyRound(est.Rate!.Value, 1) : null;
            return new SegmentResult(type, startMs, endMs, status, value, reason, est.Rate, est.PeakRatio, det);
        }
        catch (Exception)
        {
            // 엔진과 같이: 이 구간만 "계산 오류"로 두고 다음 구간을 계속 계산한다
            return Hold(type, startMs, endMs, HoldReason.AnalysisError, det);
        }
    }

    /// <summary>구간 [i0, i1) 안에서 얼굴 검출을 한 프레임 중 찾은 비율. 검출 기록이 없으면 0, 검출을 안 쓰면(null) 1</summary>
    private static double FaceDetRate(IReadOnlyList<(int Frame, bool Detected)>? checks, int i0, int i1)
    {
        if (checks is null) return 1.0;
        int total = 0, found = 0;
        foreach (var (frame, detected) in checks)
        {
            if (frame < i0 || frame >= i1) continue;
            total++;
            if (detected) found++;
        }
        return total == 0 ? 0.0 : (double)found / total;
    }

    /// <summary>
    /// 실제 시각을 이용해 입력 전체를 1/Fps 간격으로 다시 채운다.
    /// 평균 색·가슴 움직임은 직선으로 이어 채우고, 얼굴 검출 기록은 원래 시각에 가장 가까운 새 프레임 번호로 옮긴다.
    /// </summary>
    private static AnalysisInput ToUniformInput(AnalysisInput input)
    {
        var times = input.TimestampsSec!;
        var rgb = Resampler.ToUniform(times, input.Rgb, input.Fps);
        double t0 = times.Where(double.IsFinite).DefaultIfEmpty(0).First();

        IReadOnlyList<double>? chest = null;
        if (input.ChestMotion is { } motion && motion.Count == input.Rgb.Count - 1 && rgb.Length >= 2)
        {
            // 가슴 움직임 k는 프레임 k → k+1 사이 값이므로 프레임 k의 시각에 둔다
            chest = Resampler.ToUniform(times.Take(motion.Count).ToArray(), motion, input.Fps, rgb.Length - 1);
        }

        List<(int Frame, bool Detected)>? checks = null;
        if (input.FaceChecks is { } original)
        {
            checks = [];
            foreach (var (frame, detected) in original)
            {
                if (frame < 0 || frame >= times.Count || !double.IsFinite(times[frame])) continue;
                int k = Resampler.ToGridIndex(times[frame], t0, input.Fps);
                if (k >= 0 && k < rgb.Length) checks.Add((k, detected));
            }
        }

        // 측정 길이(= FrameCount / Fps)는 원래 프레임 수로 계산한다(서버 엔진이 영상 길이를 "프레임 수 ÷ fps"로 세는 것과 같게).
        // 다시 채운 프레임 수(rgb.Length)로 세면 29.98초처럼 30초에 살짝 못 미쳐 마지막 구간(10~30초)이 빠진다(2026-11-13 정답 호흡 시험에서 발견).
        return input with { FrameCount = Math.Max(input.FrameCount, rgb.Length), Rgb = rgb, FaceChecks = checks, ChestMotion = chest, TimestampsSec = null };
    }

    private static SegmentResult Hold(string type, int startMs, int endMs, string reason, double det) =>
        new(type, startMs, endMs, SegmentStatus.Hold, null, reason, null, null, det);

    private static AnalysisResult Failed(string code) => new("FAILED", code, [], []);
}
