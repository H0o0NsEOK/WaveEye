using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>
/// 피그마의 '얼굴부터 어깨까지' 가이드 일러스트(벡터).
/// 기존 아스키 문자(◜ ◝ ╱ │ ╲) 일러스트를 대체한다.
/// </summary>
public sealed class GuideFigure : GraphicsView, IDrawable
{
    bool warn;
    public GuideFigure(bool warn = false)
    {
        this.warn = warn;
        Drawable = this;
        HeightRequest = 176;
        HorizontalOptions = LayoutOptions.Fill;
        InputTransparent = true;
    }

    public bool Warn { get => warn; set { warn = value; Invalidate(); } }

    public void Draw(ICanvas canvas, RectF r)
    {
        float cx = r.Center.X;
        float top = 8f;
        float boxW = 156f, boxH = 164f;
        float bx = cx - boxW / 2f;
        float figureX = warn ? cx + 28f : cx;     // 부적합 상태: 인물이 가이드 밖으로 벗어남
        var fill = warn ? C.WarnFigure : C.MintFigure;
        var stroke = warn ? C.WarnFigureStroke : C.MintStroke;

        // 어깨 + 목
        float b = top + boxH - 2f;
        var body = new PathF();
        body.MoveTo(figureX - 70, b);
        body.CurveTo(figureX - 68, top + 136, figureX - 52, top + 126, figureX - 16, top + 118);
        body.LineTo(figureX - 16, top + 100);
        body.QuadTo(figureX, top + 108, figureX + 16, top + 100);
        body.LineTo(figureX + 16, top + 118);
        body.CurveTo(figureX + 52, top + 126, figureX + 68, top + 136, figureX + 70, b);
        body.Close();
        canvas.FillColor = fill;
        canvas.FillPath(body);
        canvas.StrokeColor = stroke;
        canvas.StrokeSize = 1.5f;
        canvas.DrawPath(body);

        // 머리
        canvas.FillColor = fill;
        canvas.FillEllipse(figureX - 34, top + 14, 68, 88);
        canvas.DrawEllipse(figureX - 34, top + 14, 68, 88);

        // 모서리 가이드
        DrawBrackets(canvas, bx, top, boxW, boxH, warn ? C.Amber : C.Teal, 2.6f, 28f);
    }

    internal static void DrawBrackets(ICanvas canvas, float x, float y, float w, float h, Color color, float size, float arm)
    {
        canvas.StrokeColor = color;
        canvas.StrokeSize = size;
        canvas.StrokeLineCap = LineCap.Round;
        float rad = 8f;
        void Corner(float cx, float cy, int sx, int sy)
        {
            var p = new PathF();
            p.MoveTo(cx, cy + sy * arm);
            p.LineTo(cx, cy + sy * rad);
            p.QuadTo(cx, cy, cx + sx * rad, cy);
            p.LineTo(cx + sx * arm, cy);
            canvas.DrawPath(p);
        }
        Corner(x, y, 1, 1);
        Corner(x + w, y, -1, 1);
        Corner(x, y + h, 1, -1);
        Corner(x + w, y + h, -1, -1);
    }
}

/// <summary>실제 카메라 프리뷰 위에 그리는 얼굴 가이드 + 어깨 점선.</summary>
public sealed class CameraGuideOverlay : GraphicsView, IDrawable
{
    bool warn;
    public CameraGuideOverlay()
    {
        Drawable = this;
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
    }

    public bool Warn { get => warn; set { warn = value; Invalidate(); } }

    public void Draw(ICanvas canvas, RectF r)
    {
        float w = 140f, h = 160f;
        float x = r.Center.X - w / 2f;
        float y = r.Height * 0.16f;
        GuideFigure.DrawBrackets(canvas, x, y, w, h, warn ? C.CameraGuideWarn : C.CameraGuide, 3f, 30f);

        // 어깨 위치 점선(좌·우)
        canvas.StrokeColor = Colors.White.WithAlpha(0.75f);
        canvas.StrokeSize = 1.6f;
        canvas.StrokeDashPattern = new float[] { 5, 5 };
        float ecx = r.Center.X, ecy = r.Height + 60f, rx = 165f, ry = 190f;
        DrawEllipseArc(canvas, ecx, ecy, rx, ry, 200, 248);
        DrawEllipseArc(canvas, ecx, ecy, rx, ry, 292, 340);
        canvas.StrokeDashPattern = null;
    }

