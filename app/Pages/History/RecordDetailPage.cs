namespace WaveEye.Pages;

/// <summary>[피그마 21] 측정 기록 상세.</summary>
public sealed class RecordDetailPage : WePage
{
    public RecordDetailPage(MeasurementRecord record)
    {
        var quality = Ui.Card(Ui.V(6,
                Ui.H(8, Icons.Get("check-circle", 22, C.Teal), Ui.Text(record.QualityGood ? "측정 품질 양호 · 유효 기록" : "일부 구간 판단 보류", 15, C.Teal, true)),
                Ui.Text("유효 여부는 측정 품질을 뜻해요. 건강 상태에 대한 정상·비정상 판정이 아니에요.", 12, C.Body, false, 1.5)),
            C.Mint, Colors.Transparent, 18, new Thickness(20, 16));

        var signalRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 16 };
        signalRow.Add(Icons.Get("trend", 28, C.Body), 0, 0);
        signalRow.Add(Ui.V(4, Ui.Text("저장된 신호 그래프가 없어요", 14, C.Ink, true), Ui.Text("측정 요약을 확인할 수 있어요.", 13, C.Body)), 1, 0);
        var signal = Ui.Card(Ui.V(14, Ui.Text("측정 구간 신호", 15, C.Ink, true), signalRow), C.Surface, C.Line, 24, new Thickness(20, 18));

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Text($"{record.MeasuredAt:yyyy.MM.dd} · {record.MeasuredAt:HH:mm}", 16, C.Ink, true), Ui.Gap(14),
            Widgets.MetricPair(record, true, "BPM", "추정값 · 품질 양호", $"{record.MeasuredAt:MM.dd} · {record.MeasuredAt:HH:mm}"),
            Ui.Gap(14), quality, Ui.Gap(12), signal, Ui.Gap(16),
            Ui.Body("의료 진단이 아닌 카메라 기반 추정 기록입니다. 의료적 진단이나 치료 판단에 사용할 수 없어요."));

        var bottom = Ui.V(10,
            new ActionButton("추이 분석 보기").OnClick(() => _ = Nav.Push(new TrendPage())),
            new ActionButton("기록 목록으로 돌아가기", false).OnClick(() => _ = MainTabsPage.GoHomeAsync(MainTabsPage.TabHistory)));
        Content = Ui.Screen(Ui.TopBar("측정 기록 상세", () => _ = Nav.Pop()), content, bottom);
    }
}
