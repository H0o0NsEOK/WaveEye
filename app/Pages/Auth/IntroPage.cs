namespace WaveEye.Pages;

/// <summary>[피그마 11] 서비스 소개 및 측정 가이드(로그인 전 첫 화면).</summary>
public sealed class IntroPage : WePage
{
    public IntroPage()
    {
        var guide = Ui.Card(Ui.V(10, new GuideFigure(), Ui.Text("얼굴부터 어깨까지, 편안하게", 12, C.Teal, false, 1.3, TextAlignment.Center)),
                            C.Mint, Colors.Transparent, 24, new Thickness(16, 20, 16, 18));

        var hr = Ui.Card(Ui.H(10, Icons.Get("heart", 22, C.Teal), Ui.Text("심박수 · HR", 14, C.Ink, true)), C.Surface, Colors.Transparent, 16, new Thickness(16, 14));
        var rr = Ui.Card(Ui.H(10, Icons.Get("wind", 22, C.Teal), Ui.Text("호흡수 · RR", 14, C.Ink, true)), C.Surface, Colors.Transparent, 16, new Thickness(16, 14));

        var content = Ui.V(0,
            Ui.Gap(16),
            Ui.Logo(),
            Ui.Gap(30),
            Ui.Eyebrow("스마트폰 하나로 시작하는 웰니스"),
            Ui.Gap(10),
            Ui.Title("나의 심박과 호흡,\n카메라로 가볍게", 27),
            Ui.Gap(10),
            Ui.Body("웨어러블 없이 전면 카메라로 심박수와 호흡수를 추정해요."),
            Ui.Gap(20),
            guide,
            Ui.Gap(20),
            Ui.Columns(12, hr, rr),
            Ui.Gap(20),
            Ui.Body("밝은 조명 · 정면의 얼굴과 상체 · 적은 움직임이 측정 품질에 도움이 돼요."),
            Ui.Gap(8),
            Ui.Caption("웰니스용 추정치로, 의료 진단이나 정상·비정상 판단에 사용할 수 없어요."));

        var bottom = Ui.V(10, new ActionButton("로그인으로 이어가기").OnClick(() => _ = Nav.Push(new LoginPage())));
        if (AppConfig.UseServer) bottom.Add(new KakaoButton().OnClick(() => _ = KakaoLogin.StartAsync(this)));
        var signup = Ui.SplitLink("계정이 없으신가요?", "회원가입", () => _ = Nav.Push(new SignupPage()));
        signup.Margin = new Thickness(0, -6, 0, 0);
        bottom.Add(signup);

        Content = Ui.Screen(null, content, bottom);
    }
}