    static void DrawEllipseArc(ICanvas canvas, float cx, float cy, float rx, float ry, float fromDeg, float toDeg)
    {
        var p = new PathF();
        for (float d = fromDeg; d <= toDeg; d += 2f)
        {
            double t = d * Math.PI / 180.0;
            float px = cx + (float)(rx * Math.Cos(t));
            float py = cy + (float)(ry * Math.Sin(t));
            if (d == fromDeg) p.MoveTo(px, py); else p.LineTo(px, py);
        }
        canvas.DrawPath(p);
    }
}

/// <summary>
/// 측정 중 실시간 파형(맥박·호흡). 값은 -1~1(위가 +), NaN 칸은 그리지 않는다(아직 채워지지 않은 왼쪽).
/// 값이 없으면 흐린 가운데 선만 그린다. 실제 신호를 그대로 그린다(WaveEye.Analysis.LiveWave).
/// </summary>
public sealed class LiveWaveLine : GraphicsView, IDrawable
{
    readonly Color color;
    float[]? values;

    public LiveWaveLine(Color color, double height = 16)
    {
        this.color = color;
        Drawable = this;
        HeightRequest = height;
        BackgroundColor = Colors.Transparent;
        InputTransparent = true;
    }

    public void SetValues(float[]? v)
    {
        values = v;
        Invalidate();
    }

    public void Draw(ICanvas canvas, RectF r)
    {
        float mid = r.Height / 2f;
        var v = values;
        if (v is null || v.Length < 2)
        {
            canvas.StrokeColor = color.WithAlpha(0.35f);
            canvas.StrokeSize = 1;
            canvas.StrokeDashPattern = [3, 3];
            canvas.DrawLine(0, mid, r.Width, mid);
            return;
        }
        float amp = r.Height * 0.42f;
        var p = new PathF();
        bool open = false;
        for (int i = 0; i < v.Length; i++)
        {
            if (float.IsNaN(v[i])) { open = false; continue; }
            float x = r.Width * i / (v.Length - 1);
            float y = mid - v[i] * amp;
            if (!open) { p.MoveTo(x, y); open = true; } else p.LineTo(x, y);
        }
        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.6f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(p);
    }
}

/// <summary>측정 결과의 '측정 구간 신호' 파형(개념도).</summary>
public sealed class WaveView : GraphicsView, IDrawable
{
    public WaveView() { Drawable = this; HeightRequest = 86; InputTransparent = true; }

    public void Draw(ICanvas canvas, RectF r)
    {
        float mid = r.Height / 2f;
        canvas.StrokeColor = C.Line;
        canvas.StrokeSize = 1;
        canvas.DrawLine(0, mid, r.Width, mid);
        var p = new PathF();
        int n = 240;
        for (int i = 0; i <= n; i++)
        {
            float x = r.Width * i / n;
            double phase = i / (double)n * Math.PI * 2 * 7.2 - 0.6;
            double amp = (r.Height * 0.42) * (0.82 + 0.18 * Math.Sin(i / (double)n * Math.PI * 3.1));
            float y = mid - (float)(Math.Sin(phase) * amp);
            if (i == 0) p.MoveTo(x, y); else p.LineTo(x, y);
        }
        canvas.StrokeColor = C.Teal;
        canvas.StrokeSize = 2.4f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(p);
    }
}

