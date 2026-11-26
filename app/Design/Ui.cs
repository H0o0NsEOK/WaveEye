using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>피그마 화면에 반복되는 텍스트·카드·버튼 등 공통 부품.</summary>
public static class Ui
{
    // ───────── 텍스트 ─────────
    /// <summary>앱 공통 글자. 큰 글씨 모드가 켜져 있으면 저절로 커진다(LargeText.Size).</summary>
    public static Label Text(string text, double size = 13, Color? color = null, bool bold = false,
                             double lineHeight = 1.3, TextAlignment align = TextAlignment.Start)
        => new()
        {
            Text = text,
            FontSize = LargeText.Size(size),
            TextColor = color ?? C.Ink,
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            LineHeight = lineHeight,
            HorizontalTextAlignment = align,
            LineBreakMode = LineBreakMode.WordWrap,
        };

    /// <summary>화면 큰 제목(피그마 24~27).</summary>
    public static Label Title(string text, double size = 24) => Text(text, size, C.Ink, true, 1.25);
    /// <summary>제목 위 작은 청록 문구(예: "01 / 환경 확인").</summary>
    public static Label Eyebrow(string text) => Text(text, 11, C.Teal, true);
    public static Label Body(string text, double size = 13) => Text(text, size, C.Body, false, 1.45);
    public static Label Caption(string text, TextAlignment align = TextAlignment.Start) => Text(text, 11, C.Body, false, 1.45, align);
    public static Label Section(string text) => Text(text, 17, C.Ink, true);

    // ───────── 레이아웃 ─────────
    public static VerticalStackLayout V(double spacing, params IView[] children)
    {
        var v = new VerticalStackLayout { Spacing = spacing };
        foreach (var c in children) v.Add(c);
        return v;
    }

    public static HorizontalStackLayout H(double spacing, params IView[] children)
    {
        var h = new HorizontalStackLayout { Spacing = spacing };
        foreach (var c in children) h.Add(c);
        return h;
    }

