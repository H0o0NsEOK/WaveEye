using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Pages;

/// <summary>[피그마 22] 건강 리포트: 기간과 포함할 데이터 확인.</summary>
public sealed class ReportPage : WePage
{
    readonly Segmented segment = new("주간", "월간", "직접 선택");
    readonly DatePicker startPicker = new() { Format = "yyyy.MM.dd", TextColor = C.Ink, FontSize = 16 };
    readonly DatePicker endPicker = new() { Format = "yyyy.MM.dd", TextColor = C.Ink, FontSize = 16 };
    readonly Label count = Ui.Text("", 32, C.Ink, true, 1.1);
    readonly Label daysLabel = Ui.Text("", 13, C.Body);
    readonly Label hrRange = Ui.Text("", 14, C.Ink);
    readonly Label rrRange = Ui.Text("", 14, C.Ink);
    readonly Label checkTitle = Ui.Text("", 15, C.Teal, true);
    readonly Label checkBody = Ui.Text("", 12, C.Body);
    readonly ActionButton make = new("리포트 만들기");
    bool updating;

    public ReportPage()
    {
        var today = DateTime.Today;
        SetRange(today.AddDays(-6), today);
        segment.Changed += (_, i) =>
        {
            var t = DateTime.Today;
            if (i == 0) SetRange(t.AddDays(-6), t);
            else if (i == 1) SetRange(new DateTime(t.Year, t.Month, 1), t);
        };
        startPicker.DateSelected += (_, _) => OnManualDate();
        endPicker.DateSelected += (_, _) => OnManualDate();

        var dates = Ui.Columns(12, DateField("시작일", startPicker), DateField("종료일", endPicker));

        var countRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        countRow.Add(count, 0, 0);
        daysLabel.VerticalOptions = LayoutOptions.Center;
        countRow.Add(daysLabel, 1, 0);
        var includeCard = Ui.Card(Ui.V(10, Ui.Text("포함할 측정 기록", 16, C.Ink, true), countRow, Ui.Divider(), hrRange, rrRange),
                                  C.Surface, C.Line, 24, new Thickness(22, 20));
        var checkCard = Ui.Card(Ui.V(6, Ui.H(8, Icons.Get("check-circle", 22, C.Teal), checkTitle), checkBody), C.Surface, C.Line, 18, new Thickness(20, 16));
        var note = Ui.Card(Ui.Text("유효 여부는 측정 품질에 대한 정보예요. 건강 상태를 판정하지 않아요.", 12, C.Body, false, 1.5), C.InfoBg, Colors.Transparent, 18, new Thickness(20, 16));

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Title("어떤 기간을 살펴볼까요?", 24), Ui.Gap(8), Ui.Body("기간과 포함할 데이터를 먼저 확인해 주세요."),
            Ui.Gap(16), segment, Ui.Gap(14), dates, Ui.Gap(14), includeCard, Ui.Gap(12), checkCard, Ui.Gap(12), note);

        make.Clicked += async (_, _) => await Nav.Push(new ReportSummaryPage(startPicker.Date ?? DateTime.Today, endPicker.Date ?? DateTime.Today));
        Content = Ui.Screen(Ui.TopBar("건강 리포트", () => _ = Nav.Pop()), content, make);
        Recalculate();
    }

    static View DateField(string label, DatePicker picker)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(picker, 0, 0);
        row.Add(Icons.Get("calendar", 22, C.Teal), 1, 0);
        var box = Ui.Card(row, C.Surface, C.Line, 16, new Thickness(16, 4));
        box.HeightRequest = 56;
        return Ui.V(8, Ui.Text(label, 13, C.Body), box);
    }

    void SetRange(DateTime from, DateTime to)
    {
        updating = true;
        startPicker.Date = from;
        endPicker.Date = to;
        updating = false;
        Recalculate();
    }

    void OnManualDate()
    {
        if (updating) return;
        if (segment.Index != 2) segment.Select(2, false);
        if ((endPicker.Date ?? DateTime.Today) < (startPicker.Date ?? DateTime.Today)) { updating = true; endPicker.Date = startPicker.Date; updating = false; }
        Recalculate();
    }

    void Recalculate()
    {
        var from = (startPicker.Date ?? DateTime.Today).Date;
        var to = (endPicker.Date ?? DateTime.Today).Date;
        var data = AppServices.MyRecords().Where(r => r.MeasuredAt.Date >= from && r.MeasuredAt.Date <= to).ToList();
        count.Text = $"{data.Count}회";
        daysLabel.Text = $"기록이 있는 날 {data.Select(r => r.MeasuredAt.Date).Distinct().Count()}일";
        var hr = data.Where(r => r.HrBpm.HasValue).Select(r => r.HrBpm!.Value).ToList();
        var rr = data.Where(r => r.RrPerMin.HasValue).Select(r => r.RrPerMin!.Value).ToList();
        hrRange.Text = hr.Count > 0 ? $"심박수 범위 {hr.Min():0}–{hr.Max():0} BPM" : "심박수 범위 -";
        rrRange.Text = rr.Count > 0 ? $"호흡수 범위 {rr.Min():0}–{rr.Max():0} 회/분" : "호흡수 범위 -";
        int good = data.Count(r => r.QualityGood);
        int partial = data.Count(r => r.IsValid && !r.QualityGood);
        checkTitle.Text = data.Count == 0 ? "선택한 기간에 기록이 없어요" : $"데이터 확인 완료 · 품질 양호 {good}회";
        checkBody.Text = $"유효 기록 {good}회 · 확인 필요 {partial}회 · 측정 불가 {data.Count - good - partial}회";
        make.Enabled = data.Count > 0;
    }
}

