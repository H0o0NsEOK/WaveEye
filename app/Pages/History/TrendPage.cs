namespace WaveEye.Pages;

/// <summary>[피그마 9·20] 추이 분석(일간·주간·월간). 기록이 1건이면 비교 대신 요약을 보여 준다.</summary>
public sealed class TrendPage : WePage
{
    readonly Segmented segment = new("일간", "주간", "월간");
    readonly Label rangeLabel = Ui.Text("", 18, C.Ink, true, 1.2, TextAlignment.Center);
    readonly VerticalStackLayout body = new() { Spacing = 0 };
    DateTime anchor = DateTime.Today;
    int selected = -1;

    public TrendPage()
    {
        var prev = new ContentView { WidthRequest = 44, HeightRequest = 44, Content = Icons.Get("chevron-left", 24, C.Ink) };
        var next = new ContentView { WidthRequest = 44, HeightRequest = 44, Content = Icons.Get("chevron-right", 24, C.Ink) };
        Ui.OnTap(prev, () => Move(-1));
        Ui.OnTap(next, () => Move(1));
        var nav = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        rangeLabel.VerticalOptions = LayoutOptions.Center;
        nav.Add(prev, 0, 0); nav.Add(rangeLabel, 1, 0); nav.Add(next, 2, 0);

        segment.Changed += (_, _) => { selected = -1; Render(); };
        var content = Ui.V(0, Ui.Gap(4), segment, Ui.Gap(14), nav, Ui.Gap(16), body);
        var report = Ui.ArrowLink("건강 리포트", () => _ = Nav.Push(new ReportPage()), 15);
        Content = Ui.Screen(Ui.TopBar("추이 분석", () => _ = Nav.Pop(), report), content, null);

        var latest = AppServices.MyRecords().FirstOrDefault();
        if (latest != null) anchor = latest.MeasuredAt.Date;
        segment.Select(1, false);
        Render();
    }

