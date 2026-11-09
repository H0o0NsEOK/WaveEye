namespace WaveEye.Pages;

/// <summary>[피그마 6·7·8] 기록: 캘린더 + 날짜별 기록 / 선택일 기록 없음 / 전체 기록 없음.</summary>
public sealed class HistoryView : ContentView
{
    readonly MonthCalendar calendar = new();
    readonly ContentView trendLink = new();
    readonly VerticalStackLayout daySection = new() { Spacing = 0 };
    IReadOnlyList<MeasurementRecord> records = Array.Empty<MeasurementRecord>();

    public HistoryView()
    {
        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Padding = new Thickness(0, 12, 0, 0) };
        header.Add(Ui.Title("기록", 26), 0, 0);
        header.Add(trendLink, 1, 0);
        trendLink.Content = Ui.ArrowLink("추이 분석", () => _ = Nav.Push(new TrendPage()));

        calendar.DateSelected += d => RenderDay(d);
        var calCard = Ui.Card(calendar, C.Surface, C.Line, 24, new Thickness(16, 18, 16, 16));

        var stack = Ui.V(0, header, Ui.Gap(20), calCard, Ui.Gap(22), daySection, Ui.Gap(16));
        stack.Padding = new Thickness(Space.Side, 0);
        Content = new ScrollView { Content = stack };
    }

    public void Bind()
    {
        records = AppServices.MyRecords();
        trendLink.IsVisible = records.Count > 0;
        var selected = records.Count > 0 && !records.Any(r => r.MeasuredAt.Date == DateTime.Today) ? records[0].MeasuredAt.Date : DateTime.Today;
        calendar.Bind(records.Select(r => r.MeasuredAt.Date), selected, records.Count > 0);
        RenderDay(selected);
    }

    void RenderDay(DateTime day)
    {
        daySection.Children.Clear();
        if (records.Count == 0)
        {
            // [피그마 8] 전체 기록 없음
            daySection.Add(Ui.IconBadge("bookmark-plus", 72, 32, C.Teal, C.Mint, 36));
            ((View)daySection.Children[0]).HorizontalOptions = LayoutOptions.Center;
            daySection.Add(Ui.Gap(18));
            daySection.Add(Ui.Text("아직 저장한 기록이 없어요", 20, C.Ink, true, 1.3, TextAlignment.Center));
            daySection.Add(Ui.Gap(10));
            daySection.Add(Ui.Text("첫 측정을 마치고 결과를 저장하면\n날짜별 기록과 변화를 확인할 수 있어요.", 13, C.Body, false, 1.5, TextAlignment.Center));
            daySection.Add(Ui.Gap(24));
            daySection.Add(new ActionButton("측정 시작하기", true, "camera").OnClick(() => _ = MeasureFlow.StartAsync()));
            daySection.Add(Ui.Gap(12));
            daySection.Add(Ui.Caption("나의 리듬을 차근차근 쌓아 보세요.", TextAlignment.Center));
            return;
        }

        var dayRecords = records.Where(r => r.MeasuredAt.Date == day.Date).OrderBy(r => r.MeasuredAt).ToList();
        var title = new Grid { ColumnDefinitions = { new(GridLength.Star) } };
        title.Add(Ui.Text($"{day.Month}월 {day.Day}일 {Widgets.Weekday(day)} · {dayRecords.Count}회", 16, C.Ink, true), 0, 0);
        daySection.Add(title);
        daySection.Add(Ui.Gap(14));

        if (dayRecords.Count == 0)
        {
            // [피그마 7] 선택일 기록 없음
            var nearest = records.OrderBy(r => Math.Abs((r.MeasuredAt.Date - day.Date).TotalDays)).First().MeasuredAt.Date;
            var icon = Icons.Get("calendar", 30, C.Body);
            daySection.Add(icon);
            daySection.Add(Ui.Gap(12));
            daySection.Add(Ui.Text("이 날짜에는 기록이 없어요", 18, C.Ink, true, 1.3, TextAlignment.Center));
            daySection.Add(Ui.Gap(8));
            daySection.Add(Ui.Text("기록이 있는 다른 날짜를 선택하거나\n지금 나의 리듬을 측정해 보세요.", 13, C.Body, false, 1.5, TextAlignment.Center));
            var link = Ui.ArrowLink($"{nearest.Month}월 {nearest.Day}일 기록 보기", () => { calendar.Bind(records.Select(r => r.MeasuredAt.Date), nearest, true); RenderDay(nearest); });
            link.HorizontalOptions = LayoutOptions.Center;
            daySection.Add(Ui.Gap(6));
            daySection.Add(link);
            daySection.Add(Ui.Gap(14));
            daySection.Add(new ActionButton("측정 시작하기", true, "camera").OnClick(() => _ = MeasureFlow.StartAsync()));
            return;
        }

        // [피그마 6] 날짜별 기록 목록
        foreach (var r in dayRecords)
        {
            var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8 };
            var left = Ui.V(6,
                Ui.Text($"{r.MeasuredAt:HH:mm}", 16, C.Ink, true),
                Ui.Text($"심박수 {Value(r.HrBpm)} BPM     호흡수 {Value(r.RrPerMin)} 회/분", 13, C.Ink));
            row.Add(left, 0, 0);
            var quality = Ui.Text(r.QualityGood ? "품질 양호" : "일부 판단 보류", 11, r.QualityGood ? C.Teal : C.Amber, true);
            quality.VerticalOptions = LayoutOptions.Start;
            row.Add(quality, 1, 0);
            row.Add(Icons.Get("chevron-right", 20, C.Body), 2, 0);
            var card = Ui.Card(row, C.Surface, C.Line, 20, new Thickness(18, 18, 14, 18));
            Ui.OnTap(card, () => _ = Nav.Push(new RecordDetailPage(r)));
            daySection.Add(card);
            daySection.Add(Ui.Gap(10));
        }
        var report = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 12, Padding = new Thickness(0, 14) };
        report.Add(Icons.Get("report", 24, C.Teal), 0, 0);
        var rl = Ui.Text("기간별 건강 리포트 만들기", 14, C.Teal, true);
        rl.VerticalOptions = LayoutOptions.Center;
        report.Add(rl, 1, 0);
        report.Add(Icons.Get("chevron-right", 20, C.Teal), 2, 0);
        Ui.OnTap(report, () => _ = Nav.Push(new ReportPage()));
        daySection.Add(report);
    }

    static string Value(double? v) => v.HasValue ? v.Value.ToString("0") : "-";
}
