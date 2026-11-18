namespace WaveEye.Analysis;

/// <summary>실시간 값의 상태</summary>
public enum LiveStatus
{
    /// <summary>아직 재료가 부족함(심박 5초·호흡 13초 전). 화면: "○초 후"</summary>
    Collecting,
    /// <summary>
    /// 흐린 숫자: 숫자는 있지만 믿을 만한 정도가 낮음. 화면: 흐린 숫자 + "추정 중".
    /// 심박 5~8초 미리 보기, 그리고 리듬은 약하지만 최근 값들이 비슷하게 이어질 때(심박 8초~, 호흡 13초~)
    /// </summary>
    Preview,
    /// <summary>값이 있음</summary>
    Value,
    /// <summary>계산은 했지만 믿기 어려움(신호가 약함·범위 밖·가슴이 안 보임). 화면: "--"</summary>
    Unclear,
}

/// <summary>
/// 실시간 값 하나(심박 또는 호흡).
/// </summary>
/// <param name="Status">상태</param>
/// <param name="Bpm">분당 횟수(Value·Preview일 때만, 정수로 반올림)</param>
/// <param name="SecondsLeft">Collecting일 때 표시까지 남은 초(올림)</param>
/// <param name="Reason">Unclear일 때 이유(HoldReason과 같은 코드, 로그용)</param>
/// <param name="Raw">이번에 계산한 값 그대로(판정 전, 중앙값 전). 범위 밖이라 숨긴 값이 얼마였는지 로그로 확인하는 용도</param>
/// <param name="Ratio">이번 계산의 리듬 뚜렷함(peak ratio, 0~1). 로그로 기준값이 적당한지 확인하는 용도</param>
/// <param name="Held">이번 계산은 믿기 어려웠지만 직전 숫자를 잠깐 유지해 보여 주는 중(LiveOptions.HoldSec). Reason에 이번 이유가 있다</param>
public readonly record struct LiveValue(LiveStatus Status, int? Bpm, int SecondsLeft, string? Reason, double? Raw = null, double? Ratio = null, bool Held = false)
{
    public static LiveValue Collecting(double secondsLeft) => new(LiveStatus.Collecting, null, (int)Math.Ceiling(Math.Max(secondsLeft, 0)), null);
    public static LiveValue Unclear(string reason, double? raw = null) => new(LiveStatus.Unclear, null, 0, reason, raw);
    public static LiveValue Of(double bpm, double? raw = null) => new(LiveStatus.Value, (int)Math.Round(bpm, MidpointRounding.AwayFromZero), 0, null, raw);
    public static LiveValue PreviewOf(double bpm, double? raw = null) => new(LiveStatus.Preview, (int)Math.Round(bpm, MidpointRounding.AwayFromZero), 0, null, raw);
}

/// <summary>실시간 읽기 한 번의 결과</summary>
public sealed record LiveReading(LiveValue Hr, LiveValue Rr);

