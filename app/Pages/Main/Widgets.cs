namespace WaveEye.Pages;

/// <summary>여러 화면에서 같은 모양으로 쓰이는 피그마 카드.</summary>
public static class Widgets
{
    public static string DateShort(DateTime d) => $"{d:MM.dd} · {Ampm(d)}";
    public static string Ampm(DateTime d) => $"{(d.Hour < 12 ? "오전" : "오후")} {(d.Hour % 12 == 0 ? 12 : d.Hour % 12)}:{d:mm}";
    public static string DateLong(DateTime d) => $"{d:yyyy.MM.dd} {Ampm(d)}";
    public static string Weekday(DateTime d) => "일월화수목금토"[(int)d.DayOfWeek] + "요일";

    /// <summary>
    /// 심박수/호흡수 카드(홈·결과·저장 완료·상세 공통).
    /// value가 null이면 판단 보류, record가 null이면 '아직 기록이 없어요' 빈 상태.
    /// </summary>
    public static Border Metric(bool heart, MeasurementRecord? record, bool showSuffix, string unitText, string okStatus, string? metaText = null, bool showStability = false)
    {
        string label = heart ? "심박수" : "호흡수";
        // 큰 글씨 모드는 카드 폭이 좁아 " · HR"이 잘리므로 뺀다(2026-11-26)
        if (showSuffix && !LargeText.On) label += heart ? " · HR" : " · RR";
        var header = Ui.H(8, Icons.Get(heart ? "heart" : "wind", 24, heart ? C.Teal : C.RrBlue), Ui.Text(label, 15, C.Ink, true));

        var stack = Ui.V(0, header, Ui.Gap(18));
        if (record is null)
        {
            stack.Add(Ui.Text("아직 기록이 없어요", 17, C.Ink, true, 1.2));
            stack.Add(Ui.Gap(26));
            stack.Add(Ui.Text("첫 측정 후 확인할 수 있어요", 11, C.Body));
            stack.Add(Ui.Gap(8));
            stack.Add(Ui.StatusDot("측정 대기", C.Hint));
        }
        else
        {
            double? value = heart ? record.HrBpm : record.RrPerMin;
            if (value.HasValue)
            {
                var number = Ui.Text(value.Value.ToString("0"), 44, C.Ink, true, 1.0);
                var unit = Ui.Text(unitText, 13, C.Body, false, 1.0);
                unit.VerticalOptions = LayoutOptions.End;
                unit.Margin = new Thickness(0, 0, 0, 8);
                stack.Add(Ui.H(8, number, unit));
            }
            else
            {
                stack.Add(Ui.Text("판단 보류", 22, C.Amber, true, 1.2));
            }
            stack.Add(Ui.Gap(16));
            stack.Add(Ui.Text(metaText ?? DateShort(record.MeasuredAt), 11, C.Body));
            stack.Add(Ui.Gap(8));
            var (valid, total) = Counts(record, heart);
            if (showStability && value.HasValue && total > 0)
            {
                // 구간은 모두 유효해도 값끼리 많이 다르면(결과 안내 UNSTABLE) 안정도를 주황으로 그리고 한 줄 덧붙인다
                // ("높음"을 파란색으로 보여 주면 아래 안내 카드와 엇갈려 보였음, 2026-11-23)
                var sg = heart ? record.Guide?.Hr : record.Guide?.Rr;
                bool shaky = sg is { Issue: WaveEye.Analysis.MeasurementIssue.Unstable };
                stack.Add(StabilityView(valid, total, shaky));
                if (shaky) { stack.Add(Ui.Gap(4)); stack.Add(Ui.Text("구간마다 값이 달랐어요", 11, C.Amber, true)); }
            }
            else stack.Add(value.HasValue ? Ui.StatusDot(okStatus, C.Teal) : Ui.StatusDot("신호 부족", C.Amber));
        }
        // 큰 글씨 모드는 글자가 들어갈 폭을 늘리려고 좌우 여백을 조금 줄인다
        return Ui.Card(stack, C.Surface, C.Line, 24, LargeText.On ? new Thickness(14, 18, 10, 20) : new Thickness(18, 20, 14, 22));
    }

