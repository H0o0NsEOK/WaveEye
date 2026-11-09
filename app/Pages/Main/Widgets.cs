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
    public static Border Metric(bool heart, MeasurementRecord? record, bool showSuffix, string unitText, string okStatus, string? metaText = null)
    {
        string label = heart ? "심박수" : "호흡수";
        if (showSuffix) label += heart ? " · HR" : " · RR";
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
            stack.Add(value.HasValue ? Ui.StatusDot(okStatus, C.Teal) : Ui.StatusDot("신호 부족", C.Amber));
        }
        return Ui.Card(stack, C.Surface, C.Line, 24, new Thickness(18, 20, 14, 22));
    }

    public static Grid MetricPair(MeasurementRecord? record, bool showSuffix, string unitHr, string okStatus, string? meta = null)
        => Ui.Columns(12,
            Metric(true, record, showSuffix, unitHr, okStatus, meta),
            Metric(false, record, showSuffix, "회/분", okStatus, meta));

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
