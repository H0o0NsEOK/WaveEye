namespace WaveEye.Pages;

/// <summary>
/// 시작 화면: 로그인 상태를 확인해 홈 또는 서비스 소개로 이동.
/// 시스템 시작 화면(MauiSplashScreen)과 똑같이 보이도록 같은 배경색 위에 앱 대표 이미지만 같은 크기로 놓는다.
/// 별도 일러스트나 문구 없이 앱 아이콘 하나로 통일.
/// </summary>
public sealed class SplashPage : WePage
{
    bool routed;

    public SplashPage()
    {
        // 시스템 시작 화면의 이미지 크기(BaseSize 128) 안에서 둥근 사각형이 차지하는 크기와 맞춘다
        var logo = Ui.LogoMark(128 * 0.66);
        logo.HorizontalOptions = LayoutOptions.Center;
        logo.VerticalOptions = LayoutOptions.Center;
        Content = new Grid { Children = { logo } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (routed) return;
        routed = true;
        await Task.Delay(1100);
        Nav.SetRoot(AppServices.Auth.IsSignedIn ? new MainTabsPage() : new IntroPage());
    }
}