/// <summary>
/// 실시간 표시 설정.
/// </summary>
/// <param name="HrPreviewSec">심박수를 흐린 숫자("추정 중")로 먼저 보여 주는 시점(초). 5번쯤 반복이 쌓인 때라 많이 흔들릴 수 있다</param>
/// <param name="HrStartSec">심박수를 진한 숫자로 보여 주는 시점(초). 심박은 1초에 1번쯤 뛰므로 8초면 8번쯤 반복이 쌓인다</param>
/// <param name="HrWindowSec">심박수 계산에 쓰는 최근 구간 길이(초)</param>
/// <param name="RrStartSec">호흡수를 처음 보여 주는 시점(초). 호흡은 3~5초에 1번이라 13초면 3번쯤 쌓인다</param>
/// <param name="RrWindowSec">호흡수 계산에 쓰는 최근 구간 길이(초). 최종 결과의 구간 길이(20초)와 같다</param>
/// <param name="SmoothCount">최근 몇 번의 계산값 중 가운데 값(중앙값)을 보여 줄지. 한 번 튀는 값을 걸러 낸다</param>
/// <param name="HrPreviewPeakRatioMin">심박 미리 보기(5~8초)에 필요한 리듬 뚜렷함</param>
/// <param name="HrPeakRatioMin">심박 진한 숫자(8초~)에 필요한 리듬 뚜렷함</param>
/// <param name="RrPeakRatioMin">호흡(13초~)에 필요한 리듬 뚜렷함</param>
/// <param name="HrHintPeakRatioMin">심박 흐린 숫자(8초~)에 필요한 최소 리듬 뚜렷함</param>
/// <param name="HrHintConsistentBpm">심박 흐린 숫자: 최근 HrHintCount번의 계산값이 이 폭(회/분) 안이어야 한다</param>
/// <param name="HrHintCount">심박 흐린 숫자: 비교할 최근 계산 횟수(이번 포함)</param>
/// <param name="RrHintPeakRatioMin">호흡 흐린 숫자에 필요한 최소 리듬 뚜렷함</param>
/// <param name="RrHintConsistentBpm">호흡 흐린 숫자: 최근 RrHintCount번의 계산값이 이 폭(회/분) 안이어야 한다</param>
/// <param name="RrHintCount">호흡 흐린 숫자: 비교할 최근 계산 횟수(이번 포함)</param>
/// <param name="HoldSec">
/// 진한 숫자가 나온 뒤 계산값이 허용 범위 밖(예: 호흡 8~28 밖)으로 튀면 직전 숫자를 이 시간(초)까지 유지한다. 1초마다 숫자와 "확인 중"이
/// 번갈아 깜빡이지 않게 하려는 것(2026-11-18 14:50 실기기: 호흡 계산값이 19.2~19.6과 7.2~7.9(범위 끝)를 번갈아 냄, 직접 센 호흡 분당 20회).
/// 범위 안에서 뚜렷함만 낮은 경우·가슴이 안 보이는 경우(ROI_LOST)는 유지하지 않고 바로 알린다.
/// 진한 숫자만, 범위 밖 값일 때만 유지하는 이유: 모든 "믿기 어려움"을 유지하면 잡음이 숫자로 보이는 시간이 2배쯤 늘었다(호흡 잡음 7% → 13%).
/// 잡음의 계산값은 범위 전체에 흩어져 범위 밖으로 나가는 경우가 적고, 14:50처럼 범위 끝(분당 7.2)에 붙는 값은 범위 밖이다
/// </param>
/// <remarks>
/// 리듬 뚜렷함 기준을 최종 결과(0.25, 20초 구간용)보다 높게 두는 이유: 구간이 짧으면 주파수 칸이 적어 잡음도 "한 빠르기에 몰린 것"처럼 보인다.
/// 가짜 신호 30개씩 잰 값(2026-11-18, LiveRateMonitorTests 참고):
///   심박 잡음 5초 최대 0.60 · 8초 최대 0.51 · 10초 최대 0.46 / 진짜 맥박 0.83~0.97 / 약한 맥박 10%가 0.67 이하
///   호흡 잡음 13초 90%가 0.68 이하 · 20초 0.65 이하 / 진짜 호흡 0.68~0.98
/// → 심박 미리 보기 0.62, 심박 0.55, 호흡 0.70(0.65는 가슴 잡음 120번 중 17번 통과, 0.70은 테스트 참고).
///
/// 그런데 실제 휴대폰 신호는 가짜 신호보다 뚜렷함이 낮다(2026-11-18 실기기: 심박 8~10초 구간 0.45~0.77, 호흡 0.58~0.86).
/// 0.55만 쓰면 8~21초 동안 심박이 "--"였다(그 사이 계산값 73~80, 최종 75.4). 그래서 "느슨한 기준 + 연달아 비슷함"을 함께 쓴다:
///   뚜렷함이 엄격한 기준에 못 미쳐도, 느슨한 기준(심박 0.45) 이상이고 최근 3번(1초 간격)의 계산값이 서로 4회/분 안이면 보여 준다.
///   (실기기 기록에 적용하면 8~21초의 심박이 거의 계속 보인다)
/// 단, 1초마다 구간이 90% 겹쳐서 잡음도 연달아 비슷하게 나올 수 있다. 잡음 30개 × 22초로 잰 "숫자로 나온 비율":
///   심박 엄격만 2% · 0.40/±5 13% · 0.45/±4 6%(채택) / 호흡 엄격만 7% · 느슨 0.50~0.55 9~14%
/// → 호흡은 실기기 뚜렷함이 대부분 0.70 이상이라 느슨한 기준을 쓰지 않는다(RrLoosePeakRatioMin = 엄격 기준과 같게 둠 = 꺼짐). 실기기 로그(WaveEye/live의 "뚜렷")로 다시 조정한다.
///
/// 두 번째 실기기 측정(2026-11-18 14:27)은 더 약했다: 심박 뚜렷함 0.33~0.49인데 계산값은 74~82로 최종 76.2와 맞았다(25초까지 "--").
/// 짧은 구간에서는 뚜렷함만으로 진짜 약한 맥박과 잡음을 가를 수 없다(가짜 잡음도 10초 구간 중앙값 0.32, 90%가 0.47 이하).
/// 그래서 진한 숫자 기준은 그대로 두고, 그보다 약한 경우는 흐린 숫자("추정 중")로 보여 준다:
///   뚜렷함 0.30 이상 + 최근 4번(이번 포함) 계산값이 서로 5회/분 안 → 4번의 중앙값을 흐린 숫자로.
///   (14:27 기록에 적용하면 11초부터 흐린 숫자가 이어진다. 1초마다 부르는 가짜 잡음에서는 약 4분의 1이 흐린 숫자로 나온다 → "추정 중"으로 구분)
///
/// 호흡도 같다(2026-11-18 14:41, 휴대폰 바닥 고정, 직접 센 호흡 30초 12번 = 분당 24회): 18~29초 계산값 22.6~24.0(최종 23.2)인데
/// 뚜렷함 0.40~0.66이라 0.70 기준에 막혀 26·29초에만 보였다. → 호흡도 흐린 숫자를 쓴다(RrHint*, 값은 테스트로 정함).
/// </remarks>
public sealed record LiveOptions(
    double HrPreviewSec = 5, double HrStartSec = 8, double HrWindowSec = 10,
    double RrStartSec = 13, double RrWindowSec = 20,
    int SmoothCount = 3,
    double HrPreviewPeakRatioMin = 0.62, double HrPeakRatioMin = 0.55, double RrPeakRatioMin = 0.70,
    double HrLoosePeakRatioMin = 0.45, double HrConsistentBpm = 4,
    double RrLoosePeakRatioMin = 0.70, double RrConsistentBpm = 2,
    int ConsistentCount = 3,
    double HrHintPeakRatioMin = 0.30, double HrHintConsistentBpm = 5, int HrHintCount = 4,
    double RrHintPeakRatioMin = 0.35, double RrHintConsistentBpm = 2, int RrHintCount = 4,
    double HoldSec = 2)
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
///   - 구간이 짧다(심박 최대 10초, 처음에는 5초) → 최종(20초 구간 3개 평균)보다 거칠고 흔들린다.
///   - 그래서 "리듬 뚜렷함" 기준을 최종보다 높게 둔다(LiveOptions 설명 참고). 잡음이 숫자로 나오지 않게 하려는 것.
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
    private readonly Queue<double?> _hrPreviewHistory = new();   // 미리 보기 값은 진한 숫자의 중앙값에 섞지 않는다
    private readonly Queue<double?> _rrHistory = new();
    // 최근 계산값(판정 전)과 뚜렷함. "연달아 비슷함" 판단용. 미리 보기 값도 넣는다(8초에 바로 판단할 수 있게)
    private readonly Queue<(double? Raw, double? Ratio)> _hrRaw = new();
    private readonly Queue<(double? Raw, double? Ratio)> _rrRaw = new();
    private readonly Queue<(double? Raw, double? Ratio)> _hrHint = new();   // 흐린 숫자 판단용(최근 HrHintCount-1번)
    private readonly Queue<(double? Raw, double? Ratio)> _rrHint = new();
    // 마지막으로 숫자를 보여 준 값과 시각(잠깐 유지용)
    private (LiveValue Value, double AtSec)? _hrShown, _rrShown;

    public LiveOptions Options => _opt;

    /// <summary>
    /// 최근 구간으로 한 번 계산한다. elapsedSec는 측정 시작부터 지난 시간(기록기 ElapsedSeconds).
    /// 계산이 수 ms 걸리므로 화면 스레드가 아닌 곳에서 부른다.
    /// </summary>
    public LiveReading Update(OnDeviceCaptureData? recent, double elapsedSec)
    {
        if (recent is null || recent.FrameCount < 2)
        {
            return new LiveReading(LiveValue.Collecting(_opt.HrPreviewSec - elapsedSec), LiveValue.Collecting(_opt.RrStartSec - elapsedSec));
        }

        var times = recent.TimesSec();
        double span = times[^1];
        if (!(span > 0))
        {
            return new LiveReading(LiveValue.Collecting(_opt.HrPreviewSec - elapsedSec), LiveValue.Collecting(_opt.RrStartSec - elapsedSec));
        }
        double fps = (recent.FrameCount - 1) / span;

        LiveValue hr;
        if (elapsedSec < _opt.HrPreviewSec)
        {
            hr = LiveValue.Collecting(_opt.HrPreviewSec - elapsedSec);
        }
        else if (elapsedSec < _opt.HrStartSec)
        {
            // 미리 보기: 계산이 믿기 어려우면 "--" 대신 진한 숫자까지 남은 초를 보여 준다(아직 기다리는 중이므로)
            var est = EstimateHr(recent, times, fps, _opt.HrPreviewPeakRatioMin);
            Remember(_hrRaw, est);   // 미리 보기는 엄격한 기준만 쓴다(처음 몇 초는 비교할 값이 적다)
            Remember(_hrHint, est, _opt.HrHintCount);
            var preview = Smooth(_hrPreviewHistory, est);
            hr = preview.Status == LiveStatus.Value
                ? LiveValue.PreviewOf(preview.Bpm!.Value, preview.Raw) with { Ratio = preview.Ratio }
                : LiveValue.Collecting(_opt.HrStartSec - elapsedSec) with { Raw = preview.Raw, Reason = preview.Reason, Ratio = preview.Ratio };
        }
        else
        {
            var est = EstimateHr(recent, times, fps, _opt.HrPeakRatioMin);
            var hint = Hint(est, _hrHint, _cfg.Hr, _opt.HrHintPeakRatioMin, _opt.HrHintConsistentBpm, _opt.HrHintCount);
            est = AllowIfConsistent(est, _hrRaw, _cfg.Hr, _opt.HrLoosePeakRatioMin, _opt.HrConsistentBpm);
            hr = Smooth(_hrHistory, est);
            if (hr.Status == LiveStatus.Unclear && hint is { } h)
            {
                hr = LiveValue.PreviewOf(h, est.Raw) with { Ratio = est.Ratio, Reason = est.Reason };
            }
        }
        LiveValue rr;
        if (elapsedSec < _opt.RrStartSec)
        {
            rr = LiveValue.Collecting(_opt.RrStartSec - elapsedSec);
        }
        else
        {
            var est = EstimateRr(recent, times, fps);
            var hint = Hint(est, _rrHint, _cfg.Rr, _opt.RrHintPeakRatioMin, _opt.RrHintConsistentBpm, _opt.RrHintCount);
            est = AllowIfConsistent(est, _rrRaw, _cfg.Rr, _opt.RrLoosePeakRatioMin, _opt.RrConsistentBpm);
            rr = Smooth(_rrHistory, est);
            if (rr.Status == LiveStatus.Unclear && hint is { } h)
            {
                rr = LiveValue.PreviewOf(h, est.Raw) with { Ratio = est.Ratio, Reason = est.Reason };
            }
        }
        return new LiveReading(Hold(hr, ref _hrShown, elapsedSec, _cfg.Hr), Hold(rr, ref _rrShown, elapsedSec, _cfg.Rr));
    }

    /// <summary>
    /// 이번 값이 유효하면 최근 SmoothCount번 중 유효한 값들의 중앙값을 보여 준다.
    /// 이번 값이 믿기 어려우면 그대로 "--"(이전 값을 붙잡아 두지 않는다: 지금 신호가 나쁘다는 걸 정직하게 보여 줌).
    /// </summary>
    private LiveValue Smooth(Queue<double?> history, Estimate now)
    {
        history.Enqueue(now.Rate);
        while (history.Count > Math.Max(1, _opt.SmoothCount)) history.Dequeue();
        if (now.Rate is null) return LiveValue.Unclear(now.Reason ?? HoldReason.AnalysisError, now.Raw) with { Ratio = now.Ratio };

        var values = history.Where(v => v.HasValue).Select(v => v!.Value).Order().ToArray();
        double median = values.Length % 2 == 1
            ? values[values.Length / 2]
            : (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2;
        return LiveValue.Of(median, now.Raw) with { Ratio = now.Ratio };
    }

    /// <summary>
    /// 엄격한 기준에서 "신호가 약함"으로 떨어졌어도, 느슨한 기준 이상이고 직전 계산값들과 연달아 비슷하면(범위 안이면) 보여 준다.
    /// 이번 계산값은 판단 뒤 기록에 넣는다.
    /// </summary>
    private Estimate AllowIfConsistent(Estimate now, Queue<(double? Raw, double? Ratio)> raws, BandConfig band, double loose, double tolerance)
    {
        bool allow = now.Rate is null
            && now.Reason == HoldReason.LowPeriodicity
            && now.Raw is { } raw && now.Ratio >= loose
            && band.RateMin <= raw && raw <= band.RateMax
            && raws.Count >= _opt.ConsistentCount - 1
            && raws.All(r => r.Raw.HasValue && r.Ratio >= loose)
            && Spread(raws.Select(r => r.Raw!.Value).Append(raw)) <= tolerance;
        Remember(raws, now);
        return allow ? now with { Rate = now.Raw, Reason = null } : now;
    }

    private void Remember(Queue<(double? Raw, double? Ratio)> raws, Estimate e, int? count = null)
    {
        raws.Enqueue((e.Raw, e.Ratio));
        while (raws.Count > Math.Max(0, (count ?? _opt.ConsistentCount) - 1)) raws.Dequeue();
    }

    /// <summary>
    /// 흐린 숫자: 뚜렷함이 min 이상이고 최근 count번(이번 포함)의 계산값이 모두 범위 안이며
    /// 서로 tolerance(회/분) 안이면 그 중앙값. 아니면 null. 이번 계산값은 판단 뒤 기록에 넣는다.
    /// </summary>
    private double? Hint(Estimate now, Queue<(double? Raw, double? Ratio)> history, BandConfig band, double min, double tolerance, int count)
    {
        bool Ok((double? Raw, double? Ratio) r) => r.Raw is { } v && r.Ratio >= min && band.RateMin <= v && v <= band.RateMax;

        var all = history.Append((now.Raw, now.Ratio)).ToArray();
        double? result = null;
        if (all.Length >= count && all.All(Ok))
        {
            var values = all.Select(r => r.Raw!.Value).Order().ToArray();
            if (values[^1] - values[0] <= tolerance)
            {
                result = values.Length % 2 == 1
                    ? values[values.Length / 2]
                    : (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2;
            }
        }
        Remember(history, now, count);
        return result;
    }

    private static double Spread(IEnumerable<double> values)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var v in values) { min = Math.Min(min, v); max = Math.Max(max, v); }
        return max - min;
    }

    /// <summary>
    /// 진한 숫자를 보여 주면 기억해 두고, 이번 계산값이 허용 범위 밖이면 HoldSec초까지는 직전 숫자를 그대로 보여 준다.
    /// 흐린 숫자가 나오면 기억을 지운다(흐린 숫자 뒤에 옛 진한 숫자가 다시 나오지 않게).
    /// </summary>
    private LiveValue Hold(LiveValue now, ref (LiveValue Value, double AtSec)? shown, double elapsedSec, BandConfig band)
    {
        if (now.Status == LiveStatus.Value)
        {
            shown = (now, elapsedSec);
            return now;
        }
        if (now.Status == LiveStatus.Preview)
        {
            shown = null;
            return now;
        }
        if (now.Status == LiveStatus.Unclear && now.Reason != HoldReason.RoiLost
            && now.Raw is { } raw && (raw < band.RateMin || raw > band.RateMax)
            && shown is { } last && elapsedSec - last.AtSec <= _opt.HoldSec + 0.05)
        {
            return last.Value with { Raw = now.Raw, Ratio = now.Ratio, Reason = now.Reason, Held = true };
        }
        return now;
    }

    /// <summary>계산 1번의 결과: 판정을 통과하면 Rate, 아니면 Reason. Raw·Ratio는 로그용</summary>
    private readonly record struct Estimate(double? Rate, string? Reason, double? Raw, double? Ratio);

    /// <summary>최종 결과와 같은 판정(Judge)을 하되 리듬 뚜렷함 기준만 실시간용(peakMin)으로 높인다</summary>
    private static Estimate Judged(RateEstimator.Estimate est, BandConfig band, double peakMin)
    {
        var strict = band with { PeakRatioMin = Math.Max(band.PeakRatioMin, peakMin) };
        var (status, reason) = RppgAnalyzer.Judge(est.Rate, est.PeakRatio, strict);
        return status == SegmentStatus.Valid
            ? new Estimate(est.Rate, null, est.Rate, est.PeakRatio)
            : new Estimate(null, reason, est.Rate, est.PeakRatio);
    }

    /// <summary>심박: 최근 HrWindowSec초의 얼굴 색 → 일정 간격으로 다시 채움 → POS → 주파수 분석 → 판정</summary>
    private Estimate EstimateHr(OnDeviceCaptureData data, double[] times, double fps, double peakMin)
    {
        int i0 = FirstIndexFrom(times, times[^1] - _opt.HrWindowSec);
        int count = times.Length - i0;
        if (count < 2) return new Estimate(null, HoldReason.AnalysisError, null, null);
        try
        {
            var rgb = Resampler.ToUniform(new ArraySegment<double>(times, i0, count), new ArraySegment<Rgb>(data.Rgb, i0, count), fps);
            return Judged(RateEstimator.Run(Pos.Compute(rgb, fps), fps, _cfg.Hr), _cfg.Hr, peakMin);
        }
        catch (Exception)
        {
            return new Estimate(null, HoldReason.AnalysisError, null, null);
        }
    }

    /// <summary>
    /// 호흡: 최근 RrWindowSec초의 가슴 움직임 → 일정 간격으로 다시 채움 → 주파수 분석 → 판정.
    /// 가슴을 쓸 수 있던 프레임이 절반 미만이면 "얼굴 인식 부족"(최종 결과의 구간 판정과 같은 기준).
    /// </summary>
    private Estimate EstimateRr(OnDeviceCaptureData data, double[] times, double fps)
    {
        int i0 = FirstIndexFrom(times, times[^1] - _opt.RrWindowSec);
        int frames = times.Length - i0;
        int pairs = Math.Min(frames - 1, data.ChestMotion.Length - i0);   // 쌍 k = 프레임 k → k+1
        if (pairs < 2) return new Estimate(null, HoldReason.RoiLost, null, null);

        int present = 0;
        for (int i = i0; i < times.Length; i++) if (data.ChestPresent[i]) present++;
        if ((double)present / frames < _cfg.FaceDetOkMin) return new Estimate(null, HoldReason.RoiLost, null, null);

        try
        {
            // 쌍 k의 값은 프레임 k의 시각에 둔다(최종 분석과 같음)
            var t = new ArraySegment<double>(times, i0, pairs);
            int grid = Resampler.GridCount(t.ToArray(), fps);
            var motion = Resampler.ToUniform(t, new ArraySegment<double>(data.ChestMotion, i0, pairs), fps, grid);
            return Judged(RateEstimator.Run(motion, fps, _cfg.Rr), _cfg.Rr, _opt.RrPeakRatioMin);
        }
        catch (Exception)
        {
            return new Estimate(null, HoldReason.AnalysisError, null, null);
        }
    }

    /// <summary>시각이 from 이상인 첫 프레임 번호</summary>
    private static int FirstIndexFrom(double[] times, double from)
    {
        int i = Array.BinarySearch(times, from);
        return i >= 0 ? i : ~i;
    }
}
