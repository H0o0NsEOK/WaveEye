namespace WaveEye.Analysis;

/// <summary>
/// 사용자에게 알릴 측정 문제 코드. 재홍 stream.py ISSUE_ORDER(PR #44, 2026-11-23)와 같은 코드·같은 순서이고,
/// 앱에만 있는 "가슴 상자를 쓸 수 없음"(NO_CHEST)을 얼굴 다음에 끼워 넣었다(stream.py에는 가슴 상자 판단이 없음).
/// 여러 문제가 겹치면 <see cref="Order"/>의 앞쪽(심각한 것)을 고른다.
/// </summary>
public static class MeasurementIssue
{
    public const string NoFace = "NO_FACE";                 // 얼굴을 못 찾음(심박 구간의 얼굴 인식 부족)
    public const string NoChest = "NO_CHEST";               // 가슴 상자를 쓸 수 없음(호흡 구간의 ROI_LOST, 앱 전용)
    public const string AnalysisError = "ANALYSIS_ERROR";   // 계산하지 못함
    public const string OutOfRange = "OUT_OF_RANGE";        // 재는 범위(심박 40~180, 호흡 8~28) 밖
    public const string LowPeriodicity = "LOW_PERIODICITY"; // 규칙적인 리듬이 약함
    public const string Unstable = "UNSTABLE";              // 값이 구간(실시간은 최근 계산)마다 많이 다름

    public static readonly string[] Order = [NoFace, NoChest, AnalysisError, OutOfRange, LowPeriodicity, Unstable];

    /// <summary>둘 중 더 심각한 것(null은 문제 없음)</summary>
    public static string? Worse(string? a, string? b) =>
        a is null ? b : b is null ? a : Array.IndexOf(Order, a) <= Array.IndexOf(Order, b) ? a : b;

    /// <summary>
    /// 이번 계산 한 번의 문제 코드(stream.py _issue와 같은 순서: 계산 실패 → 범위 밖 → 리듬 약함 → 흔들림).
    /// stable이 null(아직 흔들림을 판단할 만큼 쌓이지 않음)이면 흔들림은 문제로 보지 않는다.
    /// </summary>
    public static string? Of(double? rate, string? reason, bool? stable, BandConfig band)
    {
        if (rate is not { } r || !double.IsFinite(r)) return AnalysisError;
        if (r < band.RateMin || r > band.RateMax) return OutOfRange;
        if (reason == HoldReason.LowPeriodicity) return LowPeriodicity;
        if (stable == false) return Unstable;
        return null;
    }
}

/// <summary>결과 안내 단계. Ok = 안내 없음, Caution = 값은 보여 주되 다음 측정 요령 안내, Hold = 그 값을 보여 주지 못함</summary>
public enum GuideLevel { Ok, Caution, Hold }

/// <summary>최종 결과의 20초 구간 하나(서버 응답 segments 또는 휴대폰 계산 결과)</summary>
public sealed record GuideSegment(string Status, double? Value, string? HoldReason);

/// <summary>심박 또는 호흡 한 가지의 안내</summary>
public sealed record SignalGuide(string Signal, GuideLevel Level, string? Issue);

/// <summary>
/// 결과 화면·기록 상세에 보여 줄 안내. Level이 Ok면 Title·Tip은 null(안내 카드를 숨긴다).
/// Signal은 문제가 난 쪽("HR" 또는 "RR"), Hr·Rr은 각각의 판단(화면에서 숫자 옆 표시 등에 쓸 수 있음).
/// </summary>
public sealed record MeasurementGuideResult(
    GuideLevel Level, string? Issue, string? Signal, string? Title, string? Tip, SignalGuide Hr, SignalGuide Rr);

