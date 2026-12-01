namespace WaveEye.Pages;

/// <summary>
/// [피그마 6·7·8] 기록: 캘린더 + 날짜별 기록 / 선택일 기록 없음 / 전체 기록 없음.
/// "기간 별 AI리포트 보기"(2026-11-20): 새 화면이 아니라 같은 달력에서 날짜를 하루씩 골라 AI 해설을 본다.
///   고르는 동안 달력 카드만 밝고 나머지는 어둡다. 카드 안 위에 제목·[이번 달 전체 선택], 아래에 상태 줄·[AI 리포트 보기]·해설.
///   끝내기: 휴대폰 뒤로 가기, 어두운 곳 누르기, 다른 탭으로 이동.
/// </summary>
public sealed class HistoryView : ContentView
{
    readonly MonthCalendar calendar = new();
    readonly ContentView trendLink = new();
    readonly VerticalStackLayout daySection = new() { Spacing = 0 };
    readonly VerticalStackLayout pendingSection = new() { Spacing = 10 };   // 분석 중·실패 카드
    readonly ContentView aiEntry = new();   // 평소: 달력 아래 "기간 별 AI리포트 보기 >"

    // 날짜 고르기 중에만 보이는 달력 카드 안 위·아래
    readonly Grid pickTop = new() { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8, IsVisible = false };
    readonly VerticalStackLayout pickBottom = new() { Spacing = 0, IsVisible = false };
    readonly Label pickStatus = Ui.Text("", 12, C.Body, false, 1.35);
    readonly ActionButton pickShow = new("AI 리포트 보기", true, null, 40);
    readonly ContentView aiHost = new();
    readonly Border monthChip;
    readonly Label monthChipLabel = Ui.Text("이번 달 전체 선택", 13, C.Teal, true);

    // 고르는 동안 어둡게 덮는 것들(제목 줄 영역, 달력 카드 뒤 양옆 여백, 아래 기록 영역)
    readonly List<BoxView> dims = new();
    readonly Grid bottomWrap;
    readonly BoxView headGap = Ui.Gap(20);

    IReadOnlyList<MeasurementRecord> records = Array.Empty<MeasurementRecord>();
    DateTime? shownDay;

    public HistoryView()
    {
        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Padding = new Thickness(0, 12, 0, 0) };
        header.Add(Ui.Title("기록", 26), 0, 0);
        header.Add(trendLink, 1, 0);
        trendLink.Content = Ui.ArrowLink("추이 분석", () => _ = Nav.Push(new TrendPage()));

        calendar.DateSelected += d => RenderDay(d);
        calendar.TodayRequested += GoToday;   // 달력 아래 [오늘로 돌아가기]
        calendar.PickedChanged += UpdatePick;

