namespace WaveEye.Analysis;

/// <summary>실시간 값의 상태</summary>
public enum LiveStatus
{
    /// <summary>아직 재료가 부족함(심박 8초·호흡 13초 전). 화면: "○초 후 표시"</summary>
    Collecting,
    /// <summary>값이 있음</summary>
    Value,
    /// <summary>계산은 했지만 믿기 어려움(신호가 약함·범위 밖·가슴이 안 보임). 화면: "--"</summary>
    Unclear,
}

/// <summary>
/// 실시간 값 하나(심박 또는 호흡).
/// </summary>
/// <param name="Status">상태</param>
/// <param name="Bpm">분당 횟수(Value일 때만, 정수로 반올림)</param>
/// <param name="SecondsLeft">Collecting일 때 표시까지 남은 초(올림)</param>
/// <param name="Reason">Unclear일 때 이유(HoldReason과 같은 코드, 로그용)</param>
/// <param name="Raw">이번에 계산한 값 그대로(판정 전, 중앙값 전). 범위 밖이라 숨긴 값이 얼마였는지 로그로 확인하는 용도</param>
public readonly record struct LiveValue(LiveStatus Status, int? Bpm, int SecondsLeft, string? Reason, double? Raw = null)
{
    public static LiveValue Collecting(double secondsLeft) => new(LiveStatus.Collecting, null, (int)Math.Ceiling(Math.Max(secondsLeft, 0)), null);
    public static LiveValue Unclear(string reason, double? raw = null) => new(LiveStatus.Unclear, null, 0, reason, raw);
    public static LiveValue Of(double bpm, double? raw = null) => new(LiveStatus.Value, (int)Math.Round(bpm, MidpointRounding.AwayFromZero), 0, null, raw);
}

/// <summary>실시간 읽기 한 번의 결과</summary>
public sealed record LiveReading(LiveValue Hr, LiveValue Rr);

/// <summary>
/// 실시간 표시 설정.
/// </summary>
/// <param name="HrStartSec">심박수를 처음 보여 주는 시점(초). 심박은 1초에 1번쯤 뛰므로 8초면 8번쯤 반복이 쌓인다</param>
/// <param name="HrWindowSec">심박수 계산에 쓰는 최근 구간 길이(초)</param>
/// <param name="RrStartSec">호흡수를 처음 보여 주는 시점(초). 호흡은 3~5초에 1번이라 13초면 3번쯤 쌓인다</param>
/// <param name="RrWindowSec">호흡수 계산에 쓰는 최근 구간 길이(초). 최종 결과의 구간 길이(20초)와 같다</param>
/// <param name="SmoothCount">최근 몇 번의 계산값 중 가운데 값(중앙값)을 보여 줄지. 한 번 튀는 값을 걸러 낸다</param>
public sealed record LiveOptions(
    double HrStartSec = 8, double HrWindowSec = 10,
    double RrStartSec = 13, double RrWindowSec = 20,
    int SmoothCount = 3)
{
    public static LiveOptions Default { get; } = new();

    /// <summary>기록기에서 꺼낼 최근 구간 길이(둘 중 긴 쪽)</summary>
    public double SnapshotSec => Math.Max(HrWindowSec, RrWindowSec);
}

/// <summary>
/// 측정 중 실시간 심박수·호흡수. 30초 최종 결과(RppgAnalyzer)와 같은 계산(POS·가슴 움직임 → 주파수 분석 → 판정)을
/// "최근 몇 초"에만 적용한다. 화면이 1초마다 기록기의 최근 구간(<see cref="OnDeviceRecorder.SnapshotRecent"/>)을 넘겨 부른다.
///
/// 최종 결과와 다른 점(그래서 화면에 "참고용"이라고 안내한다):
///   - 구간이 짧다(심박 최대 10초, 처음에는 8초) → 최종(20초 구간 3개 평균)보다 거칠고 흔들린다.
///   - 최근 3번 계산값의 중앙값을 보여 줘 한 번 튀는 값은 걸러 낸다.
///   - 이 값은 저장하지 않는다. 서버·기록에는 30초 최종 결과만 남는다.
///
/// 측정 1회마다 새로 만든다(중앙값 기록을 이어 쓰지 않도록). 한 스레드에서만 부른다.
/// </summary>
public sealed class LiveRateMonitor(LiveOptions? options = null, AnalysisConfig? config = null)
{
    private readonly LiveOptions _opt = options ?? LiveOptions.Default;
    private readonly AnalysisConfig _cfg = config ?? OnDeviceEngine.Config;
    private readonly Queue<double?> _hrHistory = new();
    private readonly Queue<double?> _rrHistory = new();

    public LiveOptions Options => _opt;

