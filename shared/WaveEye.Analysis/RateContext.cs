namespace WaveEye.Analysis;

/// <summary>나의 평소와 비교한 결과. NotEnough = 비교할 기록이 모자람(또는 이번 값을 믿기 어려워 비교하지 않음)</summary>
public enum UsualCompare { NotEnough, Similar, Higher, Lower }

/// <summary>일반적인 안정 시 참고 범위(심박 60~100, 호흡 12~20)와 비교한 결과</summary>
public enum TypicalCompare { Within, Above, Below }

/// <summary>예전 측정 1건(값이 나온 것만 의미 있음)</summary>
public sealed record RateHistoryItem(DateTime MeasuredAt, double? Hr, double? Rr);

/// <summary>
/// 심박 또는 호흡 한 가지의 비교 결과. 숫자는 모두 화면에 보이는 정수로 반올림한 값이다.
/// Value가 null이면(값이 없거나 믿기 어려움) Usual·Typical 판단을 하지 않는다.
/// </summary>
public sealed record SignalContext(
    string Signal,
    int? Value,
    int HistoryCount,              // 비교에 쓴 예전 기록 수(최근 7일, 값이 나온 것)
    int? Usual, int? UsualLow, int? UsualHigh,
    UsualCompare Compare,
    TypicalCompare? Typical,
    string? Comment);              // 참고 범위 밖이거나 평소보다 높을 때 짧은 조언(없으면 null)

/// <summary>결과 화면·기록 상세의 "나의 평소와 비교" 카드 내용</summary>
public sealed record RateContextResult(SignalContext Hr, SignalContext Rr, string? SafetyNote)
{
    /// <summary>카드를 보여 줄 게 있는지(값이 하나도 없으면 카드를 숨긴다)</summary>
    public bool HasAnything => Hr.Value is not null || Rr.Value is not null;
}

/// <summary>
/// 측정 결과 뒤에 붙이는 "의미" (2026-11-24, 사용자 요청: 측정 후에 할 수 있는 게 없음).
///  ① 나의 평소와 비교: 최근 7일 기록의 가운데 값(중앙값)과 가운데 절반 범위(25~75%). 기록이 3번 미만이면 비교하지 않는다(2026-11-24 사용자 결정, 처음 14일·5번).
///  ② 일반 참고 범위와 비교: 성인 안정 시 심박 분당 60~100회, 호흡 분당 12~20회. 밖이면 흔한 이유와 할 수 있는 일을 짧게.
/// 웰니스 앱이라 상태(스트레스·질환)를 판단하지 않는다: 숫자가 "어디쯤인지"만 말하고, "정상·비정상·위험" 같은 말은 쓰지 않는다.
/// 이번 값이 결과 안내(MeasurementGuide)에서 Ok가 아니면(정확하지 않을 수 있음·보류) 비교하지 않는다(믿기 어려운 값을 해석하면 오해를 산다).
/// </summary>
public static class RateContext
{
    public const int WindowDays = 7;
    public const int MinHistory = 3;

    /// <summary>성인 안정 시 참고 범위(분당). 앱이 재는 범위(심박 40~180, 호흡 8~28)보다 좁다.</summary>
    public const int HrTypicalLow = 60, HrTypicalHigh = 100;
    public const int RrTypicalLow = 12, RrTypicalHigh = 20;

    /// <summary>평소 범위가 너무 좁으면(기록이 고르면) 조금만 달라도 "높아요"가 되므로 가운데 값 ± 이만큼은 늘 평소로 본다</summary>
    public const int HrMinHalfWidth = 3, RrMinHalfWidth = 1;

    public const string SafetyText = "어지러움이나 가슴 답답함 같은 불편함이 있거나 여러 번 계속 이렇게 나오면 의료진과 상담해 보세요.";

    /// <param name="at">이번 측정 시각. 이보다 앞선 7일 기록만 쓴다(이번 측정 자신은 빠진다)</param>
    /// <param name="hrReliable">결과 안내에서 심박이 Ok인지(안내를 모르면 true)</param>
    public static RateContextResult Evaluate(
        DateTime at, double? hr, bool hrReliable, double? rr, bool rrReliable, IEnumerable<RateHistoryItem> history)
    {
        var from = at.AddDays(-WindowDays);
        var recent = history.Where(h => h.MeasuredAt >= from && h.MeasuredAt < at).ToList();

        var h = ForSignal("HR", hrReliable ? hr : null, recent.Select(x => x.Hr), HrMinHalfWidth, HrTypicalLow, HrTypicalHigh);
        var r = ForSignal("RR", rrReliable ? rr : null, recent.Select(x => x.Rr), RrMinHalfWidth, RrTypicalLow, RrTypicalHigh);
        bool outside = h.Typical is TypicalCompare.Above or TypicalCompare.Below || r.Typical is TypicalCompare.Above or TypicalCompare.Below;
        return new RateContextResult(h, r, outside ? SafetyText : null);
    }