/// <summary>
/// 측정 결과 "왜 이렇게 나왔는지" 안내 규칙(2026-11-23). 최종 결과의 구간(심박·호흡 각 20초 구간, 30초 측정이면 3개)만 보고 정하므로
/// 측정 직후 결과 화면과 나중에 여는 기록 상세(서버에 저장된 구간)가 같은 안내를 보여 준다.
///
/// 신호 하나의 판단
///   - 유효 구간이 하나도 없음 → Hold(값 없음). 이유 = 보류 구간 이유 중 가장 심각한 것
///   - 보류 구간이 유효 구간보다 많음(3개 중 2개 이상) → Caution. 이유 = 보류 구간 이유 중 가장 심각한 것
///     예) 2026-11-20 폴드7 분당 34회: 범위 밖 2 + 9.5 → "범위 밖" 안내(값은 보이지만 믿기 어렵다고 알림)
///   - 유효 구간끼리 차이가 큼(심박 10회/분, 호흡 4회/분 초과) → Caution "값이 구간마다 달랐어요"
///     예) 2026-11-20 S948N 분당 20회: 9.3 / 보류 / 22.8 → 흔들림 안내
///     1·3·5분 측정(2026-12-01, 구간 9~57개, 유효 값 4개 이상)은 전체 폭 대신 바로 옆 구간끼리 튄 횟수를 본다:
///     옆 구간과 심박 5·호흡 2(위 기준의 절반)보다 많이 다르면 "튐", 튄 곳이 3번 이상이고 비율이 25%를 넘으면 흔들림.
///     옆 구간은 5초 차이에 20초 중 15초가 겹쳐 몸이 실제로 변하면 조금씩만 달라지고, 측정이 흔들리면 크게 튄다.
///     예) 2026-12-01 S948N 5분: 심박이 78 → 90으로 서서히 오름(전체 폭 11, 실제 변화) + 튄 곳 4/55 → 안내 없음,
///         호흡은 9 → 16 → 8 → 22처럼 오감 20/51 → 흔들림 안내.
///     한 구간만 튀면 위·아래로 2번 세지므로 3번 이상일 때만 본다(2026-12-01 1분 실측: 보류 1개로 7쌍 중 2번 = 29%가 되어
///     호흡 9 전후에 14.7 하나만 튄 측정까지 흔들림으로 안내했음)
///   - 그 밖(보류 0~1개, 값이 비슷함) → Ok. 3개 중 1개 보류는 흔하고 결과도 맞았다(11-20 16:55 측정 15.6·18.6)
///     → 안내를 너무 자주 띄우면 믿음이 떨어지므로 알리지 않는다
/// 전체 판단: 두 신호 중 높은 단계, 같은 단계면 더 심각한 이유(<see cref="MeasurementIssue.Order"/>).
/// </summary>
public static class MeasurementGuide
{
    public const double HrUnstableSpread = 10.0;
    public const double RrUnstableSpread = 4.0;

    /// <summary>긴 측정: 옆 구간과 이 비율(× 위 기준)보다 많이 다르면 튐</summary>
    public const double LongJumpFraction = 0.5;

    /// <summary>긴 측정: 튄 비율이 이보다 크면 흔들림</summary>
    public const double LongJumpRatio = 0.25;

    /// <summary>긴 측정: 튄 곳이 이보다 적으면 비율과 상관없이 흔들림이 아님(한 구간만 튀면 2번)</summary>
    public const int LongJumpMinCount = 3;

    public static MeasurementGuideResult Evaluate(IReadOnlyList<GuideSegment>? hr, IReadOnlyList<GuideSegment>? rr)
    {
        var h = ForSignal("HR", hr ?? []);
        var r = ForSignal("RR", rr ?? []);
        var level = (GuideLevel)Math.Max((int)h.Level, (int)r.Level);
        if (level == GuideLevel.Ok) return new(level, null, null, null, null, h, r);

        // 같은 단계인 쪽 중 더 심각한 이유. 같으면 호흡(가슴 자세 문제가 더 흔함)을 먼저
        var pick = new[] { r, h }.Where(s => s.Level == level)
            .OrderBy(s => Array.IndexOf(MeasurementIssue.Order, s.Issue ?? MeasurementIssue.AnalysisError)).First();
        var issue = pick.Issue ?? MeasurementIssue.AnalysisError;
        var (title, tip) = Text(issue, pick.Signal, level);
        return new(level, issue, pick.Signal, title, tip, h, r);
    }

    internal static SignalGuide ForSignal(string signal, IReadOnlyList<GuideSegment> segments)
    {
        if (segments.Count == 0) return new(signal, GuideLevel.Ok, null);   // 구간 정보가 없으면(옛 기록 등) 안내하지 않음
        var valid = segments.Where(s => s.Status == SegmentStatus.Valid && s.Value is not null).Select(s => s.Value!.Value).ToList();
        var holds = segments.Where(s => !(s.Status == SegmentStatus.Valid && s.Value is not null)).ToList();
        string? worstHold = holds.Aggregate((string?)null, (w, s) => MeasurementIssue.Worse(w, IssueOf(s.HoldReason, signal)));

        if (valid.Count == 0) return new(signal, GuideLevel.Hold, worstHold ?? MeasurementIssue.AnalysisError);
        if (holds.Count > valid.Count) return new(signal, GuideLevel.Caution, worstHold ?? MeasurementIssue.AnalysisError);
        double limit = signal == "HR" ? HrUnstableSpread : RrUnstableSpread;
        if (IsUnstable(valid, limit)) return new(signal, GuideLevel.Caution, MeasurementIssue.Unstable);
        return new(signal, GuideLevel.Ok, null);
    }

