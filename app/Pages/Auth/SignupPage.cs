namespace WaveEye.Pages;

/// <summary>[피그마 14·24] 회원가입 / 입력 확인 필요.</summary>
public sealed class SignupPage : WePage
{
    readonly Label eyebrow = Ui.Eyebrow("계정 만들기");
    readonly Label title = Ui.Title("나의 리듬을 이어가요", 26);
    readonly Label subtitle = Ui.Body("기록 관리를 위한 계정 정보를 입력해 주세요.");
    readonly InputField email = new("이메일 (필수)", "waveeye@example.com", "이메일 형식으로 입력해 주세요.", false, Keyboard.Email);
    readonly InputField password = new("비밀번호 (필수)", "비밀번호", "영문과 숫자를 포함해 8자 이상 입력해 주세요. 다른 서비스와 다른 비밀번호를 권장해요.", true);
    readonly AgreeRow terms;
    readonly AgreeRow privacy;
    readonly Label consentHint = Ui.Caption("내용을 확인한 후 동의 여부를 선택해 주세요.");
    readonly HorizontalStackLayout consentError;
    readonly ActionButton submit = new("동의하고 회원가입");
    bool busy;

    public SignupPage()
    {
        terms = new AgreeRow("[필수] 서비스 이용약관", () => _ = Nav.Push(new TermsPage(LegalTexts.ServiceTermsTitle, LegalTexts.ServiceTerms)));
        privacy = new AgreeRow("[필수] 개인정보 수집·이용 동의", () => _ = Nav.Push(new TermsPage(LegalTexts.PrivacyTitle, LegalTexts.Privacy)));
        consentError = Ui.H(6, Icons.Get("info", 15, C.Error), Ui.Text("필수 항목에 모두 동의해 주세요.", 12, C.Error));
        consentError.IsVisible = false;

        var content = Ui.V(0,
            Ui.Gap(8),
            eyebrow,
            Ui.Gap(10),
            title,
            Ui.Gap(10),
            subtitle,
            Ui.Gap(24),
            email,
            Ui.Gap(18),
            password,
            Ui.Gap(24),
            Ui.Text("필수 약관 동의", 15, C.Ink, true),
            Ui.Gap(8),
            terms,
            privacy,
            Ui.Gap(4),
            consentHint,
            consentError);

        email.Entry.TextChanged += (_, _) => { email.SetState(LocalAuthService.IsValidEmail(email.Value) ? FieldState.Valid : FieldState.Normal); email.SetTrailing(LocalAuthService.IsValidEmail(email.Value) ? "check-circle" : null, C.Teal); Refresh(); };
        password.Entry.TextChanged += (_, _) => { password.SetState(FieldState.Normal); Refresh(); };
        terms.Changed += (_, _) => Refresh();
        privacy.Changed += (_, _) => Refresh();
        submit.Clicked += async (_, _) => await SubmitAsync();

        var bottom = Ui.V(2, submit, Ui.SplitLink("이미 계정이 있으신가요?", "로그인", () => _ = Nav.Replace(new LoginPage())));
        Content = Ui.Screen(Ui.TopBar("회원가입", () => _ = Nav.Pop()), content, bottom);
        Refresh();
    }

    void Refresh()
    {
        bool filled = email.Value.Length > 0 && (password.Entry.Text ?? "").Length > 0;
        submit.Enabled = !busy && filled && terms.Checked && privacy.Checked;
        if (terms.Checked && privacy.Checked) { consentError.IsVisible = false; consentHint.IsVisible = true; terms.ShowError(false); privacy.ShowError(false); }
    }

    async Task SubmitAsync()
    {
        if (!submit.Enabled) return;
        busy = true; Refresh();
        var pw = password.Entry.Text ?? "";
        var result = await AppServices.Auth.SignUpAsync(email.Value, pw);
        busy = false; Refresh();
        switch (result)
        {
            case AuthResult.Success:
                await ServerErrors.RecordSignupConsentsAsync();
                await Nav.Replace(new ProfileSetupPage());
                return;
            case AuthResult.NetworkError:
            case AuthResult.Unknown:
                await Notify("회원가입하지 못했어요", AppServices.AuthErrorMessage ?? "잠시 후 다시 시도해 주세요.");
                return;
            case AuthResult.InvalidCredentials:
                // 입력 칸 문제가 아닌 서버 쪽 이유(가입 확인 메일 필요, 허용되지 않은 이메일, 가입 막힘 등).
                // 예전에는 여기서 아무 칸도 표시하지 않고 "잠깐, 확인이 필요해요"만 띄워 이유를 알 수 없었다 → 서버가 알려 준 이유를 그대로 보여 준다.
                var reason = AppServices.AuthErrorMessage ?? "잠시 후 다시 시도해 주세요.";
                if (reason == SupabaseAuth.ConfirmationSentMessage)
                {
                    await Notify("가입 확인 메일을 보냈어요", "메일함에서 WaveEye 가입 확인 링크를 누른 뒤 로그인해 주세요.");
                    await Nav.Replace(new LoginPage());
                    return;
                }
                await Notify("회원가입하지 못했어요", reason);
                return;
            case AuthResult.EmailInUse:
                email.SetTrailing(null);
                email.SetState(FieldState.Error, "이미 사용 중인 이메일이에요");
                break;
            case AuthResult.InvalidEmail:
                email.SetTrailing(null);
                email.SetState(FieldState.Error, "이메일 형식을 확인해 주세요");
                break;
            case AuthResult.WeakPassword:
                password.SetState(FieldState.Error, "비밀번호 기준을 확인해 주세요");
                break;
        }
        // [피그마 24] 입력 확인 필요 상태
        eyebrow.Text = "입력 확인 필요";
        title.Text = "잠깐, 확인이 필요해요";
        subtitle.Text = "아래 항목을 수정한 후 다시 시도해 주세요.";
        submit.Text = "입력 내용 확인 후 다시 가입";
    }
}
