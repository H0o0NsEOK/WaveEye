namespace WaveEye;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 시작 화면: 스플래시 → (로그인 상태) 홈 / (미로그인) 서비스 소개.
    /// 시스템 제목 표시줄을 쓰지 않는 NavigationPage 위에서 동작한다.
    /// </summary>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var nav = new NavigationPage(new SplashPage())
        {
            BarBackgroundColor = C.Bg,
            BarTextColor = C.Ink,
            BackgroundColor = C.Bg,
        };
        var window = new Window(nav);
        // 잊지 않게 알림: 앱을 열거나(시작·돌아옴) 닫을 때(백그라운드로 감) 마지막 사용 시각을 적고 3일 뒤 알림을 다시 예약한다
        window.Created += (_, _) => InactivityReminder.MarkUsed(SupabaseAuth.IsSignedIn);
        window.Resumed += (_, _) => InactivityReminder.MarkUsed(SupabaseAuth.IsSignedIn);
        window.Stopped += (_, _) => InactivityReminder.MarkUsed(SupabaseAuth.IsSignedIn);
        return window;
    }
}