    (DateTime from, DateTime to) Range() => segment.Index switch
    {
        0 => (anchor, anchor),
        1 => (anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7), anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7).AddDays(6)),
        _ => (new DateTime(anchor.Year, anchor.Month, 1), new DateTime(anchor.Year, anchor.Month, 1).AddMonths(1).AddDays(-1)),
    };

    void Move(int dir)
    {
        anchor = segment.Index switch { 0 => anchor.AddDays(dir), 1 => anchor.AddDays(7 * dir), _ => anchor.AddMonths(dir) };
        selected = -1;
        Render();
    }

    void Render()
    {
        var (from, to) = Range();
        rangeLabel.Text = segment.Index == 0 ? $"{from:yyyy.MM.dd}" : $"{from:yyyy.MM.dd} – {to:MM.dd}";
        var data = AppServices.MyRecords().Where(r => r.MeasuredAt.Date >= from && r.MeasuredAt.Date <= to).OrderBy(r => r.MeasuredAt).ToList();
        body.Children.Clear();

        int days = data.Select(r => r.MeasuredAt.Date).Distinct().Count();
        var summary = new Grid { ColumnDefinitions = { new(GridLength.Star) } };
        summary.Add(Ui.Text(data.Count <= 1 ? $"측정 {data.Count}회 · {(data.Count == 1 ? "단일 기록" : "기록 없음")}" : $"측정 {data.Count}회 · {days}일", 15, C.Ink, true), 0, 0);
        body.Add(summary);
        body.Add(Ui.Gap(12));

        if (data.Count == 0)
        {
            body.Add(EmptyCard("이 기간에는 기록이 없어요", "기간을 바꾸거나 새로 측정해 보세요."));
            body.Add(Ui.Gap(14));
            body.Add(new ActionButton("측정하기", true, "camera").OnClick(() => _ = MeasureFlow.StartAsync()));
            return;
        }

        if (data.Count == 1)
        {
            // [피그마 20] 비교할 기록이 부족한 경우
            var r = data[0];
            body.Add(Widgets.MetricPair(r, true, "BPM", "추정값 · 품질 양호", $"{r.MeasuredAt:MM.dd} · {r.MeasuredAt:HH:mm}"));
            body.Add(Ui.Gap(16));
            body.Add(EmptyCard("변화를 비교할 기록이\n부족해요", $"이 {(segment.Index == 0 ? "날짜" : "기간")}에는 측정 기록이 1회 있어요.\n기간을 넓히거나 측정 기록을 더 쌓아 보세요."));
            body.Add(Ui.Gap(12));
            if (segment.Index < 2)
                body.Add(new ActionButton(segment.Index == 0 ? "주간으로 넓혀 보기" : "월간으로 넓혀 보기", false).OnClick(() => { segment.Select(segment.Index + 1, false); Render(); }));
            body.Add(Ui.Gap(10));
            body.Add(new ActionButton("더 측정하기", true, "camera").OnClick(() => _ = MeasureFlow.StartAsync()));
            body.Add(Ui.Gap(12));
            body.Add(Ui.Caption("변화 그래프 대신 저장된 측정 요약만 표시했어요."));
            return;
        }

        if (selected < 0 || selected >= data.Count) selected = data.Count - 1;
        body.Add(Ui.H(6, new Microsoft.Maui.Controls.Shapes.Ellipse { WidthRequest = 6, HeightRequest = 6, Fill = C.Teal, VerticalOptions = LayoutOptions.Center },
                         Ui.Text("각 점 = 측정 1회 · 날짜/시각 순서", 12, C.Body)));
        body.Add(Ui.Gap(12));

        // 두 그래프 모두 data 전체를 같은 순서로 넘긴다(값이 없는 측정은 빈자리) → 점 번호 = data 번호.
        // 예전에는 값이 있는 측정만 넘겨서, 한쪽 값이 빠진 측정이 있으면 두 그래프·아래 카드가 서로 다른 측정을 가리켰다.
        var hrPoints = data.Select(r => (r.HrBpm, r.MeasuredAt.ToString("MM/dd"), r.MeasuredAt.ToString("HH:mm"))).ToList();
        var rrPoints = data.Select(r => (r.RrPerMin, r.MeasuredAt.ToString("MM/dd"), r.MeasuredAt.ToString("HH:mm"))).ToList();
        var hrChart = new TrendChart(C.HrLine, C.Teal);
        var rrChart = new TrendChart(C.RrLine, C.RrBlue);
        hrChart.SetPoints(hrPoints, selected);
        rrChart.SetPoints(rrPoints, selected);
        hrChart.PointTapped += i => { selected = i; Render(); };
        rrChart.PointTapped += i => { selected = i; Render(); };
        body.Add(ChartCard("heart", C.Teal, "심박수 · BPM", data.Where(r => r.HrBpm.HasValue).Select(r => r.HrBpm!.Value), hrChart));
        body.Add(Ui.Gap(14));
        body.Add(ChartCard("wind", C.RrBlue, "호흡수 · 회/분", data.Where(r => r.RrPerMin.HasValue).Select(r => r.RrPerMin!.Value), rrChart));
        body.Add(Ui.Gap(14));

        var sel = data[selected];
        var selRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8 };
        selRow.Add(Ui.V(4, Ui.Text($"{sel.MeasuredAt:MM/dd HH:mm}", 15, C.Ink, true),
                           Ui.Text($"심박수 {V(sel.HrBpm)} BPM · 호흡수 {V(sel.RrPerMin)} 회/분", 14, C.Ink)), 0, 0);
        var q = Ui.Text(sel.QualityGood ? "품질 양호" : "일부 판단 보류", 12, sel.QualityGood ? C.Teal : C.Amber, true);
        q.VerticalOptions = LayoutOptions.Start;
        selRow.Add(q, 1, 0);
        selRow.Add(Icons.Get("chevron-right", 22, C.Teal), 2, 0);
        var selCard = Ui.Card(selRow, C.Mint, Colors.Transparent, 18, new Thickness(20, 16));
        Ui.OnTap(selCard, () => _ = Nav.Push(new RecordDetailPage(sel)));
        body.Add(selCard);
        body.Add(Ui.Gap(12));
        body.Add(Ui.Caption("기록 없는 날은 표시하지 않아요. 각 점을 선택해 측정값과 기록 상세를 확인할 수 있어요."));
    }

    static string V(double? v) => v.HasValue ? v.Value.ToString("0") : "-";

    internal static View ChartCard(string icon, Color iconColor, string title, IEnumerable<double> values, TrendChart chart)
    {
        var list = values.ToList();
        var head = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        head.Add(Ui.H(8, Icons.Get(icon, 22, iconColor), Ui.Text(title, 15, C.Ink, true)), 0, 0);
        if (list.Count > 0)
        {
            var range = Ui.Text($"범위 {list.Min():0}–{list.Max():0}", 13, C.Body);
            range.VerticalOptions = LayoutOptions.Center;
            head.Add(range, 1, 0);
        }
        return Ui.Card(Ui.V(6, head, chart), C.Surface, C.Line, 24, new Thickness(16, 18, 16, 8));
    }

    static View EmptyCard(string title, string body)
        => Ui.Card(Ui.V(14,
                Ui.IconBadge("chart", 48, 24, C.Teal, C.Mint, 24),
                Ui.Text(title, 18, C.Ink, true, 1.35, TextAlignment.Center),
                Ui.Text(body, 13, C.Body, false, 1.5, TextAlignment.Center)),
            C.Surface, C.Line, 24, new Thickness(20, 26));
}