    public static Grid MetricPair(MeasurementRecord? record, bool showSuffix, string unitHr, string okStatus, string? meta = null, bool showStability = false)
        => Ui.Columns(12,
            Metric(true, record, showSuffix, unitHr, okStatus, meta, showStability),
            Metric(false, record, showSuffix, "회/분", okStatus, meta, showStability));

    // ───────── 측정 안정도 ─────────
    // 분석은 영상을 여러 구간(현재 30초 → 3개)으로 나눠 구간마다 유효/보류를 판정하고, 유효 구간만 평균을 낸다.
    // 같은 72 bpm이라도 "3개 중 3개 유효"와 "3개 중 1개 유효"는 믿을 수 있는 정도가 달라서 함께 보여 준다.
    // ⚠ 정확도가 아니다(DB 설계 규칙: 정확할 확률로 표현하지 않는다). 그래서 '신뢰도' 대신 '측정 안정도'라고 부른다.
    //   문구를 바꾸려면 StabilityTitle만 고치면 된다.

    public const string StabilityTitle = "측정 안정도";

    public enum Stability { Unknown, Low, Medium, High }

    public static (int valid, int total) Counts(MeasurementRecord r, bool heart)
        => heart ? (r.HrValidCount, r.HrTotalCount) : (r.RrValidCount, r.RrTotalCount);

    /// <summary>3개 중 3개 = 높음, 2개 = 보통, 1개 = 낮음 (구간 수가 바뀌어도: 전부 = 높음, 절반 이상 = 보통, 그 미만 = 낮음)</summary>
    public static Stability Level(int valid, int total)
        => total <= 0 || valid <= 0 ? Stability.Unknown
         : valid >= total ? Stability.High
         : valid * 2 >= total ? Stability.Medium
         : Stability.Low;

    static string Word(Stability s) => s switch { Stability.High => "높음", Stability.Medium => "보통", _ => "낮음" };

