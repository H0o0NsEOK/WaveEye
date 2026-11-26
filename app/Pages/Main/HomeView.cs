namespace WaveEye.Pages;

/// <summary>[피그마 1·2] 홈 대시보드: 저장 기록 유무에 따라 두 가지 상태.</summary>
public sealed class HomeView : ContentView
{
    readonly Label heroTitle = Ui.Title("", 27);
    readonly Label heroBody = Ui.Body("");
    readonly Label recentNote = Ui.Text("", 12, C.Body);
    readonly ContentView metrics = new();
    readonly ContentView tip = new();
    readonly HealthTipCard healthTip = new();   // 오늘의 건강 상식(측정 시작하기 카드와 최근 측정 사이)

    public HomeView()
    {
        var profile = new Border
        {
            WidthRequest = 44, HeightRequest = 44, BackgroundColor = C.Surface, Stroke = C.Line, StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            Content = Icons.Get("user", 22, C.Ink),
            HorizontalOptions = LayoutOptions.End,
        };
        SemanticProperties.SetDescription(profile, "내 정보");
        Ui.OnTap(profile, () => MainTabsPage.Instance?.SelectTab(MainTabsPage.TabMy));
        // 로고 | [큰 글씨 ○] | 마이페이지. 큰 글씨 스위치는 은행 앱처럼 첫 화면에서 바로 보이게(2026-11-26)
        var header = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 6 };
        header.Add(Ui.Logo(36, 21), 0, 0);   // 스위치가 들어갈 자리를 위해 로고를 조금 작게(40·23 → 36·21)
        header.Add(LargeTextSwitch.HomePill(), 1, 0);
        header.Add(profile, 2, 0);

        var start = new ActionButton("측정 시작하기", true, "camera").OnClick(() => _ = MeasureFlow.StartAsync());
        var hero = Ui.Card(Ui.V(0,
                Ui.H(8, Icons.Get("scan", 18, C.Teal), Ui.Text("카메라로 만나는 나의 리듬", 12, C.Teal, true)),
                Ui.Gap(14), heroTitle, Ui.Gap(12), heroBody, Ui.Gap(20), start),
            C.Mint, Colors.Transparent, 24, new Thickness(22, 22, 22, 20));

        var recentHeader = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        recentHeader.Add(Ui.Section("최근 측정"), 0, 0);
        recentNote.VerticalOptions = LayoutOptions.Center;
        recentHeader.Add(recentNote, 1, 0);

        // 건강 상식 카드가 들어가면서 위(머리말·측정 카드 안)와 아래(최근 측정) 간격을 조금씩 줄였다(2026-11-20)
        var stack = Ui.V(0,
            Ui.Gap(12), header, Ui.Gap(16), hero, Ui.Gap(16), healthTip, Ui.Gap(22), recentHeader, Ui.Gap(12), metrics, Ui.Gap(14), tip, Ui.Gap(18),
            Ui.Text("WaveEye의 수치는 웰니스용 추정치예요.\n의료 진단이나 치료 판단에 사용할 수 없어요.", 11, C.Body, false, 1.5), Ui.Gap(12));
        stack.Padding = new Thickness(Space.Side, 0);
        Content = new ScrollView { Content = stack };
    }

    public void Bind()
    {
        var latest = AppServices.MyRecords().FirstOrDefault();
        if (latest is null)
        {
            heroTitle.Text = "웨어러블 없이\n카메라로 간편하게 측정";
            heroBody.Text = "전면 카메라로 심박수와 호흡수를 추정해요.\n편안하게 앉아 첫 측정을 시작해 보세요.";
            recentNote.Text = "첫 기록을 기다리고 있어요";
            tip.Content = TipCard("sparkle", "측정 시작하기를 눌러 나만의 리듬을 알아보세요.\n측정 전, 카메라와 주변 환경을 함께 확인해요.");
        }
        else
        {
            heroTitle.Text = "오늘의 나를,\n가볍게 확인해요";
            heroBody.Text = "전면 카메라로 심박수와 호흡수를 추정해요.\n잠깐의 여유로 나의 리듬을 확인하세요.";
            recentNote.Text = string.Empty;
            tip.Content = TipCard("sun", "밝은 곳에서 편안하게 앉아 측정해 보세요.\n같은 환경에서 측정하면 비교하기 좋아요.");
        }
        // 큰 글씨 모드: 문장 중간 줄바꿈을 띄어쓰기로(글자가 커져 저절로 줄이 바뀌므로 억지 줄바꿈이 어색함, 2026-11-26)
        if (LargeText.On) heroBody.Text = heroBody.Text.Replace("\n", " ");
        metrics.Content = Widgets.MetricPair(latest, false, "bpm", "측정 완료");
        healthTip.Refresh();
    }

    static View TipCard(string icon, string text)
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 14 };
        row.Add(Icons.Get(icon, 24, C.RrBlue), 0, 0);
        var label = Ui.Text(LargeText.On ? text.Replace("\n", " ") : text, 12, C.Ink, false, 1.5);
        label.VerticalOptions = LayoutOptions.Center;
        row.Add(label, 1, 0);
        return Ui.Card(row, C.InfoBg, Colors.Transparent, 18, new Thickness(18, 16));
    }
}
