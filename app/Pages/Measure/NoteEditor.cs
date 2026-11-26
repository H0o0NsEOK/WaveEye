using WaveEye.Analysis;

namespace WaveEye.Pages;

/// <summary>
/// 측정 메모 고르기(2026-11-25): 지금 상황 태그(여러 개) + 컨디션 5단계. 결과 화면과 기록 상세가 같이 쓴다.
///   - 상황 칩 6개(운동 후·커피·잠 부족·긴장·식사 후·편히 쉰 뒤)는 3개씩 2줄, 누를 때마다 켜고 끈다(여러 개 가능).
///   - 컨디션은 한 줄에 5칸(아주 나쁨~아주 좋음), 하나만 고르고 같은 칸을 다시 누르면 해제.
///   - 아무것도 고르지 않아도 된다(측정 저장은 그대로). 고른 값은 저장 버튼을 누를 때 서버로 보낸다(이 화면 부품은 저장하지 않음).
///   - 고를 때마다 아래에 "같은 메모를 고른 예전 측정의 평균"을 한 줄씩 보여 준다(Widgets.NoteFeedbackView, 서버 호출 없음).
/// 코드·화면 이름은 shared MeasurementNote 한 곳에서 가져온다(서버 허용 값과 같은지 백엔드 테스트가 확인).
/// </summary>
public sealed class NoteEditor : ContentView
{
    readonly MeasurementRecord record;
    readonly List<(ChoiceChip chip, string code)> tagChips = new();
    readonly List<(Border pill, Label label, int value)> conditionPills = new();
    readonly ContentView feedback = new();
    readonly HashSet<string> tags = new(StringComparer.Ordinal);
    int? condition;

    /// <summary>고른 것이 바뀔 때마다(기록 상세의 [메모 저장] 버튼 켜기 등)</summary>
    public event Action? Changed;

    /// <summary>고른 상황 태그(화면 순서)</summary>
    public IReadOnlyList<string> SelectedTags => MeasurementNote.Normalize(tags);

    /// <summary>고른 컨디션(1~5) 또는 null</summary>
    public int? Condition => condition;

    /// <summary>하나라도 골랐는지</summary>
    public bool HasSelection => tags.Count > 0 || condition is not null;

    /// <param name="title">카드 제목(결과 화면: "지금 상태를 남겨 보세요", 기록 상세: "측정 메모")</param>
    /// <param name="footer">카드 아래쪽에 붙일 것(기록 상세의 [메모 저장] 줄). 없으면 null</param>
    public NoteEditor(MeasurementRecord record, string title, View? footer = null)
    {
        this.record = record;
        foreach (var t in MeasurementNote.Normalize(record.Tags)) tags.Add(t);
        condition = record.Condition;

        // ── 상황(여러 개): 3칸 × 2줄
        var tagGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (int c = 0; c < 3; c++) tagGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        tagGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        tagGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int i = 0; i < MeasurementNote.Tags.Length; i++)
        {
            var info = MeasurementNote.Tags[i];
            var chip = new ChoiceChip(info.Label) { HeightRequest = LargeText.Height(38), Selected = tags.Contains(info.Code) };
            chip.Tapped += (_, _) =>
            {
                if (!tags.Remove(info.Code)) tags.Add(info.Code);
                chip.Selected = tags.Contains(info.Code);
                SemanticProperties.SetDescription(chip, $"{info.Label} {(chip.Selected ? "선택됨" : "선택 안 됨")}");
                OnChanged();
            };
            SemanticProperties.SetDescription(chip, $"{info.Label} {(chip.Selected ? "선택됨" : "선택 안 됨")}");
            tagGrid.Add(chip, i % 3, i / 3);
            tagChips.Add((chip, info.Code));
        }

        // ── 컨디션(하나): 5칸 한 줄
        var condGrid = new Grid { ColumnSpacing = 6 };
        for (int v = MeasurementNote.ConditionMin; v <= MeasurementNote.ConditionMax; v++)
        {
            condGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            int value = v;
            // 큰 글씨 모드: "아주 나쁨"·"아주 좋음"이 두 줄이 되므로 칸을 높이고 줄 간격을 줄여 아래가 잘리지 않게(2026-11-26)
            var label = Ui.Text(MeasurementNote.ConditionLabel(value), 12, C.Ink, false, LargeText.On ? 1.05 : 1.15, TextAlignment.Center);
            label.VerticalTextAlignment = TextAlignment.Center;
            label.LineBreakMode = LineBreakMode.WordWrap;
            var pill = new Border
            {
                HeightRequest = LargeText.On ? 60 : 44,
                Padding = new Thickness(2, 0),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                Content = label,
            };
            Ui.OnTap(pill, () =>
            {
                condition = condition == value ? null : value;   // 같은 칸을 다시 누르면 해제
                StyleConditions();
                OnChanged();
            });
            condGrid.Add(pill, value - 1, 0);
            conditionPills.Add((pill, label, value));
        }
        StyleConditions();