    /// <summary>●●○ 측정 안정도 보통 / 구간 3개 중 2개 유효. shaky = 구간 값이 서로 많이 달라 주황으로 그림</summary>
    public static View StabilityView(int valid, int total, bool shaky = false)
    {
        var level = Level(valid, total);
        var color = level == Stability.Low || shaky ? C.Amber : C.Teal;
        var dots = new HorizontalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center };
        for (int i = 0; i < Math.Min(total, 6); i++)
        {
            bool on = i < valid;
            dots.Add(new Microsoft.Maui.Controls.Shapes.Ellipse
            {
                WidthRequest = 7, HeightRequest = 7,
                Fill = on ? color : Colors.Transparent,
                Stroke = color, StrokeThickness = 1.2,
                VerticalOptions = LayoutOptions.Center,
            });
        }
        // 큰 글씨 모드: "측정 안정도 높음"이 두 줄로 나뉘어 "안정도 높음"으로 줄이고, 구간 개수 줄은 뺀다(2026-11-26)
        var title = Ui.Text($"{(LargeText.On ? "안정도" : StabilityTitle)} {Word(level)}", 11, color, true, 1.25);
        title.VerticalOptions = LayoutOptions.Center;
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 6 };
        row.Add(dots, 0, 0);
        row.Add(title, 1, 0);
        var view = LargeText.On ? Ui.V(0, row) : Ui.V(4, row, Ui.Text($"구간 {total}개 중 {valid}개 유효", 11, C.Body));
        SemanticProperties.SetDescription(view, $"{StabilityTitle} {Word(level)}, 구간 {total}개 중 {valid}개 유효");
        return view;
    }

    /// <summary>안정도가 낮은 값이 있으면 다시 측정을 권하는 주황 안내. 없으면 null.</summary>
    public static View? LowStabilityNote(MeasurementRecord r)
    {
        var low = new List<string>();
        if (r.HrBpm.HasValue && Level(r.HrValidCount, r.HrTotalCount) == Stability.Low) low.Add($"심박수는 구간 {r.HrTotalCount}개 중 {r.HrValidCount}개");
        if (r.RrPerMin.HasValue && Level(r.RrValidCount, r.RrTotalCount) == Stability.Low) low.Add($"호흡수는 구간 {r.RrTotalCount}개 중 {r.RrValidCount}개");
        if (low.Count == 0) return null;
        return Ui.AmberCard("refresh", "다시 측정해 보세요",
            $"{string.Join(", ", low)}만 유효해서 값이 흔들릴 수 있어요. 밝은 곳에서 정면을 보고, 몸을 움직이지 않은 채 다시 측정해 보세요.");
    }

    /// <summary>
    /// 결과 안내 카드(2026-11-23, MeasurementGuide): 값이 정확하지 않을 수 있거나(Caution) 한쪽을 재지 못했을 때(Hold)
    /// 무슨 일이 있었는지(제목)와 다음 측정 요령(본문)을 주황 카드로. 안내가 없으면(Ok) null.
    /// 안내를 아직 모르는 기록(Guide == null, 결과를 받기 전)은 예전처럼 안정도 낮음 안내(LowStabilityNote)를 쓴다.
    /// </summary>
    public static View? GuideNote(MeasurementRecord r)
    {
        if (r.Guide is { } g)
            return g.Level == WaveEye.Analysis.GuideLevel.Ok || g.Title is null || g.Tip is null
                ? null
                : Ui.AmberCard(g.Level == WaveEye.Analysis.GuideLevel.Hold ? "alert" : "info", g.Title, g.Tip);
        return LowStabilityNote(r);
    }

    // ───────── 나의 평소와 비교 + 일반 참고 범위 조언 (2026-11-24, RateContext) ─────────

    /// <summary>
    /// 이번 기록을 앞선 7일 기록과 비교한 결과. 앱이 이미 받아 둔 기록 목록(최근 1년, 최대 500건)으로 휴대폰에서 계산한다(서버 변경 없음).
    /// 결과 안내가 Ok가 아닌 신호(정확하지 않을 수 있음·보류)는 해석하지 않는다.
    /// </summary>
    public static WaveEye.Analysis.RateContextResult Context(MeasurementRecord r)
    {
        var history = AppServices.Records.All(AppServices.UserEmail)
            .Where(x => x.SessionId != r.SessionId)
            .Select(x => new WaveEye.Analysis.RateHistoryItem(x.MeasuredAt, x.HrBpm, x.RrPerMin));
        bool hrOk = r.Guide is null || r.Guide.Hr.Level == WaveEye.Analysis.GuideLevel.Ok;
        bool rrOk = r.Guide is null || r.Guide.Rr.Level == WaveEye.Analysis.GuideLevel.Ok;
        return WaveEye.Analysis.RateContext.Evaluate(r.MeasuredAt, r.HrBpm, hrOk, r.RrPerMin, rrOk, history);
    }

    /// <summary>
    /// "나의 평소와 비교" 카드(결과 화면·기록 상세). 신호마다 지금 값 · 평소 값(범위) · 비슷/높음/낮음,
    /// 그 아래 짧은 조언(참고 범위 밖이거나 평소보다 높을 때)과 상담 문구(참고 범위 밖일 때만). 해석할 값이 없으면 null.
    /// </summary>
    public static View? ContextCard(MeasurementRecord r)
    {
        var c = Context(r);
        if (!c.HasAnything) return null;

        var signals = new[] { (c.Hr, "심박", "bpm"), (c.Rr, "호흡", "회/분") }.Where(s => s.Item1.Value is not null).ToList();
        int count = signals.Max(s => s.Item1.HistoryCount);
        bool compared = signals.Any(s => s.Item1.Compare != WaveEye.Analysis.UsualCompare.NotEnough);

        var stack = Ui.V(12, Ui.H(8, Icons.Get("trend", 22, C.Teal), Ui.Text("나의 평소와 비교", 15, C.Ink, true)));
        stack.Add(Ui.Text(compared
            ? $"최근 {WaveEye.Analysis.RateContext.WindowDays}일 · {count}번 측정 기준"
            : $"최근 {WaveEye.Analysis.RateContext.WindowDays}일 기록이 {WaveEye.Analysis.RateContext.MinHistory}번 쌓이면 평소와 비교해 드려요 (지금 {count}번)", 12, C.Body));

        foreach (var (s, name, unit) in signals)
        {
            var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 10 };
            var left = Ui.V(2, Ui.Text($"{name} 지금 {s.Value} {unit}", 14, C.Ink, true));
            if (s.Usual is { } u) left.Add(Ui.Text($"평소 {u} ({s.UsualLow}~{s.UsualHigh})", 12, C.Body));
            row.Add(left, 0, 0);
            var badge = s.Compare switch
            {
                WaveEye.Analysis.UsualCompare.Similar => Ui.Badge("평소와 비슷해요", C.Teal, C.Mint),
                WaveEye.Analysis.UsualCompare.Higher => Ui.Badge("평소보다 높아요", C.Amber, C.AmberBg),
                WaveEye.Analysis.UsualCompare.Lower => Ui.Badge("평소보다 낮아요", C.RrBlue, C.InfoBg),
                _ => null,
            };
            if (badge is not null) { badge.VerticalOptions = LayoutOptions.Center; row.Add(badge, 1, 0); }
            stack.Add(row);
        }

        foreach (var (s, _, _) in signals)
            if (s.Comment is { } comment) stack.Add(Ui.Text(comment, 13, C.Ink, false, 1.5));
        if (c.SafetyNote is { } note) stack.Add(Ui.Caption(note));
        stack.Add(Ui.Caption($"참고 범위는 성인 안정 시 기준(심박 분당 {WaveEye.Analysis.RateContext.HrTypicalLow}~{WaveEye.Analysis.RateContext.HrTypicalHigh}회, 호흡 분당 {WaveEye.Analysis.RateContext.RrTypicalLow}~{WaveEye.Analysis.RateContext.RrTypicalHigh}회)이에요. 건강 상태를 판단하는 기준이 아니에요."));

        return Ui.Card(stack, C.Surface, C.Line, 24, new Thickness(18, 18));
    }

    // ───────── 측정 메모 바로 피드백 (2026-11-24, NoteFeedback) ─────────

    /// <summary>
    /// 결과 화면에서 태그·컨디션을 고를 때마다 부른다: 같은 메모를 고른 예전 측정(최근 30일)의 평균 한 줄씩.
    /// 앱이 받아 둔 기록 목록(태그·컨디션 포함)으로 휴대폰에서 계산한다. 평소 심박은 "나의 평소와 비교"와 같은 값(최근 7일).
    /// </summary>
    public static IReadOnlyList<WaveEye.Analysis.NoteFeedbackLine> NoteFeedback(MeasurementRecord r, IEnumerable<string>? tags, int? condition)
    {
        var history = AppServices.Records.All(AppServices.UserEmail)
            .Where(x => x.SessionId != r.SessionId)
            .Select(x => new WaveEye.Analysis.NoteHistoryItem(x.MeasuredAt, x.HrBpm, x.RrPerMin, x.Tags, x.Condition));
        return WaveEye.Analysis.NoteFeedback.Evaluate(r.MeasuredAt, tags, condition, history, Context(r).Hr.Usual);
    }

    /// <summary>바로 피드백 표시(작은 글자 줄 목록). 고른 것이 없으면 null. 화면 배치는 결과 화면 담당이 정한다.</summary>
    public static View? NoteFeedbackView(MeasurementRecord r, IEnumerable<string>? tags, int? condition)
    {
        var lines = NoteFeedback(r, tags, condition);
        if (lines.Count == 0) return null;
        var stack = new VerticalStackLayout { Spacing = 6 };
        foreach (var line in lines)
            stack.Add(Ui.Text(line.Text, 12, line.Ready ? C.Ink : C.Body, false, 1.45));
        return stack;
    }

    /// <summary>측정 안정도가 무엇인지 알려 주는 한 줄(정확도로 오해하지 않도록).</summary>
    public static Label StabilityCaption()
        => Ui.Caption($"{StabilityTitle}는 분석 구간 중 신호가 안정적이었던 구간의 수예요. 실제 값과 얼마나 가까운지(정확도)를 뜻하지는 않아요.");

    /// <summary>아이콘 + 제목 + 설명 + 화살표 행(마이페이지 메뉴).</summary>
    public static View MenuRow(string icon, string title, string? subtitle, Action onTap)
    {
        var text = Ui.V(4, Ui.Text(title, 16, C.Ink, true));
        if (subtitle != null) text.Add(Ui.Text(subtitle, 12, C.Body));
        text.VerticalOptions = LayoutOptions.Center;
        var row = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 16,
            Padding = new Thickness(0, 14),
            BackgroundColor = Colors.Transparent,
        };
        row.Add(Icons.Get(icon, 26, C.Teal), 0, 0);
        row.Add(text, 1, 0);
        row.Add(Icons.Get("chevron-right", 22, C.Body), 2, 0);
        Ui.OnTap(row, onTap);
        return row;
    }
}