    /// <summary>
    /// [아이콘] 글자 한 줄. 글자가 길면 다음 줄로 넘어간다.
    /// (H()는 가로 폭 제한이 없어 긴 글자가 화면 오른쪽에서 잘린다 — 2026-11-18 측정 준비 안내 카드에서 확인)
    /// </summary>
    public static Grid IconLine(View icon, Label text, double spacing = 10)
    {
        var g = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = spacing };
        icon.VerticalOptions = LayoutOptions.Start;
        text.LineBreakMode = LineBreakMode.WordWrap;
        g.Add(icon, 0, 0);
        g.Add(text, 1, 0);
        return g;
    }

    public static Grid Columns(double spacing, params View[] children)
    {
        var g = new Grid { ColumnSpacing = spacing };
        for (int i = 0; i < children.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            g.Add(children[i], i, 0);
        }
        return g;
    }

    public static BoxView Gap(double height) => new() { HeightRequest = height, Color = Colors.Transparent };

    public static BoxView Divider() => new() { HeightRequest = 1, Color = C.Line };

    // ───────── 카드 ─────────
    public static Border Card(View content, Color? bg = null, Color? stroke = null, double radius = 20, Thickness? padding = null)
    {
        var strokeColor = stroke ?? C.Line;
        return new Border
        {
            Content = content,
            BackgroundColor = bg ?? C.Surface,
            Stroke = strokeColor,
            StrokeThickness = strokeColor == Colors.Transparent ? 0 : 1,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = radius },
            Padding = padding ?? new Thickness(20),
        };
    }

    /// <summary>주의(주황) 카드. 제목 아이콘 + 제목 + 본문 + 선택 버튼.</summary>
    public static Border AmberCard(string icon, string title, string body, View? actions = null)
    {
        var stack = V(6,
            H(8, Icons.Get(icon, 20, C.Amber), Text(title, 14, C.Amber, true)),
            Text(body, 12, C.Body, false, 1.5));
        if (actions != null) { stack.Add(Gap(6)); stack.Add(actions); }
        return Card(stack, C.AmberBg, C.AmberLine, 18, new Thickness(18, 16));
    }

    /// <summary>청록 아이콘 + 제목 + 본문의 흰 카드(예: "측정할 준비가 되었어요").</summary>
    public static Border StatusCard(string icon, string title, string body, Color? bg = null, Color? stroke = null)
        => Card(V(6,
                H(8, Icons.Get(icon, 20, C.Teal), Text(title, 14, C.Teal, true)),
                Text(body, 12, C.Body, false, 1.5)),
            bg ?? C.Surface, stroke ?? C.Line, 18, new Thickness(18, 16));

    /// <summary>민트 배경의 안내 박스.</summary>
    public static Border MintNote(string text)
        => Card(Text(text, 12, C.Teal, false, 1.5), C.Mint, Colors.Transparent, 14, new Thickness(16, 14));

    /// <summary>작은 배지(예: "양호", "확인 필요").</summary>
    public static Border Badge(string text, Color fg, Color bg)
        => new()
        {
            Content = Text(text, 11, fg, true),
            BackgroundColor = bg,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(10, 4),
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.End,
        };

    /// <summary>원형/사각 배경 위 아이콘(예: 저장 완료 체크).</summary>
    public static Border IconBadge(string icon, double box, double iconSize, Color iconColor, Color bg, double radius)
        => new()
        {
            WidthRequest = box,
            HeightRequest = box,
            BackgroundColor = bg,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = radius },
            Content = Icons.Get(icon, iconSize, iconColor),
        };

    /// <summary>점 + 상태 텍스트(예: "● 측정 완료").</summary>
    public static HorizontalStackLayout StatusDot(string text, Color color)
        => H(6, new MShapes.Ellipse { WidthRequest = 6, HeightRequest = 6, Fill = color, VerticalOptions = LayoutOptions.Center },
                Text(text, 11, color, true));

    // ───────── 상호작용 ─────────
    public static void OnTap(View view, Action action)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => action();
        view.GestureRecognizers.Add(tap);
    }

    /// <summary>가운데 정렬된 텍스트 링크(예: "나중에", "로그아웃").</summary>
    public static Label Link(string text, Action action, Color? color = null, double size = 14, bool bold = false)
    {
        var label = Text(text, size, color ?? C.Body, bold, 1.2, TextAlignment.Center);
        label.Padding = new Thickness(0, 10);
        Ui.OnTap(label, action);
        return label;
    }

    /// <summary>"계정이 없으신가요? 회원가입"처럼 일부만 강조된 링크.</summary>
    public static Label SplitLink(string lead, string action, Action onTap)
    {
        var fs = new FormattedString();
        fs.Spans.Add(new Span { Text = lead + " ", TextColor = C.Body, FontSize = LargeText.Size(14) });
        fs.Spans.Add(new Span { Text = action, TextColor = C.Body, FontSize = LargeText.Size(14), FontAttributes = FontAttributes.Bold });
        var label = new Label { FormattedText = fs, HorizontalTextAlignment = TextAlignment.Center, Padding = new Thickness(0, 10) };
        Ui.OnTap(label, onTap);
        return label;
    }

    /// <summary>"추이 분석 >"처럼 청록 텍스트 + 화살표.</summary>
    public static View ArrowLink(string text, Action action, double size = 13)
    {
        var row = H(2, Text(text, size, C.Teal, true), Icons.Get("chevron-right", 18, C.Teal));
        row.VerticalOptions = LayoutOptions.Center;
        row.Padding = new Thickness(6, 8);
        Ui.OnTap(row, action);
        return row;
    }

    /// <summary>상단 바: 뒤로 + 가운데 제목 + 오른쪽 선택 요소.</summary>
    public static Grid TopBar(string title, Action? onBack, View? right = null)
    {
        var g = new Grid
        {
            HeightRequest = 56,
            Padding = new Thickness(12, 0),
            ColumnDefinitions = { new ColumnDefinition(new GridLength(48)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        var titleLabel = Text(title, 17, C.Ink, true, 1.2, TextAlignment.Center);
        titleLabel.VerticalOptions = LayoutOptions.Center;
        g.Add(titleLabel, 0, 0);
        Grid.SetColumnSpan(titleLabel, 3);
        if (onBack != null)
        {
            var back = new ContentView { WidthRequest = 44, HeightRequest = 44, Content = Icons.Get("chevron-left", 24, C.Ink) };
            SemanticProperties.SetDescription(back, "뒤로");
            OnTap(back, onBack);
            g.Add(back, 0, 0);
        }
        if (right != null)
        {
            right.HorizontalOptions = LayoutOptions.End;
            right.VerticalOptions = LayoutOptions.Center;
            g.Add(right, 2, 0);
        }
        return g;
    }

    /// <summary>
    /// 앱 대표 이미지(앱 아이콘)를 화면에 표시한다. 별도 그림·파일 없이 아이콘 원본 하나를 재사용한다.
    /// "waveeye_logo.png"는 WaveEye.csproj의 MauiSplashScreen(Link)이 appicon.png로 만드는 이미지라,
    /// 앱 아이콘·시작 화면·이 로고가 모두 같은 파일에서 나온다.
    /// appicon.png는 둥근 사각형이 캔버스의 66%를 차지하므로(휴대폰 아이콘 모양 자르기 여유),
    /// 이미지를 그만큼 크게 놓고 바깥 투명 여백을 음수 여백으로 상쇄해 사각형이 box 크기로 보이게 한다.
    /// </summary>
    public static View LogoMark(double box = 40)
    {
        const double plateRatio = 0.66;
        double size = box / plateRatio, pad = (size - box) / 2;
        var image = new Image
        {
            Source = AppLogoImage,
            WidthRequest = size,
            HeightRequest = size,
            Margin = new Thickness(-pad),
            Aspect = Aspect.AspectFit,
            InputTransparent = true,
        };
        SemanticProperties.SetDescription(image, "WaveEye");
        return image;
    }

    /// <summary>앱 대표 이미지의 리소스 이름 (WaveEye.csproj의 MauiSplashScreen Link와 같아야 함)</summary>
    public const string AppLogoImage = "waveeye_logo.png";

    public static View Logo(double box = 40, double fontSize = 23)
    {
        var name = Text("WaveEye", fontSize, C.Ink, true);
        name.FontSize = fontSize;   // 로고 글자는 큰 글씨 모드에서도 그대로(홈 머리말에 큰 글씨 스위치가 함께 들어가도록)
        var row = H(10, LogoMark(box), name);
        row.VerticalOptions = LayoutOptions.Center;
        ((Label)row.Children[1]).VerticalOptions = LayoutOptions.Center;
        AddHiddenTestEntry(row);
        return row;
    }

    /// <summary>
    /// 로고를 3초 안에 7번 누르면 숨은 "서버 분석 측정" 흐름(영상 녹화 → 업로드 → 분석 서버)을 연다.
    /// 홈의 측정 버튼은 기기 안 실시간 측정을 쓰므로, 서버 분석 결과와 비교해 볼 때 이 입구를 쓴다.
    /// 서버에 측정을 만들어야 하므로 로그인한 상태에서만 열린다.
    /// </summary>
    static void AddHiddenTestEntry(View logo)
    {
        var taps = new Queue<DateTime>();
        OnTap(logo, () =>
        {
            var now = DateTime.UtcNow;
            taps.Enqueue(now);
            while (taps.Count > 0 && now - taps.Peek() > TimeSpan.FromSeconds(3)) taps.Dequeue();
            if (taps.Count < 7) return;
            taps.Clear();
            if (!AppServices.Auth.IsSignedIn) return;
            _ = MeasureFlow.StartAsync(useServer: true);
        });
    }

    /// <summary>
    /// 기본 화면 골격: [상단 바] + [스크롤 본문] + [하단 고정 버튼 영역].
    /// </summary>
    public static Grid Screen(View? top, View content, View? bottom, Thickness? contentPadding = null)
    {
        var grid = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
            BackgroundColor = C.Bg,
        };
        if (top != null) grid.Add(top, 0, 0);
        var scroll = new ScrollView
        {
            Content = new ContentView { Content = content, Padding = contentPadding ?? new Thickness(Space.Side, 8, Space.Side, 24) },
        };
        grid.Add(scroll, 0, 1);
        if (bottom != null)
        {
            var area = new ContentView { Content = bottom, Padding = new Thickness(Space.Side, 8, Space.Side, 16), BackgroundColor = C.Bg };
            grid.Add(area, 0, 2);
        }
        return grid;
    }

    /// <summary>"웰니스용 추정치…" 같은 하단 작은 안내문.</summary>
    public static Label FootNote(string text) => Text(text, 11, C.Body, false, 1.4, TextAlignment.Center);
}

/// <summary>
/// 피그마 버튼. Primary(청록 채움) / Secondary(흰 바탕 + 회색 테두리 + 청록 글자) / 비활성(회색).
/// MAUI Button은 아이콘 벡터를 넣기 어려워 Border로 직접 구성한다.
/// </summary>
public class ActionButton : Border
{
    readonly Label label;
    readonly View? icon;
    readonly bool primary;
    bool danger;
    bool enabled = true;

    public event EventHandler? Clicked;

    public ActionButton(string text, bool primary = true, string? iconName = null, double height = 54)
    {
        this.primary = primary;
        HeightRequest = LargeText.Height(height);
        StrokeShape = new MShapes.RoundRectangle { CornerRadius = 16 };
        label = new Label
        {
            Text = text,
            FontSize = LargeText.Size(16),
            FontAttributes = FontAttributes.Bold,
            VerticalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        var row = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        if (iconName != null)
        {
            icon = Icons.Get(iconName, 22, primary ? Colors.White : C.Teal);
            row.Add(icon);
        }
        row.Add(label);
        Content = row;
        SemanticProperties.SetDescription(this, text);
        Ui.OnTap(this, () => { if (enabled) Clicked?.Invoke(this, EventArgs.Empty); });
        Apply();
    }

    public ActionButton OnClick(Action action) { Clicked += (_, _) => action(); return this; }

    public bool Enabled { get => enabled; set { enabled = value; Apply(); } }

    /// <summary>되돌릴 수 없는 동작(탈퇴 등)의 확인 버튼: 빨간 채움.</summary>
    public ActionButton AsDanger() { danger = true; Apply(); return this; }

    public string Text { get => label.Text; set { label.Text = value; SemanticProperties.SetDescription(this, value); } }

    void Apply()
    {
        if (!enabled)
        {
            BackgroundColor = C.Disabled; Stroke = C.Disabled; StrokeThickness = 0;
            label.TextColor = C.DisabledText; Icons.Tint(icon, C.DisabledText);
        }
        else if (primary)
        {
            var fill = danger ? C.Error : C.Teal;
            BackgroundColor = fill; Stroke = fill; StrokeThickness = 0;
            label.TextColor = Colors.White; Icons.Tint(icon, Colors.White);
        }
        else
        {
            BackgroundColor = C.Surface; Stroke = C.Line; StrokeThickness = 1;
            label.TextColor = C.Teal; Icons.Tint(icon, C.Teal);
        }
    }
}

/// <summary>선택형 칩(연령대·성별). 선택 시 청록 테두리 + 민트 배경.</summary>
public class ChoiceChip : Border
{
    readonly Label label;
    bool selected;
    public string Value { get; }
    public event EventHandler? Tapped;

    public ChoiceChip(string text)
    {
        Value = text;
        HeightRequest = LargeText.Height(44);
        StrokeShape = new MShapes.RoundRectangle { CornerRadius = 12 };
        label = new Label { Text = text, FontSize = LargeText.Size(14), HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center };
        Content = label;
        Ui.OnTap(this, () => Tapped?.Invoke(this, EventArgs.Empty));
        Apply();
    }

    public bool Selected { get => selected; set { selected = value; Apply(); } }

    void Apply()
    {
        BackgroundColor = selected ? C.Mint : C.Surface;
        Stroke = selected ? C.Teal : C.Line;
        StrokeThickness = selected ? 1.2 : 1;
        label.TextColor = selected ? C.Teal : C.Ink;
        label.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
    }

    /// <summary>칩 목록을 한 줄 3개씩 배치하고 단일 선택 그룹으로 묶는다.</summary>
    public static (Grid grid, List<ChoiceChip> chips) Group(IEnumerable<string> values, int columns, string? selectedValue, Action<string?> onChanged)
    {
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (int c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var chips = new List<ChoiceChip>();
        int i = 0;
        foreach (var v in values)
        {
            var chip = new ChoiceChip(v) { Selected = v == selectedValue };
            chip.Tapped += (_, _) =>
            {
                var turnOn = !chip.Selected;
                foreach (var other in chips) other.Selected = false;
                chip.Selected = turnOn;
                onChanged(turnOn ? chip.Value : null);
            };
            if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Add(chip, i % columns, i / columns);
            chips.Add(chip);
            i++;
        }
        return (grid, chips);
    }
}

/// <summary>일간/주간/월간 같은 세그먼트 컨트롤.</summary>
public class Segmented : Border
{
    readonly List<(Border pill, Label label)> items = new();
    public int Index { get; private set; }
    public event EventHandler<int>? Changed;

    public Segmented(params string[] labels)
    {
        BackgroundColor = C.Segment;
        StrokeThickness = 0;
        StrokeShape = new MShapes.RoundRectangle { CornerRadius = 14 };
        Padding = 4;
        HeightRequest = LargeText.Height(48);
        var grid = new Grid { ColumnSpacing = 4 };
        for (int i = 0; i < labels.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var label = new Label { Text = labels[i], FontSize = LargeText.Size(15), HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center };
            var pill = new Border { Content = label, StrokeThickness = 0, StrokeShape = new MShapes.RoundRectangle { CornerRadius = 11 } };
            int idx = i;
            Ui.OnTap(pill, () => Select(idx, true));
            grid.Add(pill, i, 0);
            items.Add((pill, label));
        }
        Content = grid;
        Select(0, false);
    }

    public void Select(int index, bool notify)
    {
        Index = index;
        for (int i = 0; i < items.Count; i++)
        {
            bool on = i == index;
            items[i].pill.BackgroundColor = on ? C.Surface : Colors.Transparent;
            items[i].label.TextColor = on ? C.Teal : C.Body;
            items[i].label.FontAttributes = on ? FontAttributes.Bold : FontAttributes.None;
        }
        if (notify) Changed?.Invoke(this, index);
    }
}

/// <summary>둥근 테두리의 입력칸(+ 오른쪽 아이콘). 오류 상태는 빨간 테두리.</summary>
public class InputField : VerticalStackLayout
{
    public Entry Entry { get; }
    readonly Border box;
    readonly Label helper;
    readonly HorizontalStackLayout errorRow;
    readonly Label errorText;
    readonly ContentView trailing = new() { WidthRequest = 28, HeightRequest = 28, VerticalOptions = LayoutOptions.Center };
    readonly string helperText;
    bool reveal;

    public InputField(string labelText, string placeholder, string helperText, bool isPassword = false, Keyboard? keyboard = null)
    {
        this.helperText = helperText;
        Spacing = 8;
        Entry = new Entry
        {
            Placeholder = placeholder,
            PlaceholderColor = C.Hint,
            TextColor = C.Ink,
            FontSize = LargeText.Size(15),
            IsPassword = isPassword,
            Keyboard = keyboard ?? Keyboard.Default,
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
        };
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
        row.Add(Entry, 0, 0);
        row.Add(trailing, 1, 0);
        box = new Border
        {
            Content = row,
            HeightRequest = LargeText.Height(56),
            BackgroundColor = C.Surface,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(18, 0, 14, 0),
        };
        helper = Ui.Caption(helperText);
        errorText = Ui.Text("", 12, C.Error);
        errorRow = Ui.H(6, Icons.Get("alert", 16, C.Error), errorText);
        errorRow.IsVisible = false;
        Add(Ui.Text(labelText, 13, C.Ink, true));
        Add(box);
        Add(helper);
        Add(errorRow);
        if (isPassword)
        {
            SetTrailing("eye");
            Ui.OnTap(trailing, () =>
            {
                reveal = !reveal;
                Entry.IsPassword = !reveal;
                SetTrailing(reveal ? "eye-off" : "eye");
            });
        }
        SetState(FieldState.Normal);
    }

    public string Value => (Entry.Text ?? string.Empty).Trim();

    public void SetTrailing(string? icon, Color? color = null)
        => trailing.Content = icon == null ? null : Icons.Get(icon, 24, color ?? C.Body);

    public void SetState(FieldState state, string? error = null)
    {
        box.Stroke = state switch { FieldState.Error => C.Error, FieldState.Valid => C.Teal, _ => C.Line };
        box.StrokeThickness = state == FieldState.Normal ? 1 : 1.4;
        errorRow.IsVisible = state == FieldState.Error && !string.IsNullOrEmpty(error);
        errorText.Text = error ?? string.Empty;
        helper.IsVisible = !errorRow.IsVisible && !string.IsNullOrEmpty(helperText);
    }
}

public enum FieldState { Normal, Valid, Error }

/// <summary>네모 체크박스 + 문구 + "내용 보기".</summary>
public class AgreeRow : Grid
{
    readonly Border box;
    bool isChecked;
    public event EventHandler? Changed;

    public AgreeRow(string text, Action onViewTerms)
    {
        ColumnDefinitions = new ColumnDefinitionCollection { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) };
        ColumnSpacing = 14;
        // 큰 글씨 모드에서는 문구가 두 줄이 될 수 있어 높이를 고정하지 않고 최소 높이만 둔다
        if (LargeText.On) MinimumHeightRequest = 48; else HeightRequest = 48;
        box = new Border { WidthRequest = 24, HeightRequest = 24, StrokeShape = new MShapes.RoundRectangle { CornerRadius = 6 }, VerticalOptions = LayoutOptions.Center };
        var label = Ui.Text(text, 14, C.Ink);
        label.VerticalOptions = LayoutOptions.Center;
        var view = new Label { Text = "내용 보기", FontSize = LargeText.Size(13), TextColor = C.Body, TextDecorations = TextDecorations.Underline, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(6, 8) };
        Ui.OnTap(view, onViewTerms);
        var hit = new ContentView { Content = Ui.H(14, box, label) };
        Ui.OnTap(hit, () => Checked = !Checked);
        this.Add(hit, 0, 0);
        Grid.SetColumnSpan(hit, 2);
        this.Add(view, 2, 0);
        Apply(false);
    }

    public bool Checked { get => isChecked; set { isChecked = value; Apply(false); Changed?.Invoke(this, EventArgs.Empty); } }

    public void ShowError(bool error) => Apply(error);

    void Apply(bool error)
    {
        box.BackgroundColor = isChecked ? C.Teal : C.Surface;
        box.Stroke = error && !isChecked ? C.Error : (isChecked ? C.Teal : C.Line);
        box.StrokeThickness = 1.4;
        box.Content = isChecked ? Icons.Get("check", 16, Colors.White, 2.6) : null;
    }
}
