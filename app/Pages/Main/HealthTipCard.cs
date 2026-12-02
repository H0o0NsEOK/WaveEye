namespace WaveEye.Pages;

/// <summary>
/// 홈 "오늘의 건강 상식" 카드(측정 시작하기 카드와 최근 측정 사이, 2026-11-20).
/// 상식 한 줄 + OX 퀴즈(누르면 정답·설명) + 출처. 내용은 서버(GET /tips/today)가 한국 날짜마다 골라 준다.
///   - 하루에 한 번만 받아 기억해 둔다(홈에 올 때마다 다시 부르지 않음).
///   - 그날 고른 답은 휴대폰에 기억해 두어, 홈을 다시 열어도 정답·설명이 그대로 보인다(다음 날이면 새 퀴즈).
///   - 인터넷이 없거나 서버가 응답하지 않으면 앱에 넣어 둔 측정 요령 상식을 보여 준다(카드가 비지 않게).
/// </summary>
public sealed class HealthTipCard : ContentView
{
    const string AnsweredKey = "home.tip.answered";   // "날짜|상식id|고른 답"

    static TodayTip? cached;     // 오늘 받은 상식(앱이 켜져 있는 동안)
    static bool loading;

    TodayTip? shown;

    // 서버 상식을 못 받을 때 보여 줄 것(서버 목록의 측정 요령과 같은 내용)
    static readonly TodayTip[] Fallback =
    [
        new("", "local-1", "측정 요령", "측정 전 1분 정도 편안히 앉아 쉬면 더 안정된 값을 얻을 수 있다.",
            new("걷다가 바로 측정해도 쉬고 난 뒤와 값이 같다.", "X", "움직인 직후에는 심박과 호흡이 높다. 1분쯤 앉아 쉰 뒤에 재는 것이 좋다."), "WaveEye 측정 안내"),
        new("", "local-2", "측정 요령", "휴대폰을 책상 등에 세워 고정하면 흔들림이 줄어 더 정확해진다.",
            new("휴대폰을 손에 들고 흔들리며 재는 것이 더 정확하다.", "X", "흔들리면 카메라가 몸의 작은 움직임과 색 변화를 읽기 어렵다."), "WaveEye 측정 안내"),
        new("", "local-3", "측정 요령", "얼굴과 상체에 빛이 고르게 비치는 밝은 곳에서 측정하는 것이 좋다.",
            new("얼굴에 그림자가 지면 측정이 어려울 수 있다.", "O", "카메라는 피부색의 아주 작은 변화를 읽기 때문에 빛이 고르게 비칠수록 좋다."), "WaveEye 측정 안내"),
        new("", "local-4", "측정 요령", "카메라는 얼굴 피부색의 아주 작은 변화로 맥박을 읽는다.",
            new("심장이 뛸 때마다 얼굴 피부색이 아주 조금 달라진다.", "O", "피가 흐를 때 피부가 빛을 흡수하는 정도가 미세하게 바뀌고, 카메라가 이를 읽는다."), "WaveEye 측정 안내"),
        new("", "local-5", "측정 요령", "측정하는 30초 동안은 평소처럼 편하게 숨 쉬는 것이 좋다.",
            new("측정 중에는 일부러 숨을 참는 것이 좋다.", "X", "숨을 참으면 평소 호흡을 잴 수 없다. 평소처럼 편하게 숨 쉬면 된다."), "WaveEye 측정 안내"),
    ];

    static string Today => DateTime.Now.ToString("yyyy-MM-dd");   // 휴대폰 시간(한국 사용 기준)

    public HealthTipCard()
    {
        Show(cached ?? LocalTip());
    }

    /// <summary>홈이 보일 때 부른다. 오늘 상식을 아직 안 받았으면 서버에서 받는다.</summary>
    public async void Refresh()
    {
        if (cached is { } c && c.Date == Today) { if (shown?.Id != c.Id) Show(c); return; }
        if (!AppConfig.UseServer || loading) return;
        loading = true;
        try
        {
            cached = await ApiClient.GetTodayTipAsync();
            Show(cached);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"today tip failed: {(ex as ApiException)?.Code ?? ex.GetType().Name}");
            if (shown is null || shown.Id.StartsWith("local-")) Show(LocalTip());
        }
        finally { loading = false; }
    }

    static TodayTip LocalTip() => Fallback[DateTime.Today.DayOfYear % Fallback.Length] with { Date = Today };

    void Show(TodayTip tip)
    {
        shown = tip;
        string? picked = SavedAnswer(tip);

        var title = Ui.H(8, Icons.Get("sparkle", 18, C.Teal), Ui.Text("오늘의 건강 상식", 14, C.Ink, true));
        var topic = new Border
        {
            BackgroundColor = C.Mint, StrokeThickness = 0, Padding = new Thickness(10, 3),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center,
            Content = Ui.Text(tip.Topic, 11, C.Teal, true),
        };
        var head = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        head.Add(title, 0, 0);
        head.Add(topic, 1, 0);

        var quiz = new ContentView();
        Content = Ui.Card(Ui.V(0,
                head, Ui.Gap(10),
                Ui.Text(tip.Tip, 14, C.Ink, false, 1.5), Ui.Gap(12),
                Ui.Divider(), Ui.Gap(12),
                Ui.Text("Q. " + tip.Quiz.Question, 13, C.Ink, true, 1.45), Ui.Gap(10),
                quiz, Ui.Gap(10),
                Ui.Caption("출처: " + tip.Source)),
            C.Surface, C.Line, 20, new Thickness(18, 16));

        quiz.Content = picked is null ? Choices(tip, quiz) : Result(tip, picked);
    }

    View Choices(TodayTip tip, ContentView host)
    {
        var grid = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 10 };
        grid.Add(Choice("O", tip, host), 0, 0);
        grid.Add(Choice("X", tip, host), 1, 0);
        return grid;
    }

    View Choice(string answer, TodayTip tip, ContentView host)
    {
        var b = new ActionButton(answer, false, null, 44);
        b.OnClick(() =>
        {
            SaveAnswer(tip, answer);
            host.Content = Result(tip, answer);
        });
        SemanticProperties.SetDescription(b, answer == "O" ? "맞다(O)" : "아니다(X)");
        return b;
    }

    static View Result(TodayTip tip, string picked)
    {
        bool right = picked == tip.Quiz.Answer;
        var mark = Ui.H(8,
            Icons.Get(right ? "check-circle" : "info", 18, right ? C.Teal : C.Amber),
            // 2026-12-02 사용자 요청: 정답이면 "정답입니다!"만, 오답이면 답을 함께 알려 준다(말투 '~다')
            Ui.Text(right ? "정답입니다!" : $"오답입니다. 답은 {tip.Quiz.Answer}입니다.", 13, right ? C.Teal : C.Amber, true));
        return Ui.Card(Ui.V(6, mark, Ui.Text(tip.Quiz.Explanation, 13, C.Body, false, 1.5)),
            C.InfoBg, Colors.Transparent, 14, new Thickness(14, 12));
    }

    static string? SavedAnswer(TodayTip tip)
    {
        try
        {
            var parts = (Preferences.Default.Get<string?>(AnsweredKey, null) ?? "").Split('|');
            return parts.Length == 3 && parts[0] == tip.Date && parts[1] == tip.Id ? parts[2] : null;
        }
        catch { return null; }
    }

    static void SaveAnswer(TodayTip tip, string answer)
    {
        try { Preferences.Default.Set(AnsweredKey, $"{tip.Date}|{tip.Id}|{answer}"); } catch { }
    }
}
