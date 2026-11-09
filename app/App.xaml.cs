namespace WaveEye;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    // 로그인 기록이 있으면 홈(AppShell), 없으면 시작·로그인 화면으로 연다.
    // (Shell의 기본 내비게이션 바는 AppShell.xaml에서 숨긴다)
    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(Services.AppNav.CreateStartPage());
    }
}
