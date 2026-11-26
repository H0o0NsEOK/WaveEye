namespace WaveEye.Pages;

/// <summary>
/// 로그인 후 기본 화면. 하단 탭(홈·측정·지도·기록·마이페이지)과 각 탭 화면을 담는다.
/// '측정' 탭은 화면 전환 대신 측정 흐름(권한 → 준비)을 시작한다.
/// </summary>
public sealed class MainTabsPage : WePage
{
    // '지도'(주변 병원·약국·응급실 찾기)는 측정과 기록 사이, 가운데 탭(2026-11-19 결정)
    public const int TabHome = 0, TabMeasure = 1, TabMap = 2, TabHistory = 3, TabMy = 4;
    public static MainTabsPage? Instance { get; private set; }

    readonly ContentView body = new();
    readonly HomeView home;
    readonly HistoryView history;
    readonly MapView map;
    readonly MyPageView my;
    readonly List<(View icon, Label label, string name)> tabItems = new();
    readonly Grid overlayHost = new() { IsVisible = false };
    int current = TabHome;

    public MainTabsPage(int initialTab = TabHome)
    {
        Instance = this;
        home = new HomeView();
        history = new HistoryView();
        map = new MapView();
        my = new MyPageView(this);

        var root = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        root.Add(body, 0, 0);
        root.Add(BuildTabBar(), 0, 1);
        root.Add(overlayHost, 0, 0);
        Grid.SetRowSpan(overlayHost, 2);
        Content = root;
        SelectTab(initialTab);
    }

