namespace WaveEye.Pages;

/// <summary>
/// [피그마 25] 프로필 설정(가입 직후). 이름(닉네임) + 연령대·성별(선택).
/// 이름은 이메일 가입자만 입력한다(카카오 로그인은 카카오 닉네임을 그대로 씀, 2026-12-01).
/// 이름을 넣지 않으면 내 정보에 "WaveEye 사용자"로만 보였다.
/// </summary>
public sealed class ProfileSetupPage : WePage
{
    string? age;
    string? gender;
    readonly InputField? nameField;   // 이메일 가입자만
    readonly ActionButton finish = new("설정하고 홈으로");
    bool busy;

    public ProfileSetupPage()
    {
        if (AppConfig.UseServer && !SupabaseAuth.IsKakaoUser)
        {
            nameField = new InputField("이름 (닉네임)", "예: 홍길동", $"내 정보에 이 이름으로 보여요. {SupabaseAuth.NicknameMaxLength}자까지 쓸 수 있어요.");
            nameField.Entry.MaxLength = SupabaseAuth.NicknameMaxLength;
            nameField.Entry.Text = SupabaseAuth.Nickname ?? "";
            nameField.Entry.TextChanged += (_, _) => nameField.SetState(FieldState.Normal);
        }
        var (ageGrid, _) = ChoiceChip.Group(ProfileOptions.AgeBands, 3, null, v => age = v);
        var (genderGrid, _) = ChoiceChip.Group(ProfileOptions.Genders, 3, null, v => gender = v);

        var info = Ui.Card(Ui.V(10,
                Icons.Get("user", 28, C.Teal),
                Ui.Text("필요한 만큼만 알려 주세요", 15, C.Ink, true),
                Ui.Text(nameField is null ? "연령대와 성별은 선택 사항이에요. 내 정보에서 언제든 수정할 수 있어요."
                                          : "연령대와 성별은 선택 사항이에요. 이름까지 모두 내 정보에서 언제든 수정할 수 있어요.", 13, C.Body, false, 1.5)),
            C.Mint, Colors.Transparent, 24, new Thickness(20));
        ((View)((VerticalStackLayout)info.Content!).Children[0]).HorizontalOptions = LayoutOptions.Start;

        var content = Ui.V(0,
            Ui.Gap(8),
            Ui.Eyebrow("마지막으로, 나를 위한 설정"),
            Ui.Gap(10),
            Ui.Title("프로필을 설정해 볼까요?", 26),
            Ui.Gap(10),
            Ui.Body(nameField is null ? "모두 선택 정보예요. 입력하지 않아도 다음으로 넘어갈 수 있어요."
                                      : "앱에서 부를 이름을 알려 주세요. 연령대와 성별은 선택이에요."),
            Ui.Gap(24),
            Ui.Text("연령대 (선택)", 15, C.Ink, true),
            Ui.Gap(10),
            ageGrid,
            Ui.Gap(24),
            Ui.Text("성별 (선택)", 15, C.Ink, true),
            Ui.Gap(10),
            genderGrid,
            Ui.Gap(24),
            info);

        if (nameField is not null)
        {
            // 이름을 맨 위에(연령대 위)
            int at = content.Children.IndexOf(content.Children.First(v => v is Label l && l.Text == "연령대 (선택)"));
            content.Children.Insert(at, nameField);
            content.Children.Insert(at + 1, Ui.Gap(24));
        }

        finish.OnClick(() => _ = FinishAsync());
        var bottom = Ui.V(2,
            finish,
            Ui.Link("나중에 설정", () => Nav.SetRoot(new MainTabsPage())));
        Content = Ui.Screen(Ui.TopBar("프로필 설정", null), content, bottom);
    }

    async Task FinishAsync()
    {
        if (busy) return;
        // [설정하고 홈으로]는 이름을 받아 간다(건너뛰려면 [나중에 설정])
        string? name = null;
        if (nameField is not null)
        {
            name = SupabaseAuth.NormalizeNickname(nameField.Entry.Text);
            if (name is null)
            {
                nameField.SetState(FieldState.Error, $"이름을 1~{SupabaseAuth.NicknameMaxLength}자로 입력해 주세요");
                return;
            }
        }
        busy = true;
        finish.Enabled = false;
        try
        {
            if (name is not null && name != SupabaseAuth.Nickname)
            {
                try { await SupabaseAuth.UpdateNicknameAsync(name); }
                catch (ApiException ex)
                {
                    AppLog.Warn($"nickname save failed: {ex.Code}");
                    await Notify("이름을 저장하지 못했어요", "내 정보 → 프로필 조회 및 수정에서 다시 입력할 수 있어요.");
                }
            }
            var email = AppServices.UserEmail;
            if (!string.IsNullOrEmpty(email))
                AppServices.Profiles.Save(new UserProfile { Email = email, AgeBand = age, Gender = gender });
            Nav.SetRoot(new MainTabsPage());
        }
        finally { busy = false; finish.Enabled = true; }
    }
}
