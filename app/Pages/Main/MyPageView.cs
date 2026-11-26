namespace WaveEye.Pages;

/// <summary>[피그마 28·35] 마이페이지 + 로그아웃 확인 시트.</summary>
public sealed class MyPageView : ContentView
{
    readonly MainTabsPage host;
    readonly Label email = Ui.Text("", 13, C.Body);
    readonly Label name = Ui.Text("WaveEye 사용자", 19, C.Ink, true);
    readonly ContentView reminderRow = new();   // "측정 알림 · 매일 오후 9:00"(화면을 열 때마다 새로 그림)

    public MyPageView(MainTabsPage host)
    {
        this.host = host;
        var avatar = Ui.IconBadge("user", 64, 30, C.Teal, C.Mint, 32);
        var who = Ui.V(4, name, email);
        who.VerticalOptions = LayoutOptions.Center;
        var top = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 16 };
        top.Add(avatar, 0, 0);
        top.Add(who, 1, 0);
        var profileCard = Ui.Card(Ui.V(6, top, Widgets.MenuRow("user-edit", "프로필 조회 및 수정", "선택 정보를 확인하고 변경해요", () => _ = Nav.Push(new ProfileEditPage()))),
                                  C.Surface, C.Line, 24, new Thickness(18, 18, 18, 6));

        var reminder = Ui.Card(reminderRow, C.Surface, C.Line, 24, new Thickness(18, 6));
        var display = Ui.Card(LargeTextSwitch.SettingRow(), C.Surface, C.Line, 24, new Thickness(18, 6));   // 화면 설정(큰 글씨, 2026-11-26)
        var service = Ui.Card(Ui.V(0,
                Widgets.MenuRow("book", "앱 사용 가이드", null, () => _ = Nav.Push(new GuidePage())),
                Widgets.MenuRow("shield", "개인정보 및 데이터 보호", "영상·측정 데이터·위치 처리 방식 안내", () => _ = Nav.Push(new PrivacyPage()))),
            C.Surface, C.Line, 24, new Thickness(18, 6));
        var support = Ui.Card(Ui.V(0,
                Widgets.MenuRow("message", "고객 지원", null, () => _ = Nav.Push(new SupportPage())),
                Widgets.MenuRow("megaphone", "공지사항", null, () => _ = Nav.Push(new NoticePage()))),
            C.Surface, C.Line, 24, new Thickness(18, 6));

        var stack = Ui.V(0,
            Ui.Text("마이페이지", 17, C.Ink, true, 1.2, TextAlignment.Center),
            Ui.Gap(22), profileCard,
            Ui.Gap(26), Ui.Text("화면 설정", 12, C.Body, true), Ui.Gap(10), display,
            Ui.Gap(26), Ui.Text("알림 설정", 12, C.Body, true), Ui.Gap(10), reminder,
            Ui.Gap(26), Ui.Text("서비스 안내", 12, C.Body, true), Ui.Gap(10), service,
            Ui.Gap(26), Ui.Text("소식과 지원", 12, C.Body, true), Ui.Gap(10), support,
            Ui.Gap(18), Ui.Link("로그아웃", ShowLogoutSheet),
            Ui.Gap(4), Ui.Link("회원 탈퇴", () => _ = DeleteAccountAsync()), Ui.Gap(12));
        stack.Padding = new Thickness(Space.Side, 18, Space.Side, 0);
        Content = new ScrollView { Content = stack };
    }

    public void Bind()
    {
        email.Text = AppServices.UserEmail;
        name.Text = AppConfig.UseServer && SupabaseAuth.Nickname is { } nick ? nick : "WaveEye 사용자";
        reminderRow.Content = Widgets.MenuRow("bell", "측정 알림", MeasureReminder.Load().Summary, () => _ = Nav.Push(new ReminderPage()));
    }

    /// <summary>
    /// 회원 탈퇴(DELETE /me). 서버가 영상 → 계정 → 측정·동의 기록 순으로 모두 지운다. 되돌릴 수 없어 두 번 확인한다.
    /// </summary>
    async Task DeleteAccountAsync()
    {
        if (!AppConfig.UseServer) return;
        if (!await Dialog.ConfirmAsync(host, "회원 탈퇴할까요?", "계정, 동의 이력, 측정 기록과 영상이 모두 삭제되고 되돌릴 수 없어요.", "계속", "취소", DialogTone.Danger)) return;
        if (!await Dialog.ConfirmAsync(host, "정말 탈퇴할까요?", "삭제된 기록은 복구할 수 없어요.", "탈퇴하기", "취소", DialogTone.Danger)) return;
        try
        {
            await ApiClient.DeleteAccountAsync();
            AppServices.Profiles.Save(new UserProfile { Email = AppServices.UserEmail });   // 기기에 둔 연령대·성별도 비움
            SupabaseAuth.ClearSession();
            await Dialog.AlertAsync(host, "탈퇴가 완료됐어요", "그동안 WaveEye를 이용해 주셔서 감사해요.");
            Nav.SetRoot(new IntroPage());
        }
        catch (Exception ex)
        {
            await ServerErrors.ShowAsync(host, ex, "탈퇴하지 못했어요");
        }
    }

    void ShowLogoutSheet()
    {
        var sheet = new Border
        {
            BackgroundColor = C.Surface,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(28, 28, 0, 0) },
            Padding = new Thickness(Space.Side, 12, Space.Side, 24),
            Content = Ui.V(0,
                new BoxView { WidthRequest = 36, HeightRequest = 4, CornerRadius = 2, Color = C.Line, HorizontalOptions = LayoutOptions.Center },
                Ui.Gap(18),
                Ui.IconBadge("logout", 48, 24, C.Teal, C.Mint, 14),
                Ui.Gap(18),
                Ui.Title("로그아웃할까요?", 24),
                Ui.Gap(10),
                Ui.Body("현재 계정에서 로그아웃해요.\n계속 이용하려면 다시 로그인해 주세요."),
                Ui.Gap(22),
                new ActionButton("로그아웃").OnClick(() => { AppServices.Auth.SignOut(); Nav.SetRoot(new IntroPage()); }),
                Ui.Gap(10),
                new ActionButton("취소 · 계속 이용하기", false).OnClick(host.HideOverlay)),
        };
        ((View)((VerticalStackLayout)sheet.Content).Children[2]).HorizontalOptions = LayoutOptions.Start;
        host.ShowOverlay(sheet);
    }
}