    View BuildTabBar()
    {
        var grid = new Grid { HeightRequest = 68, BackgroundColor = C.Surface, Padding = new Thickness(0, 6, 0, 4) };
        string[] icons = { "home", "scan", "map-pin", "chart", "user" };
        string[] names = { "홈", "측정", "지도", "기록", "내 정보" };   // 화면 이름만 "내 정보"(코드·탭 번호 TabMy는 그대로, 2026-11-26)
        for (int i = 0; i < icons.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var icon = Icons.Get(icons[i], 26, C.Body);
            var label = Ui.Text(names[i], 12, C.Body, false, 1.1, TextAlignment.Center);
            label.FontSize = LargeText.Size(12, 15);   // 큰 글씨 모드에서도 탭 이름이 한 줄에 들어가도록 15까지만
            var item = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { icon, label } };
            int idx = i;
            var hit = new ContentView { Content = item, BackgroundColor = Colors.Transparent };
            SemanticProperties.SetDescription(hit, names[i]);
            Ui.OnTap(hit, () => OnTabTapped(idx));
            grid.Add(hit, i, 0);
            tabItems.Add((icon, label, names[i]));
        }
        return new VerticalStackLayout { Spacing = 0, Children = { Ui.Divider(), grid } };
    }

    async void OnTabTapped(int index)
    {
        if (index == TabMeasure) { await MeasureFlow.StartAsync(); return; }
        SelectTab(index);
    }

    public void SelectTab(int index)
    {
        // 기록 탭을 떠나면 "기간 별 AI리포트" 날짜 고르기를 끝낸다 → 다시 기록 탭에 오면 원래 기록 탭(2026-11-20)
        if (current == TabHistory && index != TabHistory) history.ExitPickMode();
        // 기록 탭에 있는 채로 다시 고르면(기록 상세의 [기록 목록으로 돌아가기]·삭제 뒤 등) 보던 날짜를 그대로 둔다.
        // 다른 탭에서 기록 탭으로 오면 예전처럼 오늘(또는 가장 최근 기록 날)부터 보여 준다
        bool keepDay = current == TabHistory && index == TabHistory;
        current = index;
        body.Content = index switch { TabMap => map, TabHistory => history, TabMy => my, _ => home };
        for (int i = 0; i < tabItems.Count; i++)
        {
            bool on = i == index;
            Icons.Tint(tabItems[i].icon, on ? C.Teal : C.Body);
            tabItems[i].label.TextColor = on ? C.Teal : C.Body;
            tabItems[i].label.FontAttributes = on ? FontAttributes.Bold : FontAttributes.None;
        }
        RefreshCurrent(keepDay);
    }

    /// <param name="keepDay">기록 탭이 보고 있던 날짜를 유지할지(다른 화면에서 돌아왔을 때 등)</param>
    void RefreshCurrent(bool keepDay = false)
    {
        if (current == TabHistory) history.Bind(keepDay);
        else if (current == TabMap) map.Bind();
        else if (current == TabMy) my.Bind();
        else home.Bind();
        UpdatePendingPolling();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Instance = this;
        onScreen = true;
        HandleReminderTap();   // 측정 알림을 눌러 앱이 열렸으면 바로 측정 준비로
        InactivityReminder.MarkUsed(AppServices.Auth.IsSignedIn);   // 로그인 직후에도 잊지 않게 알림을 바로 예약(앱을 다시 열 때까지 기다리지 않게)
        // 기록 상세 등에서 뒤로 돌아왔을 때 달력이 오늘로 튀지 않고 고른 날짜를 그대로 보여 준다(2026-11-25).
        // 처음 열 때는 고른 날짜가 없으므로 예전처럼 오늘(또는 가장 최근 기록 날)
        RefreshCurrent(keepDay: true);   // 가지고 있는 목록으로 먼저 그리고
        try
        {
            await AppServices.Records.RefreshAsync();   // 서버에서 새 목록을 받아 다시 그린다
            RefreshCurrent(keepDay: true);
        }
        catch (Exception ex)
        {
            await ServerErrors.ShowAsync(this, ex, "기록을 불러오지 못했어요");
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        onScreen = false;   // 타이머는 다음 주기에 스스로 멈춘다
    }

    // ---- 분석 중인 측정 자동 새로 고침 ----
    // 기록 탭을 보고 있고 분석 대기·분석 중인 측정이 있을 때만 10초마다 서버 목록을 다시 받는다.
    // 분석이 끝나면(또는 다른 탭·화면으로 가면) 타이머가 멈추므로 평소에는 요청이 늘지 않는다.
    static readonly TimeSpan PendingPollInterval = TimeSpan.FromSeconds(10);
    bool onScreen, polling, pollBusy;

    bool ShouldPoll => onScreen && current == TabHistory && AppServices.Records.Pending.Any(p => !p.Failed);

    void UpdatePendingPolling()
    {
        if (polling || !ShouldPoll) return;
        polling = true;
        Dispatcher.StartTimer(PendingPollInterval, () =>
        {
            if (!ShouldPoll) { polling = false; return false; }
            _ = PollPendingAsync();
            return true;
        });
    }

    async Task PollPendingAsync()
    {
        if (pollBusy) return;
        pollBusy = true;
        try
        {
            await AppServices.Records.RefreshAsync();
            if (current == TabHistory) history.Bind(keepDay: true);
        }
        catch
        {
            // 잠깐의 네트워크 문제는 무시하고 다음 주기에 다시 시도한다(오류 안내는 화면을 다시 열 때 한다)
        }
        finally { pollBusy = false; }
    }

    /// <summary>화면 전체를 덮는 오버레이(바텀시트)를 띄운다.</summary>
    public void ShowOverlay(View sheet)
    {
        overlayHost.Children.Clear();
        var scrim = new BoxView { Color = C.Scrim };
        Ui.OnTap(scrim, HideOverlay);
        overlayHost.Add(scrim);
        sheet.VerticalOptions = LayoutOptions.End;
        overlayHost.Add(sheet);
        overlayHost.IsVisible = true;
    }

    public void HideOverlay()
    {
        overlayHost.IsVisible = false;
        overlayHost.Children.Clear();
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this)) return true;
        if (overlayHost.IsVisible) { HideOverlay(); return true; }
        // 기록 탭에서 AI 리포트 날짜를 고르는 중이면 홈이 아니라 원래 기록 탭으로
        if (current == TabHistory && history.InPickMode) { history.ExitPickMode(); return true; }
        if (current != TabHome) { SelectTab(TabHome); return true; }
        return base.OnBackButtonPressed();
    }

    /// <summary>
    /// 측정 알림을 눌러 앱이 열렸으면 홈 탭에서 측정 흐름(권한 → 준비)을 시작한다.
    /// 로그인 전이면 표시를 남겨 두고(로그인 후 이 화면이 뜰 때 처리), 다른 화면(측정 중 등)을 보고 있으면 방해하지 않고 지운다.
    /// </summary>
    public static void HandleReminderTap()
    {
        if (!MeasureReminder.OpenMeasureRequested || Instance is null || !AppServices.Auth.IsSignedIn) return;
        MeasureReminder.OpenMeasureRequested = false;
        if (Nav.Current is not MainTabsPage) return;
        Instance.SelectTab(TabHome);
        _ = MeasureFlow.StartAsync();
    }

    /// <summary>측정·기록 흐름을 마치고 홈 탭으로 돌아온다.</summary>
    /// <summary>
    /// 큰 글씨 모드를 바꾼다(홈 스위치·마이페이지 화면 설정). 글자 크기는 화면을 만들 때 정해지므로
    /// 메인 화면을 새로 만들어 보던 탭을 다시 연다(2026-11-26).
    /// </summary>
    public static void ApplyLargeText(bool on)
    {
        if (LargeText.On == on) return;
        LargeText.On = on;
        int tab = Instance?.current ?? TabHome;
        Nav.SetRoot(new MainTabsPage(tab));
    }

    public static async Task GoHomeAsync(int tab = TabHome)
    {
        await Nav.PopToRoot();
        Instance?.SelectTab(tab);
    }
}

/// <summary>측정 시작 시 카메라 권한 상태에 따라 알맞은 화면으로 보낸다(핵심 측정 플로우 01).</summary>
public static class MeasureFlow
{
    /// <param name="useServer">true면 숨은 서버 분석 흐름(로고 7번 누르기). 기본은 기기 안 실시간 측정.</param>
    public static async Task StartAsync(bool useServer = false)
    {
        // 촬영 전에 서버 동의부터 확인(동의 없이 촬영하면 결과 저장 단계에서 거절되므로).
        // 휴대폰 분석은 건강 데이터 동의만, 서버 분석은 영상 업로드 동의까지 받는다.
        if (Nav.Current is Page page && !await ServerErrors.EnsureConsentAsync(page, useServer)) return;

        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (status == PermissionStatus.Granted) { await Nav.Push(new PrepPage(useServer)); return; }
        if (!CameraAccessState.WasAsked) await Nav.Push(new CameraPermissionPage());
        else await Nav.Push(new CameraDeniedPage());
    }
}