/// <summary>[피그마 23] 건강 리포트 요약 + PDF 저장·공유.</summary>
public sealed class ReportSummaryPage : WePage
{
    readonly DateTime from, to;
    readonly List<MeasurementRecord> data;

    public ReportSummaryPage(DateTime from, DateTime to)
    {
        this.from = from.Date;
        this.to = to.Date;
        data = AppServices.MyRecords().Where(r => r.MeasuredAt.Date >= this.from && r.MeasuredAt.Date <= this.to).OrderBy(r => r.MeasuredAt).ToList();
        var hr = data.Where(r => r.HrBpm.HasValue).Select(r => r.HrBpm!.Value).ToList();
        var rr = data.Where(r => r.RrPerMin.HasValue).Select(r => r.RrPerMin!.Value).ToList();
        int days = data.Select(r => r.MeasuredAt.Date).Distinct().Count();

        var avg = Ui.Columns(12,
            Ui.V(4, Ui.Text("평균 심박수 · HR", 13, C.Body), Value(hr.Count > 0 ? hr.Average().ToString("0.0") : "-", "BPM")),
            Ui.V(4, Ui.Text("평균 호흡수 · RR", 13, C.Body), Value(rr.Count > 0 ? rr.Average().ToString("0.0") : "-", "회/분")));
        var summary = Ui.Card(Ui.V(8, Ui.Text($"측정 {data.Count}회 · {days}일 · 품질 양호 {data.Count(r => r.QualityGood)}회", 14, C.Teal, true), avg),
                              C.Mint, Colors.Transparent, 20, new Thickness(22, 18));

        var hrChart = new TrendChart(C.HrLine, C.Teal) { ShowSelection = false };
        var rrChart = new TrendChart(C.RrLine, C.RrBlue) { ShowSelection = false };
        // 두 그래프의 같은 가로 위치 = 같은 측정(값이 없는 측정은 빈자리)
        hrChart.SetPoints(data.Select(r => (r.HrBpm, r.MeasuredAt.ToString("MM/dd"), r.MeasuredAt.ToString("HH:mm"))).ToList(), -1);
        rrChart.SetPoints(data.Select(r => (r.RrPerMin, r.MeasuredAt.ToString("MM/dd"), r.MeasuredAt.ToString("HH:mm"))).ToList(), -1);

        var head = new Grid { ColumnDefinitions = { new(GridLength.Star) } };
        head.Add(Ui.Text($"{this.from:yyyy.MM.dd} – {this.to:MM.dd}", 16, C.Ink, true), 0, 0);

        // AI 해설 카드: 서버 연동일 때만(시험용 로컬 모드에는 서버가 없다). 누르기 전에는 Claude를 부르지 않는다(비용·동의)
        var aiSection = AppConfig.UseServer ? Ui.V(0, aiCard, Ui.Gap(14)) : new VerticalStackLayout();
        ShowAiIdle();

        var content = Ui.V(0,
            Ui.Gap(8), head, Ui.Gap(14), summary, Ui.Gap(14), aiSection,
            Ui.H(6, new MShapes.Ellipse { WidthRequest = 6, HeightRequest = 6, Fill = C.Teal, VerticalOptions = LayoutOptions.Center }, Ui.Text("각 점 = 측정 1회 · 날짜/시각 순서", 12, C.Body)),
            Ui.Gap(12), TrendPage.ChartCard("heart", C.Teal, "심박수 · BPM", hr, hrChart),
            Ui.Gap(14), TrendPage.ChartCard("wind", C.RrBlue, "호흡수 · 회/분", rr, rrChart),
            Ui.Gap(14), Ui.Body("의료 진단이 아닌 카메라 기반 추정 기록입니다."));

        var bottom = Ui.Columns(12,
            new ActionButton("PDF 저장").OnClick(() => _ = ExportAsync("PDF 저장")),
            new ActionButton("공유", false).OnClick(() => _ = ExportAsync("WaveEye 건강 리포트 공유")));
        Content = Ui.Screen(Ui.TopBar("건강 리포트 요약", () => _ = Nav.Pop()), content, bottom);
    }

