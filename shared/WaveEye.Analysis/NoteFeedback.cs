namespace WaveEye.Analysis;

/// <summary>예전 측정 1건 + 그때 고른 측정 메모(값이 없는 신호는 null)</summary>
public sealed record NoteHistoryItem(DateTime MeasuredAt, double? Hr, double? Rr, IReadOnlyList<string> Tags, int? Condition);

/// <summary>
/// 고른 태그(또는 컨디션 묶음) 하나의 바로 피드백.
/// Ready = 같은 메모를 고른 예전 측정이 3번 이상이라 평균을 보여 줌, 아니면 "기록이 쌓이면" 안내.
/// </summary>
public sealed record NoteFeedbackLine(
    string Key,          // 태그 코드 또는 CONDITION_LOW / CONDITION_MID / CONDITION_HIGH
    string Label,        // "커피", "컨디션 좋음(4~5)"
    int Count,           // 같은 메모를 고른 예전 측정 수(최근 30일, 값이 나온 것)
    int? HrAvg, int? RrAvg,
    int? UsualHr,        // 비교용 나의 평소 심박(RateContext, 없으면 null)
    bool Ready,
    string Text);        // 화면에 그대로 보여 줄 한 줄

/// <summary>
/// 결과 화면 "바로 피드백"(2026-11-24): 태그나 컨디션을 고르면, 같은 것을 고른 예전 측정의 평균을 한 줄로 보여 준다.
///  - 기간: 이번 측정 앞 최근 30일(태그는 평소 비교의 7일보다 드물게 고르므로 길게 본다). 이번 측정은 빠진다.
///  - 평균: 같은 메모를 고른 측정 중 값이 나온 것이 3번 이상일 때만(심박·호흡 따로). 미만이면 "기록이 3번 쌓이면…".
///  - 컨디션은 세 묶음으로 본다: 나쁨(1~2) · 보통(3) · 좋음(4~5) (AI 해설 v8 제안과 같은 묶음).
///  - 같이 나타난 숫자만 말한다. "커피 때문에" 같은 원인·건강 판단은 하지 않는다(웰니스 원칙, RateContext와 같은 금지어 테스트).
/// AI 없이 휴대폰에서 계산하며, 앱이 이미 받아 둔 기록(태그·컨디션 포함)을 쓴다.
/// </summary>
public static class NoteFeedback
{
    public const int WindowDays = 30;
    public const int MinCount = 3;

    public static IReadOnlyList<NoteFeedbackLine> Evaluate(
        DateTime at, IEnumerable<string>? selectedTags, int? selectedCondition, IEnumerable<NoteHistoryItem> history, int? usualHr = null)
    {
        var from = at.AddDays(-WindowDays);
        var recent = history.Where(h => h.MeasuredAt >= from && h.MeasuredAt < at && (h.Hr is not null || h.Rr is not null)).ToList();
        var lines = new List<NoteFeedbackLine>();

        foreach (var code in MeasurementNote.Normalize(selectedTags))
            lines.Add(Line(code, MeasurementNote.TagLabel(code), recent.Where(h => h.Tags.Contains(code)).ToList(), usualHr));

        if (selectedCondition is { } c && c is >= MeasurementNote.ConditionMin and <= MeasurementNote.ConditionMax)
        {
            var (key, label) = Bucket(c);
            lines.Add(Line(key, label, recent.Where(h => h.Condition is { } hc && Bucket(hc).Key == key).ToList(), usualHr));
        }
        return lines;
    }

    /// <summary>컨디션 묶음: 1~2 나쁨, 3 보통, 4~5 좋음</summary>
    public static (string Key, string Label) Bucket(int condition) => condition switch
    {
        <= 2 => ("CONDITION_LOW", "컨디션 나쁨(1~2)"),
        3 => ("CONDITION_MID", "컨디션 보통"),
        _ => ("CONDITION_HIGH", "컨디션 좋음(4~5)"),
    };

    static NoteFeedbackLine Line(string key, string label, List<NoteHistoryItem> same, int? usualHr)
    {
        var hrs = same.Where(h => h.Hr is { } v && double.IsFinite(v)).Select(h => h.Hr!.Value).ToList();
        var rrs = same.Where(h => h.Rr is { } v && double.IsFinite(v)).Select(h => h.Rr!.Value).ToList();
        int? hr = hrs.Count >= MinCount ? Round(hrs.Average()) : null;
        int? rr = rrs.Count >= MinCount ? Round(rrs.Average()) : null;
        bool ready = hr is not null || rr is not null;

        string text;
        if (!ready)
        {
            text = $"{label} 기록이 {MinCount}번 쌓이면 비교해 드려요 (지금 {same.Count}번)";
        }
        else
        {
            var parts = new List<string>();
            if (hr is { } h) parts.Add(usualHr is { } u ? $"평균 심박 {h} (평소 {u})" : $"평균 심박 {h}");
            if (rr is { } r) parts.Add($"호흡 {r}");
            text = $"{label} 기록(최근 {WindowDays}일 {same.Count}번): {string.Join(" · ", parts)}";
        }
        return new NoteFeedbackLine(key, label, same.Count, hr, rr, ready ? usualHr : null, ready, text);
    }

    static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
}
