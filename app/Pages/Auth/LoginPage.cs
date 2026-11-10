namespace WaveEye.Pages;

/// <summary>[피그마 12·13] 로그인 / 로그인 실패.</summary>
public sealed class LoginPage : WePage
{
    readonly Label title = Ui.Title("다시 만나 반가워요", 26);
    readonly View errorBanner;
    readonly InputField email = new("이메일 (필수)", "waveeye@example.com", "가입한 이메일을 입력해 주세요.", false, Keyboard.Email);
    readonly InputField password = new("비밀번호 (필수)", "비밀번호", "눈 아이콘으로 비밀번호를 표시할 수 있어요.", true);
    readonly ActionButton submit = new("로그인");
    readonly Label retryHint = Ui.Caption("입력값을 수정한 후 다시 시도해 주세요.");
    bool busy;

    public LoginPage()
    {
        errorBanner = Ui.AmberCard("alert", "로그인하지 못했어요", "이메일 또는 비밀번호를 확인해 주세요.");
        errorBanner.IsVisible = false;
        retryHint.IsVisible = false;

        var content = Ui.V(0,
            Ui.Gap(12),
            Ui.Logo(),
            Ui.Gap(36),
            title,
            Ui.Gap(10),
            Ui.Body("내 측정 기록을 이어서 관리해 보세요."),
            Ui.Gap(20),
            errorBanner,
            Ui.Gap(4),
            email,
            Ui.Gap(18),
            password,
            retryHint,
            Ui.Gap(24),
            Ui.MintNote("나의 리듬을 차곡차곡, 계정으로 기록 관리를 이어가세요."));

        submit.Clicked += async (_, _) => await SubmitAsync();
        email.Entry.TextChanged += (_, _) => Refresh();
        password.Entry.TextChanged += (_, _) => Refresh();
        password.Entry.Completed += async (_, _) => await SubmitAsync();

        var bottom = Ui.V(10, submit);
        if (AppConfig.UseServer)
        {
            bottom.Add(KakaoButton.OrDivider());
            bottom.Add(new KakaoButton().OnClick(() => _ = KakaoLogin.StartAsync(this)));
        }
        bottom.Add(new ActionButton("회원가입", false).OnClick(() => _ = Nav.Replace(new SignupPage())));
        Content = Ui.Screen(Ui.TopBar("로그인", () => _ = Nav.Pop()), content, bottom);
        Refresh();
    }

    void Refresh() => submit.Enabled = !busy && email.Value.Length > 0 && (password.Entry.Text ?? "").Length > 0;

    async Task SubmitAsync()
    {
        if (!submit.Enabled) return;
        busy = true; Refresh();
        var result = await AppServices.Auth.SignInAsync(email.Value, password.Entry.Text ?? "");
        busy = false; Refresh();
        if (result == AuthResult.Success)
        {
            Nav.SetRoot(new MainTabsPage());
            return;
        }
        if (result is AuthResult.NetworkError or AuthResult.Unknown)
        {
            // 입력값 문제가 아니라 연결·서버 문제 → 입력 오류 표시 대신 안내만
            await Notify("로그인하지 못했어요", AppServices.AuthErrorMessage ?? "잠시 후 다시 시도해 주세요.");
            return;
        }
        // [피그마 13] 실패 상태: 입력값은 유지하고 다시 시도하도록 안내
        title.Text = "입력 정보를 확인해 주세요";
        errorBanner.IsVisible = true;
        retryHint.IsVisible = true;
        submit.Text = "다시 로그인";
    }
}