        var stack = Ui.V(0,
            Ui.H(8, Icons.Get("bookmark-plus", 20, C.Teal), Ui.Text(title, LargeText.On ? 17 : 15, C.Ink, true)),   // 큰 글씨 모드는 제목을 조금 더(15+4 → 17+4)
            Ui.Gap(4),
            Ui.Text("고르지 않아도 저장돼요. 기록이 쌓이면 상황별로 비교해 드려요.", 12, C.Body, false, 1.4),
            Ui.Gap(12), Ui.Text("지금 상황 (여러 개 선택)", 12, C.Body, true), Ui.Gap(8), tagGrid,
            Ui.Gap(12), Ui.Text("컨디션", 12, C.Body, true), Ui.Gap(8), condGrid,
            feedback);
        if (footer is not null) { stack.Add(Ui.Gap(12)); stack.Add(footer); }
        Content = Ui.Card(stack, C.Surface, C.Line, 20, new Thickness(18, 16));
        RenderFeedback();
    }

    /// <summary>
    /// 저장된 측정 메모를 보기만 하는 카드(저장 완료 화면, 2026-11-25). 고칠 수 없고, 메모가 없으면 null.
    /// 고른 상황은 배지로, 컨디션은 오른쪽 위 배지로 보여 준다.
    /// </summary>
    public static View? Summary(MeasurementRecord r)
    {
        if (!r.HasNote) return null;
        var head = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 8 };
        head.Add(Ui.H(8, Icons.Get("bookmark-check", 20, C.Teal), Ui.Text("오늘의 상태", 15, C.Ink, true)), 0, 0);
        if (r.Condition is { } cond and >= MeasurementNote.ConditionMin and <= MeasurementNote.ConditionMax)
        {
            var badge = Ui.Badge($"컨디션 {MeasurementNote.ConditionLabel(cond)}", C.Teal, C.Mint);
            badge.VerticalOptions = LayoutOptions.Center;
            head.Add(badge, 1, 0);
        }

        var stack = Ui.V(0, head);
        var tags = MeasurementNote.Normalize(r.Tags);
        if (tags.Count > 0)
        {
            var flow = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Direction = Microsoft.Maui.Layouts.FlexDirection.Row };
            foreach (var code in tags)
            {
                var chip = new Border
                {
                    BackgroundColor = C.Bg, Stroke = C.Line, StrokeThickness = 1, Padding = new Thickness(12, 6),
                    Margin = new Thickness(0, 0, 6, 6),
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                    Content = Ui.Text(MeasurementNote.TagLabel(code), 13, C.Ink),
                };
                flow.Children.Add(chip);
            }
            stack.Add(Ui.Gap(12));
            stack.Add(flow);
        }
        else
        {
            stack.Add(Ui.Gap(8));
            stack.Add(Ui.Text("고른 상황은 없어요", 12, C.Body));
        }
        stack.Add(Ui.Gap(4));
        stack.Add(Ui.Caption("측정 결과 화면에서 고른 내용이에요. 기록 상세에서 고칠 수 있어요."));
        var card = Ui.Card(stack, C.Surface, C.Line, 20, new Thickness(18, 16, 18, 14));
        SemanticProperties.SetDescription(card, "오늘의 상태: "
            + string.Join(", ", tags.Select(MeasurementNote.TagLabel))
            + (r.Condition is { } c2 and >= 1 and <= 5 ? $", 컨디션 {MeasurementNote.ConditionLabel(c2)}" : ""));
        return card;
    }

    /// <summary>처음 값과 다른지(기록 상세: 바꾼 게 있을 때만 [메모 저장]을 켠다)</summary>
    public bool DiffersFrom(MeasurementRecord r) =>
        !SelectedTags.SequenceEqual(MeasurementNote.Normalize(r.Tags)) || condition != r.Condition;

    void OnChanged()
    {
        RenderFeedback();
        Changed?.Invoke();
    }

    void StyleConditions()
    {
        foreach (var (pill, label, value) in conditionPills)
        {
            bool on = condition == value;
            pill.BackgroundColor = on ? C.Mint : C.Surface;
            pill.Stroke = on ? C.Teal : C.Line;
            pill.StrokeThickness = on ? 1.2 : 1;
            label.TextColor = on ? C.Teal : C.Ink;
            label.FontAttributes = on ? FontAttributes.Bold : FontAttributes.None;
            SemanticProperties.SetDescription(pill, $"컨디션 {MeasurementNote.ConditionLabel(value)} {(on ? "선택됨" : "선택 안 됨")}");
        }
    }

    /// <summary>바로 피드백(고른 것이 없으면 자리째 비운다)</summary>
    void RenderFeedback()
    {
        View? view = null;
        try { view = Widgets.NoteFeedbackView(record, SelectedTags, condition); }
        catch (Exception ex) { AppLog.Info($"note feedback failed: {ex.Message}"); }
        feedback.Content = view is null ? null : Ui.V(0, Ui.Gap(12), Ui.Divider(), Ui.Gap(10), view);
        feedback.IsVisible = view is not null;
    }
}