    static SignalContext ForSignal(string signal, double? value, IEnumerable<double?> past, int minHalf, int typLow, int typHigh)
    {
        var values = past.Where(v => v is { } x && double.IsFinite(x)).Select(v => v!.Value).OrderBy(v => v).ToList();
        if (value is not { } raw || !double.IsFinite(raw))
            return new SignalContext(signal, null, values.Count, null, null, null, UsualCompare.NotEnough, null, null);

        int v = Round(raw);
        var typical = v > typHigh ? TypicalCompare.Above : v < typLow ? TypicalCompare.Below : TypicalCompare.Within;

        int? usual = null, low = null, high = null;
        var compare = UsualCompare.NotEnough;
        if (values.Count >= MinHistory)
        {
            double med = Quantile(values, 0.5);
            usual = Round(med);
            low = Math.Min(Round(Quantile(values, 0.25)), usual.Value - minHalf);
            high = Math.Max(Round(Quantile(values, 0.75)), usual.Value + minHalf);
            compare = v > high ? UsualCompare.Higher : v < low ? UsualCompare.Lower : UsualCompare.Similar;
        }

        return new SignalContext(signal, v, values.Count, usual, low, high, compare, typical, Comment(signal, typical, compare));
    }

    /// <summary>
    /// 짧은 조언. 참고 범위 밖이면 그 설명이 먼저(흔한 이유 + 할 수 있는 일), 범위 안인데 평소보다 높으면 흔한 이유 한 줄.
    /// 평소와 비슷하거나 낮은 것은 따로 말하지 않는다(굳이 해석할 일이 아님).
    /// </summary>
    static string? Comment(string signal, TypicalCompare typical, UsualCompare compare)
    {
        bool heart = signal == "HR";
        return (heart, typical, compare) switch
        {
            (true, TypicalCompare.Above, _) =>
                "일반적인 안정 시 심박(분당 60~100회)보다 높게 나왔어요. 방금 움직였거나 커피를 마셨거나 긴장하면 높아질 수 있어요. 5분쯤 편히 앉아 쉰 뒤 다시 재 보세요.",
            (true, TypicalCompare.Below, _) =>
                "일반적인 안정 시 심박(분당 60~100회)보다 낮게 나왔어요. 운동을 꾸준히 하는 사람은 낮게 나올 수 있어요.",
            (false, TypicalCompare.Above, _) =>
                "일반적인 안정 시 호흡(분당 12~20회)보다 빠르게 나왔어요. 말하거나 움직이면 빨라질 수 있어요. 편히 앉아 평소처럼 숨 쉬며 다시 재 보세요.",
            (false, TypicalCompare.Below, _) =>
                "일반적인 안정 시 호흡(분당 12~20회)보다 느리게 나왔어요. 아주 편하게 쉬고 있을 때 느려질 수 있어요.",
            (true, _, UsualCompare.Higher) =>
                "평소보다 심박이 높아요. 방금 움직였거나 커피를 마셨거나 긴장하면 그럴 수 있어요. 몇 분 쉬고 다시 재 보세요.",
            (false, _, UsualCompare.Higher) =>
                "평소보다 호흡이 빨라요. 말하거나 움직인 뒤라면 그럴 수 있어요. 편히 숨 쉬며 다시 재 보세요.",
            _ => null,
        };
    }

    /// <summary>화면 표시와 같은 반올림(정수, .5는 위로)</summary>
    static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary>정렬된 값의 분위수(선형 보간, 엑셀 PERCENTILE.INC·numpy 기본과 같은 방식)</summary>
    internal static double Quantile(IReadOnlyList<double> sorted, double q)
    {
        if (sorted.Count == 1) return sorted[0];
        double pos = q * (sorted.Count - 1);
        int i = (int)Math.Floor(pos);
        if (i >= sorted.Count - 1) return sorted[^1];
        return sorted[i] + (pos - i) * (sorted[i + 1] - sorted[i]);
    }
}
