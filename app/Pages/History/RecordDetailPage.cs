namespace WaveEye.Pages;

/// <summary>[피그마 21] 측정 기록 상세. 심박수·호흡수 카드에 측정 안정도(유효 구간 수)를 함께 보여 준다.</summary>
public sealed class RecordDetailPage : WePage
{
    readonly MeasurementRecord record;
    readonly ContentView metrics = new();
    readonly ContentView stabilityNotes = new();
    bool countsRequested;

    public RecordDetailPage(MeasurementRecord record)
    {
        this.record = record;
        var quality = Ui.Card(Ui.V(6,
                Ui.H(8, Icons.Get("check-circle", 22, C.Teal), Ui.Text(record.QualityGood ? "측정 품질 양호 · 유효 기록" : "일부 구간 판단 보류", 15, C.Teal, true)),
                Ui.Text("유효 여부는 측정 품질을 뜻해요. 건강 상태에 대한 정상·비정상 판정이 아니에요.", 12, C.Body, false, 1.5)),
            C.Mint, Colors.Transparent, 18, new Thickness(20, 16));

        var signalRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 16 };
        signalRow.Add(Icons.Get("trend", 28, C.Body), 0, 0);
        signalRow.Add(Ui.V(4, Ui.Text("저장된 신호 그래프가 없어요", 14, C.Ink, true), Ui.Text("측정 요약을 확인할 수 있어요.", 13, C.Body)), 1, 0);
        var signal = Ui.Card(Ui.V(14, Ui.Text("측정 구간 신호", 15, C.Ink, true), signalRow), C.Surface, C.Line, 24, new Thickness(20, 18));

        RenderMetrics();
        var content = Ui.V(0,
            Ui.Gap(8), Ui.Text($"{record.MeasuredAt:yyyy.MM.dd} · {record.MeasuredAt:HH:mm}", 16, C.Ink, true), Ui.Gap(14),
            metrics, stabilityNotes,
            Ui.Gap(14), quality, Ui.Gap(12), signal, Ui.Gap(16),
            Ui.Body("의료 진단이 아닌 카메라 기반 추정 기록입니다. 의료적 진단이나 치료 판단에 사용할 수 없어요."));

        var bottom = Ui.V(10,
            new ActionButton("추이 분석 보기").OnClick(() => _ = Nav.Push(new TrendPage())),
            new ActionButton("기록 목록으로 돌아가기", false).OnClick(() => _ = MainTabsPage.GoHomeAsync(MainTabsPage.TabHistory)));
        Content = Ui.Screen(Ui.TopBar("측정 기록 상세", () => _ = Nav.Pop()), content, bottom);
    }

    void RenderMetrics()
    {
        metrics.Content = Widgets.MetricPair(record, true, "BPM", "추정값 · 품질 양호", $"{record.MeasuredAt:MM.dd} · {record.MeasuredAt:HH:mm}", showStability: true);
        var notes = new VerticalStackLayout { Spacing = 0 };
        if (Widgets.LowStabilityNote(record) is { } low) { notes.Add(Ui.Gap(12)); notes.Add(low); }
        if (record.HasSegmentCounts) { notes.Add(Ui.Gap(10)); notes.Add(Widgets.StabilityCaption()); }
        stabilityNotes.Content = notes;
    }

    /// <summary>
    /// 기록 목록 API는 평균값만 주므로, 구간 개수를 모르면 이미 있는 결과 조회 API(GET /measurements/{id}/result)로 한 번 받아온다.
    /// 실패해도 화면은 그대로(안정도 없이 기존 표시) 둔다. 받아온 값은 같은 기록 객체에 남아 다시 열 때는 조회하지 않는다.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (countsRequested || record.HasSegmentCounts || !AppConfig.UseServer) return;
        countsRequested = true;
        try
        {
            var result = await ApiClient.GetResultAsync(record.SessionId);
            ServerMapping.ApplyCounts(record, result);
            if (record.HasSegmentCounts) RenderMetrics();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] segment counts not loaded: {ex.Message}");
        }
    }
}
