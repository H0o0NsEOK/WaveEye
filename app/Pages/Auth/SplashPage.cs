namespace WaveEye.Pages;

/// <summary>[피그마 10] 스플래시: 로그인 상태를 확인해 홈 또는 서비스 소개로 이동.</summary>
public sealed class SplashPage : WePage
{
    bool routed;

    public SplashPage()
    {
        var circle = new Border
        {
            WidthRequest = 180, HeightRequest = 180, HorizontalOptions = LayoutOptions.Center,
            BackgroundColor = C.Mint, StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
            Content = Ui.LogoMark(84),
        };
        var logo = Ui.Logo(30, 22);
        logo.HorizontalOptions = LayoutOptions.Center;
        var center = Ui.V(18,
            circle,
            Ui.Gap(20),
            logo,
            Ui.Text("오늘의 나를, 가볍게 확인해요", 17, C.Ink, true, 1.3, TextAlignment.Center),
            Ui.Text("웨어러블 없이 시작하는 웰니스", 13, C.Body, false, 1.3, TextAlignment.Center));
        center.VerticalOptions = LayoutOptions.Center;

        var grid = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, Padding = new Thickness(24, 0, 24, 24) };
        grid.Add(center, 0, 0);
        grid.Add(Ui.Text("카메라로 만나는 나의 리듬", 11, C.Body, false, 1.3, TextAlignment.Center), 0, 1);
        Content = grid;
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