/// <summary>추이 분석·리포트 그래프(점 = 측정 1회).</summary>
/// <summary>
/// 추이 그래프. 점 하나 = 측정 1회(가로 위치 = 측정 순서).
/// 값이 없는 측정(예: 호흡수 계산 불가)도 자리는 비워 두고 그린다 → 심박수·호흡수 그래프의 같은 가로 위치가 항상 같은 측정이다.
/// 값이 없는 자리는 점을 찍지 않고, 선은 앞뒤 값이 있는 점끼리 잇는다.
/// </summary>
public sealed class TrendChart : GraphicsView, IDrawable
{
    IReadOnlyList<(double? value, string date, string time)> points = Array.Empty<(double?, string, string)>();
    readonly Color lineColor;
    readonly Color pointColor;
    public int SelectedIndex { get; set; } = -1;
    public bool ShowSelection { get; set; } = true;
    public event Action<int>? PointTapped;

    public TrendChart(Color lineColor, Color pointColor)
    {
        this.lineColor = lineColor;
        this.pointColor = pointColor;
        Drawable = this;
        HeightRequest = 230;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            var pos = e.GetPosition(this);
            if (pos is null || points.Count == 0) return;
            var (left, right) = XRange((float)Width);
            int i = points.Count == 1 ? 0 : (int)Math.Round(Math.Clamp((pos.Value.X - left) / Math.Max(1, right - left), 0, 1) * (points.Count - 1));
            SelectedIndex = i;
            Invalidate();
            PointTapped?.Invoke(i);
        };
        GestureRecognizers.Add(tap);
    }

    public void SetPoints(IReadOnlyList<(double? value, string date, string time)> data, int selected)
    {
        points = data;
        SelectedIndex = selected;
        Invalidate();
    }

    static (float left, float right) XRange(float width) => (60f, width - 40f);

    public void Draw(ICanvas canvas, RectF r)
    {
        var present = Enumerable.Range(0, points.Count).Where(i => points[i].value.HasValue).ToList();
        if (present.Count == 0) return;
        var (left, right) = XRange(r.Width);
        float top = 26f, bottom = r.Height - 52f;
        double min = Math.Floor(present.Min(i => points[i].value!.Value)), max = Math.Ceiling(present.Max(i => points[i].value!.Value));
        if (max - min < 4) { double c = (max + min) / 2; min = Math.Floor(c - 3); max = Math.Ceiling(c + 3); }
        double[] ticks = { max, (max + min) / 2, min };

        canvas.FontColor = C.Body;
        canvas.FontSize = 13;
        canvas.StrokeColor = C.Line;
        canvas.StrokeSize = 1;
        for (int g = 0; g < 3; g++)
        {
            float y = top + (bottom - top) * g / 2f;
            canvas.DrawLine(left - 12, y, right + 20, y);
            canvas.DrawString(ticks[g].ToString("0"), 4, y - 9, 40, 18, HorizontalAlignment.Left, VerticalAlignment.Center);
        }

        float X(int i) => points.Count == 1 ? (left + right) / 2f : left + (right - left) * i / (points.Count - 1);
        float Y(double v) => bottom - (float)((v - min) / (max - min)) * (bottom - top);
        float Yi(int i) => Y(points[i].value!.Value);

        if (ShowSelection && SelectedIndex >= 0 && SelectedIndex < points.Count)
        {
            canvas.StrokeColor = lineColor;
            canvas.StrokeSize = 1.2f;
            canvas.DrawLine(X(SelectedIndex), top - 6, X(SelectedIndex), bottom + 6);
        }

        canvas.StrokeColor = lineColor;
        canvas.StrokeSize = 2f;
        for (int k = 1; k < present.Count; k++) canvas.DrawLine(X(present[k - 1]), Yi(present[k - 1]), X(present[k]), Yi(present[k]));

        int selIndex = ShowSelection && SelectedIndex >= 0 && SelectedIndex < points.Count ? SelectedIndex : -1;

        // 측정이 많아지면 숫자·날짜가 겹치므로, 겹치지 않는 것만 골라 쓴다(점과 선은 모두 그린다).
        //   값 숫자: 선택한 점·가장 높은 점·가장 낮은 점·마지막 점을 먼저, 나머지는 옆 숫자와 겹치지 않을 때만
        //   아래 날짜·시각: 선택한 점·마지막·처음을 먼저, 나머지는 일정 간격으로. 날짜는 바뀔 때만 다시 쓴다
        int maxIndex = present[0], minIndex = present[0];
        foreach (int i in present)
        {
            if (points[i].value > points[maxIndex].value) maxIndex = i;
            if (points[i].value < points[minIndex].value) minIndex = i;
        }
        var valueLabels = PickLabels(present, new[] { selIndex, maxIndex, minIndex, present[^1], present[0] },
            (a, b) => Math.Abs(X(a) - X(b)) >= ValueLabelWidth || Math.Abs(Yi(a) - Yi(b)) >= ValueLabelHeight);
        var axisLabels = PickLabels(Enumerable.Range(0, points.Count), new[] { selIndex, points.Count - 1, 0 },
            (a, b) => Math.Abs(X(a) - X(b)) >= AxisLabelWidth);

        // 선택한 측정에 이 값이 없으면(예: 호흡수 계산 불가) 점 대신 "값 없음"을 표시한다
        if (selIndex >= 0 && !points[selIndex].value.HasValue)
        {
            canvas.FontColor = C.Hint;
            canvas.FontSize = 12;
            canvas.DrawString("값 없음", X(selIndex) - 30, (top + bottom) / 2f - 9, 60, 18, HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        foreach (int i in present)
        {
            float x = X(i), y = Yi(i);
            bool sel = i == selIndex;
            canvas.FillColor = sel ? pointColor : Colors.White;
            canvas.StrokeColor = pointColor;
            canvas.StrokeSize = 2f;
            float rad = sel ? 7f : points.Count > 20 ? 3f : 4f;
            canvas.FillCircle(x, y, rad);
            canvas.DrawCircle(x, y, rad);
            if (!valueLabels.Contains(i)) continue;
            canvas.FontColor = pointColor;
            canvas.FontSize = 14;
            canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
            canvas.DrawString(points[i].value!.Value.ToString("0"), x - 20, y - 30, 40, 18, HorizontalAlignment.Center, VerticalAlignment.Center);
            canvas.Font = Microsoft.Maui.Graphics.Font.Default;
        }

        string? lastDate = null;
        foreach (int i in axisLabels.OrderBy(i => i))
        {
            float x = X(i);
            bool sel = i == selIndex;
            canvas.FontColor = sel ? pointColor : C.Body;
            canvas.FontSize = 12;
            canvas.Font = sel ? Microsoft.Maui.Graphics.Font.DefaultBold : Microsoft.Maui.Graphics.Font.Default;
            if (points[i].date != lastDate)   // 날짜는 바뀔 때만(같은 날 측정이 여러 번이면 시각만)
                canvas.DrawString(points[i].date, x - 30, bottom + 14, 60, 16, HorizontalAlignment.Center, VerticalAlignment.Center);
            canvas.DrawString(points[i].time, x - 30, bottom + 32, 60, 16, HorizontalAlignment.Center, VerticalAlignment.Center);
            lastDate = points[i].date;
        }
        canvas.Font = Microsoft.Maui.Graphics.Font.Default;
    }

    const float ValueLabelWidth = 30f, ValueLabelHeight = 18f;   // 값 숫자(최대 3자리, 굵게 14) 한 개가 차지하는 크기
    const float AxisLabelWidth = 52f;                            // "11/18"·"15:39" 한 개가 차지하는 폭 + 여유

    /// <summary>
    /// 겹치지 않는 글자 위치를 고른다. 먼저 꼭 보여 줄 점(must)을 넣고, 나머지 점은 왼쪽부터
    /// 이미 고른 모든 점과 떨어져 있을 때(apart)만 넣는다. 꼭 보여 줄 점끼리도 겹치면 앞쪽(우선순위 높은) 것만 남긴다.
    /// </summary>
    static HashSet<int> PickLabels(IEnumerable<int> candidates, int[] must, Func<int, int, bool> apart)
    {
        var allowed = candidates.ToList();
        var chosen = new HashSet<int>();
        bool Fits(int i) => chosen.All(j => apart(i, j));
        foreach (int i in must)
            if (allowed.Contains(i) && !chosen.Contains(i) && Fits(i)) chosen.Add(i);
        foreach (int i in allowed)
            if (!chosen.Contains(i) && Fits(i)) chosen.Add(i);
        return chosen;
    }
}

/// <summary>기록 탭의 월간 캘린더. 기록이 있는 날은 점, 선택한 날은 청록 사각형.</summary>
public sealed class MonthCalendar : VerticalStackLayout
{
    readonly Label title = Ui.Text("", 17, C.Ink, true);
    readonly Grid days = new() { RowSpacing = 4, ColumnSpacing = 0 };
    readonly Label legend = Ui.Text("", 11, C.Body);
    DateTime month;
    DateTime selected;
    HashSet<DateTime> recordDays = new();
    public event Action<DateTime>? DateSelected;
    /// <summary>[오늘로 돌아가기]를 눌렀을 때(기록 탭이 오늘 기록까지 함께 보여 준다)</summary>
    public event Action? TodayRequested;
    Border? todayButton;
    Label? todayLabel;
    View? todayIcon;
    bool todayEnabled;

    // ── 날짜 고르기 모드(기록 탭 "기간 별 AI리포트 보기", 2026-11-20) ──
    // 날짜를 누를 때마다 고르기/해제(하루씩). 1~2개는 연한 색, AI 리포트가 가능한 3개부터 진한 파란색.
    public const int PickReadyCount = 3;
    bool pickMode;
    readonly SortedSet<DateTime> picked = new();
    /// <summary>고른 날짜가 바뀔 때</summary>
    public event Action? PickedChanged;

    public IReadOnlyCollection<DateTime> Picked => picked;

    public bool PickMode
    {
        get => pickMode;
        set { pickMode = value; picked.Clear(); ApplyCompact(); Render(); }
    }

    // 날짜 고르기 중에는 달력을 조금 낮게(줄 높이·간격 줄이고 안내 줄 숨김) → 아래 AI 해설이 화면에 더 보이게(2026-11-20)
    View? legendRow;
    double RowHeight => pickMode ? 44 : 50;
    double CellSize => pickMode ? 42 : 46;

    /// <summary>
    /// 날짜 칸 너비: 기본 크기(46·42)와 "달력 폭 ÷ 7 − 좌우 2씩" 중 작은 값.
    /// 예전에는 46으로 고정해, 달력 폭이 7 × 46보다 좁은 휴대폰에서 일·토요일 칸이 달력 밖으로 나가 잘렸다.
    /// </summary>
    double CellWidth => days.Width > 0 ? Math.Min(CellSize, Math.Floor(days.Width / 7) - 4) : CellSize;

    void FitCells()
    {
        double w = CellWidth;
        foreach (var child in days.Children)
            if (child is Border cell && Math.Abs(cell.WidthRequest - w) > 0.5) cell.WidthRequest = w;
    }
    void ApplyCompact()
    {
        Spacing = pickMode ? 10 : 14;
        if (legendRow is not null) legendRow.IsVisible = !pickMode;
    }

    /// <summary>날짜를 코드로 고른다(예: 이번 달 전체 선택). 첫 날짜가 있는 달을 보여 준다</summary>
    public void SetPicked(IEnumerable<DateTime> dates)
    {
        picked.Clear();
        foreach (var d in dates) picked.Add(d.Date);
        if (picked.Count > 0) month = new DateTime(picked.Min.Year, picked.Min.Month, 1);
        Render();
        PickedChanged?.Invoke();
    }

    public void ClearPicked()
    {
        picked.Clear();
        Render();
        PickedChanged?.Invoke();
    }

    void TogglePick(DateTime date)
    {
        if (!picked.Remove(date)) picked.Add(date);
        Render();
        PickedChanged?.Invoke();
    }

    public MonthCalendar()
    {
        Spacing = 14;
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) } };
        title.VerticalOptions = LayoutOptions.Center;
        header.Add(title, 0, 0);
        var prev = new ContentView { WidthRequest = 44, HeightRequest = 40, Content = Icons.Get("chevron-left", 24, C.Ink) };
        var next = new ContentView { WidthRequest = 44, HeightRequest = 40, Content = Icons.Get("chevron-right", 24, C.Ink) };
        Ui.OnTap(prev, () => { month = month.AddMonths(-1); Render(); });
        Ui.OnTap(next, () => { month = month.AddMonths(1); Render(); });
        header.Add(prev, 1, 0);
        header.Add(next, 2, 0);
        Add(header);

        var week = new Grid();
        string[] names = { "일", "월", "화", "수", "목", "금", "토" };
        for (int i = 0; i < 7; i++)
        {
            week.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            week.Add(Ui.Text(names[i], 12, C.Body, false, 1.2, TextAlignment.Center), i, 0);
        }
        Add(week);
        for (int i = 0; i < 7; i++) days.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        Add(days);
        // 화면 폭에 맞춰 날짜 칸 너비를 다시 정한다(좁은 휴대폰에서 양 끝 날짜의 파란 칸이 달력 밖으로 잘렸음, 2026-11-26)
        days.SizeChanged += (_, _) => FitCells();
        // 아래 줄: 왼쪽 "● 측정 기록이 있는 날" / 오른쪽 [오늘로 돌아가기](오늘이 아닌 날·달을 볼 때만 보임, 2026-11-26)
        var legendLeft = Ui.H(6, new MShapes.Ellipse { WidthRequest = 5, HeightRequest = 5, Fill = C.Teal, VerticalOptions = LayoutOptions.Center }, legend);
        legendLeft.VerticalOptions = LayoutOptions.Center;
        legend.VerticalOptions = LayoutOptions.Center;
        var legendGrid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        legendGrid.Add(legendLeft, 0, 0);
        todayButton = TodayButton();
        legendGrid.Add(todayButton, 1, 0);
        legendRow = legendGrid;
        Add(legendRow);
        month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        selected = DateTime.Today;
    }

    public DateTime Selected => selected;

    public void Bind(IEnumerable<DateTime> daysWithRecords, DateTime selectedDate, bool hasAnyRecord)
    {
        recordDays = daysWithRecords.Select(d => d.Date).ToHashSet();
        selected = selectedDate.Date;
        month = new DateTime(selected.Year, selected.Month, 1);
        legend.Text = hasAnyRecord ? "측정 기록이 있는 날" : "측정한 날짜에 기록이 표시돼요";
        Render();
    }

    /// <summary>
    /// [오늘로 돌아가기] 알약 버튼. 큰 글씨 모드는 글자를 "오늘" 한 단어로 줄이고 아이콘을 뺀다(자리가 좁고 뜻만 분명하면 되므로).
    /// 화면이 움직이지 않도록 늘 자리에 있고, 이미 오늘을 보고 있으면 회색(눌러도 반응 없음)으로 둔다(2026-11-26).
    /// </summary>
    Border TodayButton()
    {
        View content;
        todayLabel = Ui.Text(LargeText.On ? "오늘" : "오늘로 돌아가기", 13, C.Teal, true, 1.0);
        todayLabel.VerticalOptions = LayoutOptions.Center;
        if (LargeText.On)
        {
            content = todayLabel;
        }
        else
        {
            todayIcon = Icons.Get("refresh", 15, C.Teal);
            content = Ui.H(4, todayIcon, todayLabel);
        }
        content.VerticalOptions = LayoutOptions.Center;
        content.HorizontalOptions = LayoutOptions.Center;
        var pill = new Border
        {
            HeightRequest = LargeText.On ? 40 : 34,
            Padding = new Thickness(LargeText.On ? 16 : 12, 0),
            BackgroundColor = C.Mint,
            Stroke = C.Teal,
            StrokeThickness = 1,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = LargeText.On ? 20 : 17 },
            VerticalOptions = LayoutOptions.Center,
            Content = content,
        };
        SemanticProperties.SetDescription(pill, "오늘 날짜로 돌아가기");
        Ui.OnTap(pill, () => { if (todayEnabled) TodayRequested?.Invoke(); });
        return pill;
    }

    /// <summary>켜짐: 연한 파랑 + 파란 글자 / 꺼짐(이미 오늘): 회색</summary>
    void StyleTodayButton(bool enabled)
    {
        todayEnabled = enabled;
        if (todayButton is null || todayLabel is null) return;
        todayButton.BackgroundColor = enabled ? C.Mint : C.Disabled;
        todayButton.Stroke = enabled ? C.Teal : C.Disabled;
        todayLabel.TextColor = enabled ? C.Teal : C.DisabledText;
        Icons.Tint(todayIcon, enabled ? C.Teal : C.DisabledText);
        SemanticProperties.SetHint(todayButton, enabled ? "" : "지금 오늘 날짜를 보고 있어요");
    }

    void Render()
    {
        title.Text = $"{month:yyyy}년 {month.Month}월";
        if (todayButton is not null)
        {
            var today = DateTime.Today;
            bool onToday = month.Year == today.Year && month.Month == today.Month && selected == today;
            StyleTodayButton(!pickMode && !onToday);   // 자리는 그대로, 오늘이면 회색(기간 고르기 중에는 아래 줄째 숨김)
        }
        days.Children.Clear();
        days.RowDefinitions.Clear();
        int offset = (int)month.DayOfWeek;
        var start = month.AddDays(-offset);
        int weeks = (int)Math.Ceiling((offset + DateTime.DaysInMonth(month.Year, month.Month)) / 7.0);
        for (int w = 0; w < weeks; w++) days.RowDefinitions.Add(new RowDefinition(new GridLength(RowHeight)));
        for (int i = 0; i < weeks * 7; i++)
        {
            var date = start.AddDays(i);
            bool inMonth = date.Month == month.Month;
            // 날짜 고르기 모드: 고른 날이 3개 이상이면 진한 파란색, 1~2개면 연한 색. 보통 모드: 고른 날 하나만 진한 색
            bool isPicked = pickMode && picked.Contains(date);
            bool ready = picked.Count >= PickReadyCount;
            bool isSel = pickMode ? isPicked && ready : date == selected;
            bool isLight = isPicked && !ready;
            bool has = recordDays.Contains(date);
            var number = Ui.Text(date.Day.ToString(), 16, isSel ? Colors.White : (inMonth ? C.Ink : C.Hint), isSel, 1.0, TextAlignment.Center);
            // 점은 기록이 없는 날에도 투명하게 자리를 차지한다 → 모든 날짜 숫자가 같은 높이에 놓인다
            // (예전에는 점을 숨겨 빈 날은 숫자만 가운데로 내려가, 기록 있는 날 숫자가 더 위에 보였음, 2026-11-26)
            var dot = new MShapes.Ellipse { WidthRequest = 5, HeightRequest = 5, Fill = isSel ? Colors.White : C.Teal, Opacity = !has ? 0 : (inMonth || isSel ? 1 : 0.45), HorizontalOptions = LayoutOptions.Center };
            var cell = new Border
            {
                WidthRequest = CellWidth,
                HeightRequest = CellSize,
                HorizontalOptions = LayoutOptions.Center,
                BackgroundColor = isSel ? C.Teal : (isLight && inMonth ? C.Mint : Colors.Transparent),
                StrokeThickness = 0,
                StrokeShape = new MShapes.RoundRectangle { CornerRadius = 12 },
                Content = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { number, dot } },
            };
            // 앞뒤 달의 흐린 날짜도 기록이 있으면 흐린 점을 보여 주고(예: 11월 화면의 12월 1일), 누르면 그 달로 넘어가 고른다(2026-12-01).
            // 예전에는 이번 달 날짜만 점·누르기가 됐다
            Ui.OnTap(cell, () =>
            {
                if (!inMonth) month = new DateTime(date.Year, date.Month, 1);
                if (pickMode) { TogglePick(date); return; }
                selected = date; Render(); DateSelected?.Invoke(date);
            });
            days.Add(cell, i % 7, i / 7);
        }
    }
}