    /// <summary>
    /// 유효 값(시간 순서)이 흔들렸는지. 3개 이하(30초 측정)는 최대 - 최소가 기준을 넘으면,
    /// 4개 이상(1분 이상 측정)은 옆 구간과 기준의 절반보다 많이 다른 곳이 3번 이상이고 25%를 넘으면 흔들림
    /// </summary>
    internal static bool IsUnstable(IReadOnlyList<double> values, double limit)
    {
        if (values.Count < 2) return false;
        if (values.Count <= 3) return values.Max() - values.Min() > limit;
        double ratio = JumpRatio(values, limit);
        int jumps = (int)Math.Round(ratio * (values.Count - 1));
        return jumps >= LongJumpMinCount && ratio > LongJumpRatio;
    }

    /// <summary>옆 구간과 limit × LongJumpFraction보다 많이 다른 쌍의 비율</summary>
    internal static double JumpRatio(IReadOnlyList<double> values, double limit)
    {
        int jumps = 0;
        for (int i = 1; i < values.Count; i++)
            if (Math.Abs(values[i] - values[i - 1]) > limit * LongJumpFraction) jumps++;
        return (double)jumps / (values.Count - 1);
    }

    /// <summary>구간 보류 이유(엔진 코드) → 문제 코드. ROI_LOST는 심박이면 얼굴, 호흡이면 가슴 상자</summary>
    internal static string IssueOf(string? holdReason, string signal) => holdReason switch
    {
        HoldReason.RoiLost or "NO_FACE" => signal == "HR" ? MeasurementIssue.NoFace : MeasurementIssue.NoChest,
        HoldReason.OutOfRange => MeasurementIssue.OutOfRange,
        HoldReason.LowPeriodicity => MeasurementIssue.LowPeriodicity,
        _ => MeasurementIssue.AnalysisError,
    };

    /// <summary>
    /// 안내 문구(2026-11-23). 제목은 무슨 일이 있었는지, 요령은 다음에 어떻게 하면 되는지.
    /// 진단처럼 들리는 말(위험·질환·정상 등)은 쓰지 않는다(테스트가 확인).
    /// </summary>
    public static (string Title, string Tip) Text(string issue, string signal, GuideLevel level)
    {
        string what = signal == "HR" ? "심박수" : "호흡수";
        string head = level == GuideLevel.Hold ? $"이번에는 {what}를 재지 못했어요" : $"{what}가 정확하지 않을 수 있어요";
        return issue switch
        {
            MeasurementIssue.NoFace => (head, "얼굴 전체가 원 안에 들어오게 하고, 얼굴에 빛이 고르게 비치는 곳에서 재 주세요."),
            MeasurementIssue.NoChest => (head, "휴대폰을 세워 고정하고, 상자 안에 어깨와 가슴만 들어오게 맞춰 주세요."),
            MeasurementIssue.OutOfRange => (head, signal == "HR"
                ? "심박수는 분당 40~180회 사이만 잴 수 있어요. 1분쯤 편히 앉아 쉰 뒤 다시 재 주세요."
                : "호흡수는 분당 8~28회 사이만 잴 수 있어요. 평소처럼 편하게 숨 쉬며 다시 재 주세요."),
            MeasurementIssue.LowPeriodicity => (head, signal == "HR"
                ? "측정하는 동안 말하거나 움직이지 말고, 밝은 곳에서 얼굴을 가리지 않게 해 주세요."
                : "측정하는 동안 말하거나 움직이지 말고, 평소처럼 일정하게 숨 쉬어 주세요."),
            MeasurementIssue.Unstable => (head, "측정하는 동안 값이 많이 달라졌어요. 휴대폰을 고정하고 몸을 편하게 기댄 채 다시 재 보세요."),
            _ => (head, "잠시 후 다시 측정해 주세요. 계속 같으면 앱을 다시 켜 주세요."),
        };
    }
}