    // ── AI 해설 (POST /reports/ai-summary, 재홍 지시문 v4 · Claude) ─────────────
    readonly ContentView aiCard = new();
    bool aiBusy;

    static View AiCardFrame(View body) => Ui.Card(Ui.V(10,
            Ui.H(8, Icons.Get("info", 18, C.RrBlue), Ui.Text("AI 해설", 15, C.Ink, true)), body),
        C.InfoBg, Colors.Transparent, 20, new Thickness(20, 16));

    void ShowAiIdle()
    {
        aiCard.Content = AiCardFrame(Ui.V(10,
            Ui.Text("이 기간의 기록을 AI가 쉬운 말로 요약해 드려요.", 13, C.Body, false, 1.45),
            new ActionButton("AI 해설 보기", false, null, 44).OnClick(() => _ = LoadAiAsync())));
    }

    void ShowAiLoading() =>
        aiCard.Content = AiCardFrame(Ui.H(10,
            new ActivityIndicator { IsRunning = true, Color = C.RrBlue, WidthRequest = 20, HeightRequest = 20 },
            Ui.Text("기록을 읽고 있어요", 13, C.Body)));

    void ShowAiResult(AiSummary s) =>
        aiCard.Content = AiCardFrame(Ui.V(10,
            Ui.Text(s.Summary, 14, C.Ink, false, 1.6),
            Ui.Caption("AI가 측정 기록을 요약한 것으로, 의료 진단이 아니에요.")));

    void ShowAiError(string message) =>
        aiCard.Content = AiCardFrame(Ui.V(10,
            Ui.Text(message, 13, C.Body, false, 1.45),
            new ActionButton("다시 시도", false, "refresh", 44).OnClick(() => _ = LoadAiAsync())));

    /// <summary>
    /// AI 해설 불러오기. 동의가 없으면(403 AI_CONSENT_REQUIRED) 그 자리에서 동의 팝업 → 동의하면 기록하고 한 번 더 부른다.
    /// 해설 내용은 로그에 남기지 않는다.
    /// </summary>
    async Task LoadAiAsync()
    {
        if (aiBusy) return;
        aiBusy = true;
        ShowAiLoading();
        try
        {
            ShowAiResult(await GetAiWithConsentAsync());
        }
        catch (OperationCanceledException)
        {
            ShowAiIdle();   // 동의 팝업에서 취소
        }
        catch (ApiException ex)
        {
            AppLog.Warn($"ai summary failed: {ex.Code}");
            ShowAiError(ex.Code switch
            {
                "AI_SUMMARY_LIMIT" => ex.Message,
                "AI_SUMMARY_UNAVAILABLE" => "지금은 AI 해설을 만들 수 없어요. 잠시 후 다시 시도해 주세요.",
                "NETWORK_ERROR" or "TIMEOUT" => ex.Message,
                _ => "AI 해설을 불러오지 못했어요. 잠시 후 다시 시도해 주세요.",
            });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"ai summary failed: {ex.GetType().Name}");
            ShowAiError("AI 해설을 불러오지 못했어요. 잠시 후 다시 시도해 주세요.");
        }
        finally
        {
            aiBusy = false;
        }
    }

    async Task<AiSummary> GetAiWithConsentAsync()
    {
        try
        {
            return await ApiClient.GetAiSummaryAsync(from, to);
        }
        catch (ApiException ex) when (ex.Code == "AI_CONSENT_REQUIRED")
        {
            bool agree = await Dialog.ConfirmAsync(this, LegalTexts.AiSummaryTitle, LegalTexts.AiSummaryConsent, "동의하고 보기", "취소");
            if (!agree) throw new OperationCanceledException();
            ShowAiLoading();
            await ApiClient.GiveConsentAsync(ServerErrors.AiSummary, LegalTexts.AiSummaryVersion);
            return await ApiClient.GetAiSummaryAsync(from, to);
        }
    }

    static View Value(string number, string unit)
    {
        var n = Ui.Text(number, 32, C.Ink, true, 1.0);
        var u = Ui.Text(unit, 13, C.Body, false, 1.0);
        u.VerticalOptions = LayoutOptions.End;
        u.Margin = new Thickness(0, 0, 0, 5);
        return Ui.H(4, n, u);
    }

    async Task ExportAsync(string title)
    {
        try
        {
            var path = ReportPdf.Create(from, to, data);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = title, File = new ShareFile(path, "application/pdf") });
        }
        catch (Exception ex)
        {
            AppLog.Warn($"pdf export failed: {ex}");
            await Notify("리포트를 만들지 못했어요", "잠시 후 다시 시도해 주세요.");
        }
    }
}

