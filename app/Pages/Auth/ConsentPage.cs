namespace WaveEye.Pages;

/// <summary>
/// [신규 · auth_terms_01] 약관 동의 (카카오로 처음 로그인한 사용자).
/// 회원가입 화면(피그마 14)의 약관 영역과 같은 구성·규칙을 따른다.
/// 동의 저장은 회원가입과 같은 ServerErrors.RecordSignupConsentsAsync를 사용한다.
/// </summary>
public sealed class ConsentPage : WePage
{
    readonly AgreeRow terms;
    readonly AgreeRow privacy;
    readonly ActionButton submit = new("동의하고 시작하기");
    bool busy;

    public ConsentPage()
    {
        terms = new AgreeRow("[필수] 서비스 이용약관", () => _ = Nav.Push(new TermsPage(LegalTexts.ServiceTermsTitle, LegalTexts.ServiceTerms)));
        privacy = new AgreeRow("[필수] 개인정보 수집·이용 동의", () => _ = Nav.Push(new TermsPage(LegalTexts.PrivacyTitle, LegalTexts.Privacy)));
        terms.Changed += (_, _) => Refresh();
        privacy.Changed += (_, _) => Refresh();

        // 로그인한 카카오 계정 확인 카드
        var who = Ui.V(4,
            Ui.Text(SupabaseAuth.Nickname ?? "카카오 계정으로 로그인했어요", 16, C.Ink, true),
            Ui.Text(AppServices.UserEmail, 13, C.Body));
        who.VerticalOptions = LayoutOptions.Center;
        var badge = new Border
        {
            WidthRequest = 48, HeightRequest = 48, StrokeThickness = 0,
            BackgroundColor = KakaoButton.KakaoYellow,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            Content = Icons.Get("message", 24, Color.FromArgb("#191919")),
        };
        var accountRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 14 };
        accountRow.Add(badge, 0, 0);
        accountRow.Add(who, 1, 0);
        var account = Ui.Card(accountRow, C.Surface, C.Line, 20, new Thickness(18, 16));

        var content = Ui.V(0,
            Ui.Gap(8),
            Ui.Eyebrow("카카오 계정으로 시작하기"),
            Ui.Gap(10),
            Ui.Title("시작하기 전에\n약관을 확인해 주세요", 26),
            Ui.Gap(10),
            Ui.Body("WaveEye를 이용하려면 아래 필수 약관에 동의가 필요해요."),
            Ui.Gap(22),
            account,
            Ui.Gap(24),
            Ui.Text("필수 약관 동의", 15, C.Ink, true),
            Ui.Gap(8),
            terms,
            privacy,
            Ui.Gap(4),
            Ui.Caption("내용을 확인한 후 동의 여부를 선택해 주세요."),
            Ui.Gap(20),
            Ui.MintNote("심박수·호흡수는 휴대폰 안에서 계산해요. 측정 영상은 저장하거나 서버로 보내지 않아요."));

        submit.Clicked += async (_, _) => await SubmitAsync();
        var bottom = Ui.V(2, submit, Ui.Link("다른 계정으로 로그인", () => _ = LeaveAsync(false)));
        Content = Ui.Screen(Ui.TopBar("약관 동의", () => _ = LeaveAsync(true)), content, bottom);
        Refresh();
    }

    void Refresh() => submit.Enabled = !busy && terms.Checked && privacy.Checked;

    async Task SubmitAsync()
    {
        if (!submit.Enabled) return;
        busy = true; Refresh();
        await ServerErrors.RecordSignupConsentsAsync();   // 실패해도 측정 시작 전 EnsureConsentAsync가 다시 받는다
        busy = false; Refresh();
        await Nav.Replace(new ProfileSetupPage());
    }

    /// <summary>동의 없이 나가면 로그인을 취소하고 처음 화면으로 돌아간다.</summary>
    async Task LeaveAsync(bool confirm)
    {
        if (confirm)
        {
            bool leave = await Dialog.ConfirmAsync(this, "로그인을 취소할까요?",
                "필수 약관에 동의해야 WaveEye를 이용할 수 있어요.", "로그인 취소", "계속 진행", DialogTone.Danger);
            if (!leave) return;
        }
        AppServices.Auth.SignOut();
        Nav.SetRoot(new IntroPage());
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this)) return true;
        _ = LeaveAsync(true);
        return true;
    }
}
