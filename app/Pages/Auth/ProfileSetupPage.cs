namespace WaveEye.Pages;

/// <summary>[피그마 25] 프로필 설정(가입 직후, 모두 선택 항목).</summary>
public sealed class ProfileSetupPage : WePage
{
    string? age;
    string? gender;

    public ProfileSetupPage()
    {
        var (ageGrid, _) = ChoiceChip.Group(ProfileOptions.AgeBands, 3, null, v => age = v);
        var (genderGrid, _) = ChoiceChip.Group(ProfileOptions.Genders, 3, null, v => gender = v);

        var info = Ui.Card(Ui.V(10,
                Icons.Get("user", 28, C.Teal),
                Ui.Text("필요한 만큼만 알려 주세요", 15, C.Ink, true),
                Ui.Text("연령대와 성별은 선택 사항이에요. 마이페이지에서 언제든 수정할 수 있어요.", 13, C.Body, false, 1.5)),
            C.Mint, Colors.Transparent, 24, new Thickness(20));
        ((View)((VerticalStackLayout)info.Content!).Children[0]).HorizontalOptions = LayoutOptions.Start;

        var content = Ui.V(0,
            Ui.Gap(8),
            Ui.Eyebrow("마지막으로, 나를 위한 설정"),
            Ui.Gap(10),
            Ui.Title("프로필을 설정해 볼까요?", 26),
            Ui.Gap(10),
            Ui.Body("모두 선택 정보예요. 입력하지 않아도 다음으로 넘어갈 수 있어요."),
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

        var bottom = Ui.V(2,
            new ActionButton("설정하고 홈으로").OnClick(Finish),
            Ui.Link("나중에 설정", () => Nav.SetRoot(new MainTabsPage())));
        Content = Ui.Screen(Ui.TopBar("프로필 설정", null), content, bottom);
    }

    void Finish()
    {
        var email = AppServices.UserEmail;
        if (!string.IsNullOrEmpty(email))
            AppServices.Profiles.Save(new UserProfile { Email = email, AgeBand = age, Gender = gender });
        Nav.SetRoot(new MainTabsPage());
    }
}
