using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>
/// 카카오 로그인 버튼. 카카오 공식 버튼 이미지(kakao_login_kr_large)를 색·비율 변경 없이 그대로 쓰고,
/// 앱의 다른 버튼과 높이(54)·모서리(16)가 맞도록 같은 카카오 노란색(#FEE500) 바탕 위 가운데에 놓는다.
/// </summary>
public sealed class KakaoButton : Border
{
    public static readonly Color KakaoYellow = Color.FromArgb("#FEE500");
    public event EventHandler? Clicked;

    public KakaoButton()
    {
        HeightRequest = 54;
        BackgroundColor = KakaoYellow;
        StrokeThickness = 0;
        StrokeShape = new MShapes.RoundRectangle { CornerRadius = 16 };
        Content = new Image
        {
            Source = "kakao_login_kr_large.png",   // Resources/Images/kakao_login_kr_large.svg
            HeightRequest = 46,
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
        };
        SemanticProperties.SetDescription(this, "카카오 로그인");
        Ui.OnTap(this, () => Clicked?.Invoke(this, EventArgs.Empty));
    }

    public KakaoButton OnClick(Action action) { Clicked += (_, _) => action(); return this; }

    /// <summary>"──── 또는 ────" 구분선(로그인 화면에서 이메일 로그인과 카카오 로그인 사이).</summary>
    public static View OrDivider()
    {
        var g = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Star) },
            ColumnSpacing = 12,
            Padding = new Thickness(0, 2),
        };
        var left = Ui.Divider(); left.VerticalOptions = LayoutOptions.Center;
        var right = Ui.Divider(); right.VerticalOptions = LayoutOptions.Center;
        g.Add(left, 0, 0);
        g.Add(Ui.Text("또는", 12, C.Body, false, 1.0, TextAlignment.Center), 1, 0);
        g.Add(right, 2, 0);
        return g;
    }
}
