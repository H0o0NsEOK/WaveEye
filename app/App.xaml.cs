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
        return new Window(nav);
    }
}