        // 달력 카드 안 위: 제목 + [이번 달 전체 선택](다시 누르면 해제)
        var pickTitle = Ui.Text("AI 리포트 기간 선택", 15, C.Ink, true);
        pickTitle.VerticalOptions = LayoutOptions.Center;
        monthChip = new Border
        {
            Content = monthChipLabel, BackgroundColor = C.Mint, Stroke = C.Line, StrokeThickness = 1, Padding = new Thickness(12, 7),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 }, VerticalOptions = LayoutOptions.Center,
        };
        Ui.OnTap(monthChip, ToggleThisMonth);
        pickTop.Add(pickTitle, 0, 0);
        pickTop.Add(monthChip, 1, 0);
        pickTop.Margin = new Thickness(0, 0, 0, 6);

        // 달력 카드 안 아래: 상태 줄 + [AI 리포트 보기](처음부터 자리를 잡고 3일부터 켜짐) + 해설
        // 안내 문구는 카드 폭 전체에(문장마다 한 줄), [AI 리포트 보기]는 그 아래 한 줄 전체로.
        // 예전에는 버튼을 오른쪽에 두어 문구 칸이 좁아 "…볼 수 / 있어요"처럼 끊겼다(일반·큰 글씨 모두, 2026-11-26)
        pickShow.OnClick(ShowAi);
        var actionRow = Ui.V(10, pickStatus, pickShow);
        pickBottom.Add(Ui.Gap(8));
        pickBottom.Add(Ui.Divider());
        pickBottom.Add(Ui.Gap(10));
        pickBottom.Add(actionRow);
        pickBottom.Add(aiHost);

        var calCard = Ui.Card(Ui.V(0, pickTop, calendar, pickBottom), C.Surface, C.Line, 24, new Thickness(16, 18, 16, 16));
        // 카드 안의 빈 곳(요일 줄, 칸 사이, 누를 수 없던 날짜 등)을 눌러도 뒤의 어두운 막으로 전달되어
        // 날짜 고르기가 닫혀 버리지 않게, 카드가 누르기를 받아서 끝낸다(2026-12-01). 닫기는 카드 바깥 어두운 곳만
        calCard.GestureRecognizers.Add(new TapGestureRecognizer());

        // 달력 줄: 고르는 동안 카드 뒤(양옆 여백 포함)를 어둡게 → 달력 카드만 떠 보인다
        var calRow = new Grid();
        calRow.Add(NewDim());
        calRow.Add(Side(calCard));

        bottomWrap = Dimmable(Ui.V(0, Ui.Gap(14), aiEntry, Ui.Gap(8), daySection, Ui.Gap(16)));
        // 제목과 달력 사이 간격: 평소 20, 날짜 고르기 중 10(AI 해설이 화면에 더 보이게)
        var stack = Ui.V(0, Dimmable(Ui.V(0, header, headGap, pendingSection)), calRow, bottomWrap);
        Content = new ScrollView { Content = stack };
    }

    static View Side(View v) => new ContentView { Content = v, Padding = new Thickness(Space.Side, 0) };

    BoxView NewDim()
    {
        var dim = new BoxView { Color = Colors.Black.WithAlpha(0.4f), IsVisible = false };
        Ui.OnTap(dim, ExitPickMode);   // 어두운 곳을 누르면 원래 기록 탭
        dims.Add(dim);
        return dim;
    }

    /// <summary>고르는 동안 어둡게 덮을 부분. 여백은 안쪽에 두어 양옆까지 덮는다</summary>
    Grid Dimmable(View content)
    {
        var g = new Grid();
        g.Add(Side(content));
        g.Add(NewDim());
        return g;
    }

    /// <param name="keepDay">true면 보고 있던 날짜를 유지한다(분석 중 자동 새로 고침 때 화면이 다른 날짜로 튀지 않게).</param>
    public void Bind(bool keepDay = false)
    {
        records = AppServices.MyRecords();
        trendLink.IsVisible = records.Count > 0;
        var selected = records.Count > 0 && !records.Any(r => r.MeasuredAt.Date == DateTime.Today) ? records[0].MeasuredAt.Date : DateTime.Today;
        if (keepDay && shownDay is { } d) selected = d;
        calendar.Bind(records.Select(r => r.MeasuredAt.Date), selected, records.Count > 0);
        RenderPending();
        RenderDay(selected);
        RenderAiEntry();
        if (calendar.PickMode) UpdatePick();
    }

    // ── 기간 별 AI리포트 ─────────────

    /// <summary>평소 달력 아래 한 줄: "기간 별 AI리포트 보기 >"(서버 연동이고 기록이 있을 때만)</summary>
    void RenderAiEntry()
    {
        if (!AppConfig.UseServer || records.Count == 0) { aiEntry.Content = null; return; }
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 12, Padding = new Thickness(4, 6) };
        row.Add(Icons.Get("info", 22, C.RrBlue), 0, 0);
        var label = Ui.Text("기간 별 AI리포트 보기", 15, C.RrBlue, true);
        label.VerticalOptions = LayoutOptions.Center;
        row.Add(label, 1, 0);
        row.Add(Icons.Get("chevron-right", 20, C.RrBlue), 2, 0);
        var card = Ui.Card(row, C.InfoBg, Colors.Transparent, 18, new Thickness(14, 12));
        Ui.OnTap(card, EnterPickMode);
        aiEntry.Content = card;
    }

    public bool InPickMode => calendar.PickMode;

    void EnterPickMode()
    {
        calendar.PickMode = true;
        pickTop.IsVisible = pickBottom.IsVisible = true;
        headGap.HeightRequest = 10;
        foreach (var d in dims) d.IsVisible = true;
        bottomWrap.MinimumHeightRequest = 700;   // 기록이 짧아도 화면 아래까지 어둡게
        UpdatePick();
    }

    /// <summary>원래 기록 탭으로(뒤로 가기, 어두운 곳 누르기, 다른 탭으로 이동할 때)</summary>
    public void ExitPickMode()
    {
        if (!calendar.PickMode) return;
        calendar.PickMode = false;
        pickTop.IsVisible = pickBottom.IsVisible = false;
        headGap.HeightRequest = 20;
        foreach (var d in dims) d.IsVisible = false;
        bottomWrap.MinimumHeightRequest = -1;
        aiHost.Content = null;
        // 기간 고르기에서 다른 달로 넘겨 보다 닫으면 그 달에 머물지 않고 오늘로 돌아온다(2026-11-26).
        // (기록 상세를 보고 돌아올 때 고른 날짜를 유지하는 것은 MainTabsPage keepDay 그대로)
        GoToday();
    }

    /// <summary>달력을 오늘 날짜(이번 달)로 되돌리고 오늘 기록을 보여 준다</summary>
    void GoToday()
    {
        var today = DateTime.Today;
        calendar.Bind(records.Select(r => r.MeasuredAt.Date), today, records.Count > 0);
        RenderDay(today);
    }

    /// <summary>이번 달 1일 ~ 이번 달에 기록이 있는 마지막 날의 모든 날짜. 기록이 없으면 빈 목록</summary>
    List<DateTime> ThisMonthDays()
    {
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var last = records.Where(r => r.MeasuredAt.Date >= first && r.MeasuredAt.Date <= DateTime.Today).Select(r => r.MeasuredAt.Date).DefaultIfEmpty().Max();
        return last == default ? new() : Enumerable.Range(0, (last - first).Days + 1).Select(i => first.AddDays(i)).ToList();
    }

    bool IsThisMonthPicked(List<DateTime> month) => month.Count > 0 && calendar.Picked.Count == month.Count && month.All(calendar.Picked.Contains);

    void ToggleThisMonth()
    {
        var month = ThisMonthDays();
        if (month.Count == 0)
        {
            if (MainTabsPage.Instance is { } page) _ = Dialog.AlertAsync(page, "이번 달 기록이 없어요", "기록이 있는 다른 달에서 날짜를 골라 주세요.");
            return;
        }
        if (IsThisMonthPicked(month)) calendar.ClearPicked();
        else calendar.SetPicked(month);
    }

    /// <summary>고른 날짜가 바뀔 때: 상태 줄·버튼·[이번 달 전체 선택] 색을 맞추고, 보이던 해설은 지운다(다른 날짜의 해설이므로)</summary>
    void UpdatePick()
    {
        int need = MonthCalendar.PickReadyCount;
        // 안내 글씨는 고르는 동안 바꾸지 않는다(사용자 결정 2026-11-20). 몇 개 골랐는지는 달력 색(1~2개 연한 색, 3개부터 파란색)과 버튼으로 보인다
        pickStatus.Text = $"날짜를 눌러 골라 주세요.\n{need}일부터 리포트를 볼 수 있어요.";   // 문장마다 한 줄씩(일반·큰 글씨 같음, 2026-11-26)
        pickShow.Enabled = calendar.Picked.Count >= need;
        aiHost.Content = null;

        bool on = IsThisMonthPicked(ThisMonthDays());
        monthChip.BackgroundColor = on ? C.Teal : C.Mint;
        monthChip.Stroke = on ? C.Teal : C.Line;
        monthChipLabel.TextColor = on ? Colors.White : C.Teal;
    }

    void ShowAi()
    {
        if (calendar.Picked.Count < MonthCalendar.PickReadyCount) return;
        var card = new AiSummaryCard(() => MainTabsPage.Instance, calendar.Picked.ToList(), IsThisMonthPicked(ThisMonthDays()));
        aiHost.Content = Ui.V(0, Ui.Gap(10), card);
        _ = card.LoadAsync();
    }

    /// <summary>아직 결과가 없는 측정을 캘린더 위에 카드로 보여 준다. 분석이 끝나면 카드가 사라지고 기록 목록에 나타난다.</summary>
    void RenderPending()
    {
        pendingSection.Children.Clear();
        var items = AppServices.Records.Pending;
        foreach (var p in items)
            pendingSection.Add(p.Failed ? FailedCard(p) : AnalyzingCard(p));
        if (items.Count > 0) pendingSection.Add(Ui.Gap(12));
    }

    static View AnalyzingCard(PendingMeasurement p)
    {
        var spinner = new ActivityIndicator { IsRunning = true, Color = C.Teal, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
        var text = Ui.V(4,
            Ui.Text($"{When(p.MeasuredAt)} 측정 · {(p.Waiting ? "분석 대기 중" : "분석 중")}", 15, C.Ink, true),
            Ui.Body(p.Waiting
                ? "분석 서버가 차례로 처리하고 있어요. 끝나면 결과가 기록에 나타나요."
                : "결과를 계산하고 있어요. 끝나면 이 화면에 자동으로 나타나요."));
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 14 };
        row.Add(spinner, 0, 0);
        row.Add(text, 1, 0);
        return Ui.Card(row, C.Mint, C.Line, 20, new Thickness(18, 16));
    }

    View FailedCard(PendingMeasurement p)
    {
        var text = Ui.V(4,
            Ui.Text($"{When(p.MeasuredAt)} 측정 · 분석하지 못했어요", 15, C.Ink, true),
            Ui.Body("얼굴 위치와 조명을 확인하고 다시 측정해 주세요. 눌러서 이 알림을 지울 수 있어요."));
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14 };
        var icon = Icons.Get("alert", 22, C.Amber);
        icon.VerticalOptions = LayoutOptions.Start;
        row.Add(icon, 0, 0);
        row.Add(text, 1, 0);
        var trash = Icons.Get("trash", 20, C.Body);
        trash.VerticalOptions = LayoutOptions.Center;
        row.Add(trash, 2, 0);
        var card = Ui.Card(row, C.AmberBg, C.AmberLine, 20, new Thickness(18, 16));
        SemanticProperties.SetDescription(card, "분석하지 못한 측정. 눌러서 지우기");
        Ui.OnTap(card, () => _ = DeleteFailedAsync(p));
        return card;
    }

    async Task DeleteFailedAsync(PendingMeasurement p)
    {
        Page? page = MainTabsPage.Instance ?? Window?.Page;
        if (page is null) return;
        if (!await Dialog.ConfirmAsync(page, "알림 지우기", "분석하지 못한 측정을 지울까요? 결과가 없는 측정이라 기록에는 영향이 없어요.", "지우기", "취소")) return;
        try
        {
            await AppServices.Records.DeletePendingAsync(p);
            RenderPending();
        }
        catch (Exception ex)
        {
            await ServerErrors.ShowAsync(page, ex, "지우지 못했어요");
        }
    }

    static string When(DateTime t) => t.Date == DateTime.Today ? $"오늘 {t:HH:mm}" : $"{t.Month}월 {t.Day}일 {t:HH:mm}";

    void RenderDay(DateTime day)
    {
        shownDay = day;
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
            // 달력 아이콘 | 굵은 제목 + 설명 + [가까운 날 기록 보기]를 왼쪽 정렬로(가운데 정렬은 줄마다 시작점이 달라 읽기 불편했음, 2026-11-26).
            // 설명은 억지 줄바꿈 없이 화면 폭에 맞춰 넘어간다
            var icon = Icons.Get("calendar", 30, C.Body);
            icon.VerticalOptions = LayoutOptions.Start;
            var link = Ui.ArrowLink($"{nearest.Month}월 {nearest.Day}일 기록 보기", () => { calendar.Bind(records.Select(r => r.MeasuredAt.Date), nearest, true); RenderDay(nearest); });
            link.HorizontalOptions = LayoutOptions.Start;
            link.Margin = new Thickness(-6, 0, 0, 0);   // 링크 안쪽 여백만큼 당겨 글자 시작을 제목과 맞춤
            var texts = Ui.V(0,
                Ui.Text("이 날짜에는 기록이 없어요", 18, C.Ink, true, 1.3),
                Ui.Gap(6),
                Ui.Text("기록이 있는 다른 날짜를 선택하거나 지금 나의 리듬을 측정해 보세요.", 13, C.Body, false, 1.5),
                Ui.Gap(2),
                link);
            var empty = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 14 };
            empty.Add(icon, 0, 0);
            empty.Add(texts, 1, 0);
            daySection.Add(empty);
            daySection.Add(Ui.Gap(14));
            daySection.Add(new ActionButton("측정 시작하기", true, "camera").OnClick(() => _ = MeasureFlow.StartAsync()));
            return;
        }

        // [피그마 6] 날짜별 기록 목록
        foreach (var r in dayRecords)
        {
            var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8 };
            var quality = Ui.Text(r.QualityGood ? "품질 양호" : "일부 판단 보류", 11, r.QualityGood ? C.Teal : C.Amber, true);
            quality.VerticalOptions = LayoutOptions.Start;
            if (LargeText.On)
            {
                // 큰 글씨 모드(2026-11-26): "품질 양호"를 시각 줄 오른쪽에 붙이고, 값 줄은 카드 폭 전체를 쓰게 한다.
                // 값은 짧게 "심박 84, 호흡 16회/분"(예전 "심박수 84 BPM     호흡수 16 회/분"은 두 줄로 쪼개졌음)
                var top = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
                top.Add(Ui.Text($"{r.MeasuredAt:HH:mm}", 16, C.Ink, true), 0, 0);
                quality.VerticalOptions = LayoutOptions.Center;
                top.Add(quality, 1, 0);
                var left = Ui.V(6, top, Ui.Text($"심박 {Value(r.HrBpm)}, 호흡 {Value(r.RrPerMin)}회/분", 13, C.Ink));
                row.Add(left, 0, 0);
                Grid.SetColumnSpan(left, 2);
            }
            else
            {
                var left = Ui.V(6,
                    Ui.Text($"{r.MeasuredAt:HH:mm}", 16, C.Ink, true),
                    Ui.Text($"심박수 {Value(r.HrBpm)} BPM     호흡수 {Value(r.RrPerMin)} 회/분", 13, C.Ink));
                row.Add(left, 0, 0);
                row.Add(quality, 1, 0);
            }
            var chevron = Icons.Get("chevron-right", 20, C.Body);
            if (LargeText.On) chevron.VerticalOptions = LayoutOptions.Center;
            row.Add(chevron, 2, 0);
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