/// <summary>건강 리포트 PDF(A4 1쪽) 생성.</summary>
public static class ReportPdf
{
    public static string Create(DateTime from, DateTime to, IReadOnlyList<MeasurementRecord> data)
    {
        var path = System.IO.Path.Combine(FileSystem.CacheDirectory, $"WaveEye_Report_{from:yyyyMMdd}_{to:yyyyMMdd}.pdf");
#if ANDROID
        using var doc = new Android.Graphics.Pdf.PdfDocument();
        var info = new Android.Graphics.Pdf.PdfDocument.PageInfo.Builder(595, 842, 1).Create();
        var page = doc.StartPage(info)!;
        var c = page.Canvas!;
        var ink = new Android.Graphics.Paint { AntiAlias = true, Color = Android.Graphics.Color.Rgb(21, 45, 67) };
        var teal = new Android.Graphics.Paint { AntiAlias = true, Color = Android.Graphics.Color.Rgb(21, 101, 208) };
        var body = new Android.Graphics.Paint { AntiAlias = true, Color = Android.Graphics.Color.Rgb(97, 117, 133) };
        ink.TextSize = 24; ink.FakeBoldText = true;
        c.DrawText("WaveEye 건강 리포트", 48, 72, ink);
        body.TextSize = 13;
        c.DrawText($"기간 {from:yyyy.MM.dd} – {to:yyyy.MM.dd} · 측정 {data.Count}회", 48, 100, body);
        var hr = data.Where(r => r.HrBpm.HasValue).Select(r => r.HrBpm!.Value).ToList();
        var rr = data.Where(r => r.RrPerMin.HasValue).Select(r => r.RrPerMin!.Value).ToList();
        teal.TextSize = 16; teal.FakeBoldText = true;
        c.DrawText($"평균 심박수 {(hr.Count > 0 ? hr.Average().ToString("0.0") : "-")} BPM", 48, 146, teal);
        c.DrawText($"평균 호흡수 {(rr.Count > 0 ? rr.Average().ToString("0.0") : "-")} 회/분", 300, 146, teal);
        ink.TextSize = 13; ink.FakeBoldText = true;
        float y = 190;
        c.DrawText("측정 일시", 48, y, ink); c.DrawText("심박수(BPM)", 220, y, ink); c.DrawText("호흡수(회/분)", 340, y, ink); c.DrawText("품질", 470, y, ink);
        ink.FakeBoldText = false;
        foreach (var r in data.Take(28))
        {
            y += 22;
            c.DrawText($"{r.MeasuredAt:yyyy.MM.dd HH:mm}", 48, y, ink);
            c.DrawText(r.HrBpm.HasValue ? r.HrBpm.Value.ToString("0") : "판단 보류", 220, y, ink);
            c.DrawText(r.RrPerMin.HasValue ? r.RrPerMin.Value.ToString("0") : "판단 보류", 340, y, ink);
            c.DrawText(r.QualityGood ? "양호" : "일부 보류", 470, y, ink);
        }
        body.TextSize = 11;
        c.DrawText("카메라 기반 웰니스 추정값이며 의료 진단이나 치료 판단에 사용할 수 없습니다.", 48, 800, body);
        doc.FinishPage(page);
        using var fs = File.Create(path);
        doc.WriteTo(fs);
#else
        File.WriteAllText(path, "WaveEye 건강 리포트");
#endif
        return path;
    }
}
