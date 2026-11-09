namespace WaveEye;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    // Figma 초안의 첫 화면은 홈이다. Shell의 기본 내비게이션 바를 숨겨
    // 시스템 제목 표시줄이 홈 콘텐츠 위에 불필요한 여백을 만들지 않도록 한다.
    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(new AppShell());
    }
}