    /// <summary>
    /// 최근 구간으로 한 번 계산한다. elapsedSec는 측정 시작부터 지난 시간(기록기 ElapsedSeconds).
    /// 계산이 수 ms 걸리므로 화면 스레드가 아닌 곳에서 부른다.
    /// </summary>
    public LiveReading Update(OnDeviceCaptureData? recent, double elapsedSec)
    {
        if (recent is null || recent.FrameCount < 2)
        {
            return new LiveReading(LiveValue.Collecting(_opt.HrStartSec - elapsedSec), LiveValue.Collecting(_opt.RrStartSec - elapsedSec));
        }

        var times = recent.TimesSec();
        double span = times[^1];
        if (!(span > 0))
        {
            return new LiveReading(LiveValue.Collecting(_opt.HrStartSec - elapsedSec), LiveValue.Collecting(_opt.RrStartSec - elapsedSec));
        }
        double fps = (recent.FrameCount - 1) / span;

        var hr = elapsedSec < _opt.HrStartSec
            ? LiveValue.Collecting(_opt.HrStartSec - elapsedSec)
            : Smooth(_hrHistory, EstimateHr(recent, times, fps));
        var rr = elapsedSec < _opt.RrStartSec
            ? LiveValue.Collecting(_opt.RrStartSec - elapsedSec)
            : Smooth(_rrHistory, EstimateRr(recent, times, fps));
        return new LiveReading(hr, rr);
    }

    /// <summary>
    /// 이번 값이 유효하면 최근 SmoothCount번 중 유효한 값들의 중앙값을 보여 준다.
    /// 이번 값이 믿기 어려우면 그대로 "--"(이전 값을 붙잡아 두지 않는다: 지금 신호가 나쁘다는 걸 정직하게 보여 줌).
    /// </summary>
    private LiveValue Smooth(Queue<double?> history, (double? Rate, string? Reason, double? Raw) now)
    {
        history.Enqueue(now.Rate);
        while (history.Count > Math.Max(1, _opt.SmoothCount)) history.Dequeue();
        if (now.Rate is null) return LiveValue.Unclear(now.Reason ?? HoldReason.AnalysisError, now.Raw);

        var values = history.Where(v => v.HasValue).Select(v => v!.Value).Order().ToArray();
        double median = values.Length % 2 == 1
            ? values[values.Length / 2]
            : (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2;
        return LiveValue.Of(median, now.Raw);
    }

    /// <summary>심박: 최근 HrWindowSec초의 얼굴 색 → 일정 간격으로 다시 채움 → POS → 주파수 분석 → 판정</summary>
    private (double?, string?, double?) EstimateHr(OnDeviceCaptureData data, double[] times, double fps)
    {
        int i0 = FirstIndexFrom(times, times[^1] - _opt.HrWindowSec);
        int count = times.Length - i0;
        if (count < 2) return (null, HoldReason.AnalysisError, null);
        try
        {
            var rgb = Resampler.ToUniform(new ArraySegment<double>(times, i0, count), new ArraySegment<Rgb>(data.Rgb, i0, count), fps);
            var est = RateEstimator.Run(Pos.Compute(rgb, fps), fps, _cfg.Hr);
            var (status, reason) = RppgAnalyzer.Judge(est.Rate, est.PeakRatio, _cfg.Hr);
            return status == SegmentStatus.Valid ? (est.Rate, null, est.Rate) : (null, reason, est.Rate);
        }
        catch (Exception)
        {
            return (null, HoldReason.AnalysisError, null);
        }
    }

    /// <summary>
    /// 호흡: 최근 RrWindowSec초의 가슴 움직임 → 일정 간격으로 다시 채움 → 주파수 분석 → 판정.
    /// 가슴을 쓸 수 있던 프레임이 절반 미만이면 "얼굴 인식 부족"(최종 결과의 구간 판정과 같은 기준).
    /// </summary>
    private (double?, string?, double?) EstimateRr(OnDeviceCaptureData data, double[] times, double fps)
    {
        int i0 = FirstIndexFrom(times, times[^1] - _opt.RrWindowSec);
        int frames = times.Length - i0;
        int pairs = Math.Min(frames - 1, data.ChestMotion.Length - i0);   // 쌍 k = 프레임 k → k+1
        if (pairs < 2) return (null, HoldReason.RoiLost, null);

        int present = 0;
        for (int i = i0; i < times.Length; i++) if (data.ChestPresent[i]) present++;
        if ((double)present / frames < _cfg.FaceDetOkMin) return (null, HoldReason.RoiLost, null);

        try
        {
            // 쌍 k의 값은 프레임 k의 시각에 둔다(최종 분석과 같음)
            var t = new ArraySegment<double>(times, i0, pairs);
            int grid = Resampler.GridCount(t.ToArray(), fps);
            var motion = Resampler.ToUniform(t, new ArraySegment<double>(data.ChestMotion, i0, pairs), fps, grid);
            var est = RateEstimator.Run(motion, fps, _cfg.Rr);
            var (status, reason) = RppgAnalyzer.Judge(est.Rate, est.PeakRatio, _cfg.Rr);
            return status == SegmentStatus.Valid ? (est.Rate, null, est.Rate) : (null, reason, est.Rate);
        }
        catch (Exception)
        {
            return (null, HoldReason.AnalysisError, null);
        }
    }

    /// <summary>시각이 from 이상인 첫 프레임 번호</summary>
    private static int FirstIndexFrom(double[] times, double from)
    {
        int i = Array.BinarySearch(times, from);
        return i >= 0 ? i : ~i;
    }
}
