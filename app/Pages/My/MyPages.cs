namespace WaveEye.Pages;

/// <summary>[피그마 29] 프로필 수정. 이메일 가입자는 이름(닉네임)도 고칠 수 있다(2026-12-01). 카카오 로그인은 카카오 닉네임을 보여 주기만 한다.</summary>
public sealed class ProfileEditPage : WePage
{
    readonly UserProfile profile;
    readonly InputField? nameField;   // 이메일 가입자만
    readonly ActionButton save = new("변경 내용 저장");
    bool busy;

    public ProfileEditPage()
    {
        profile = AppServices.Profiles.Load(AppServices.UserEmail);
        string? age = profile.AgeBand, gender = profile.Gender;
        var (ageGrid, _) = ChoiceChip.Group(ProfileOptions.AgeBands, 3, age, v => age = v);
        var (genderGrid, _) = ChoiceChip.Group(ProfileOptions.Genders, 3, gender, v => gender = v);

        var emailCard = Ui.Card(Ui.V(8,
                Ui.Text("이메일", 12, C.Body),
                Ui.Text(AppServices.UserEmail, 17, C.Ink, true),
                Ui.Text("이메일은 이 화면에서 변경하지 않아요.", 12, C.Body)),
            C.Surface, C.Line, 24, new Thickness(20, 18));

        // 이름: 이메일 가입자는 입력칸, 카카오는 카카오 닉네임 표시만
        View? nameView = null;
        if (AppConfig.UseServer && !SupabaseAuth.IsKakaoUser)
        {
            nameField = new InputField("이름 (닉네임)", "예: 홍길동", $"내 정보에 이 이름으로 보여요. {SupabaseAuth.NicknameMaxLength}자까지 쓸 수 있어요.");
            nameField.Entry.MaxLength = SupabaseAuth.NicknameMaxLength;
            nameField.Entry.Text = SupabaseAuth.Nickname ?? "";
            nameField.Entry.TextChanged += (_, _) => nameField.SetState(FieldState.Normal);
            nameView = nameField;
        }
        else if (AppConfig.UseServer && SupabaseAuth.Nickname is { } kakaoName)
        {
            nameView = Ui.Card(Ui.V(8,
                    Ui.Text("이름", 12, C.Body),
                    Ui.Text(kakaoName, 17, C.Ink, true),
                    Ui.Text("카카오 계정의 이름을 사용해요.", 12, C.Body)),
                C.Surface, C.Line, 24, new Thickness(20, 18));
        }

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Title("나의 프로필", 27), Ui.Gap(10), Ui.Body("선택 정보를 확인하고 수정할 수 있어요."),
            Ui.Gap(20), emailCard,
            Ui.Gap(24), Ui.Text("연령대 (선택)", 15, C.Ink, true), Ui.Gap(10), ageGrid,
            Ui.Gap(24), Ui.Text("성별 (선택)", 15, C.Ink, true), Ui.Gap(10), genderGrid,
            Ui.Gap(18), Ui.Body("연령대와 성별은 모두 선택 사항이에요. 변경 내용은 저장을 눌러야 반영돼요."));
        if (nameView is not null)
        {
            int at = content.Children.IndexOf(emailCard) + 1;
            content.Children.Insert(at, Ui.Gap(20));
            content.Children.Insert(at + 1, nameView);
        }

        save.OnClick(() => _ = SaveAsync(age, gender));
        var bottom = Ui.V(2,
            save,
            Ui.Link("취소 · 저장하지 않고 돌아가기", () => _ = Nav.Pop()));
        Content = Ui.Screen(Ui.TopBar("프로필 수정", () => _ = Nav.Pop()), content, bottom);
    }

    async Task SaveAsync(string? age, string? gender)
    {
        if (busy) return;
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
        save.Enabled = false;
        try
        {
            // 이름은 서버(Supabase Auth)에, 연령대·성별은 휴대폰에 저장한다. 이름 저장이 실패하면 화면에 머문다(다시 누를 수 있게)
            if (name is not null && name != SupabaseAuth.Nickname)
            {
                try { await SupabaseAuth.UpdateNicknameAsync(name); }
                catch (ApiException ex)
                {
                    AppLog.Warn($"nickname save failed: {ex.Code}");
                    await Notify("이름을 저장하지 못했어요", ex.Code == "NETWORK_ERROR" ? "인터넷 연결을 확인한 뒤 다시 시도해 주세요." : ex.Message);
                    return;
                }
            }
            profile.AgeBand = age;
            profile.Gender = gender;
            AppServices.Profiles.Save(profile);
            await Nav.Replace(new ProfileSavedPage(profile));
        }
        finally { busy = false; save.Enabled = true; }
    }
}

/// <summary>[피그마 30] 프로필 저장 완료.</summary>
public sealed class ProfileSavedPage : WePage
{
    public ProfileSavedPage(UserProfile profile)
    {
        var check = Ui.IconBadge("check", 84, 40, C.Teal, C.Mint, 42);
        check.HorizontalOptions = LayoutOptions.Center;
        Grid Row(string k, string v)
        {
            var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
            g.Add(Ui.Text(k, 15, C.Body), 0, 0);
            g.Add(Ui.Text(v, 15, C.Ink), 1, 0);
            return g;
        }
        var saved = Ui.Card(Ui.V(14,
                Ui.Text("저장된 프로필", 12, C.Body),
                Ui.Text(profile.Email, 17, C.Ink, true),
                Row("이름", AppConfig.UseServer && SupabaseAuth.Nickname is { } nick ? nick : "입력 안 함"),
                Row("연령대 (선택)", profile.AgeBand ?? "선택 안 함"),
                Row("성별 (선택)", profile.Gender ?? "선택 안 함")),
            C.Surface, C.Line, 24, new Thickness(20, 18));

        var content = Ui.V(0,
            Ui.Gap(48), check, Ui.Gap(36),
            Ui.Title("프로필을 저장했어요", 27), Ui.Gap(10), Ui.Body("변경한 정보가 프로필에 반영되었어요."),
            Ui.Gap(28), Ui.StatusCard("check-circle", "저장 완료", "내 정보에서 언제든 다시 수정할 수 있어요."),
            Ui.Gap(16), saved);
        var back = new ActionButton("내 정보로").OnClick(() => _ = MainTabsPage.GoHomeAsync(MainTabsPage.TabMy));
        Content = Ui.Screen(Ui.TopBar("프로필", () => _ = MainTabsPage.GoHomeAsync(MainTabsPage.TabMy)), content, back);
    }
}

/// <summary>[피그마 31] 앱 사용 가이드.</summary>
public sealed class GuidePage : WePage
{
    public GuidePage()
    {
        var steps = new (string n, string t, string b)[]
        {
            ("01", "측정 전 준비해요", "밝은 조명 아래, 카메라를 눈높이에 맞춰요. 정면의 얼굴 전체와 상체가 보이게 앉아요."),
            ("02", "편안하게, 가만히 측정해요", "자연스럽게 호흡하며 말하거나 몸을 크게 움직이지 않아요."),
            ("03", "측정 품질을 확인해요", "조도와 구도 안내를 확인해요. 품질이 부족하면 환경을 조정해 다시 측정해요."),
            ("04", "결과를 저장하고 돌아봐요", "결과의 저장 상태를 확인한 뒤 기록에서 이전 측정과 나의 리듬을 살펴봐요."),
        };
        var list = new VerticalStackLayout { Spacing = 12 };
        foreach (var s in steps)
        {
            var num = new Border
            {
                WidthRequest = 44, HeightRequest = 44, BackgroundColor = C.Mint, StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                Content = Ui.Text(s.n, 15, C.Teal, true, 1.0, TextAlignment.Center),
                VerticalOptions = LayoutOptions.Start,
            };
            ((Label)num.Content).VerticalTextAlignment = TextAlignment.Center;
            var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 18 };
            row.Add(num, 0, 0);
            row.Add(Ui.V(6, Ui.Text(s.t, 16, C.Ink, true), Ui.Text(s.b, 13, C.Body, false, 1.55)), 1, 0);
            list.Add(Ui.Card(row, C.Surface, C.Line, 22, new Thickness(18, 18)));
        }
        var content = Ui.V(0,
            Ui.Gap(8), Ui.Eyebrow("WaveEye 시작 가이드"), Ui.Gap(8), Ui.Title("이렇게 측정해 보세요", 27), Ui.Gap(10),
            Ui.Body("작은 준비로 더 일관된 측정을 도와요."), Ui.Gap(22), list, Ui.Gap(18),
            Ui.Caption("WaveEye는 웰니스용 추정치를 제공해요. 의료 진단이나 치료 판단에 사용할 수 없어요."));
        Content = Ui.Screen(Ui.TopBar("앱 사용 가이드", () => _ = Nav.Pop()), content,
            new ActionButton("내 정보로 돌아가기", false).OnClick(() => _ = Nav.Pop()));
    }
}

/// <summary>
/// [피그마 32] 개인정보 및 데이터 보호.
/// 문구는 DB 요구사항 정의서(영상 Storage 분리, 분석 후 원본 삭제, 탈퇴 시 즉시 삭제, 백업 7일 이내)를 따른다.
/// </summary>
public sealed class PrivacyPage : WePage
{
    public PrivacyPage()
    {
        View Item(string icon, string title, string body)
        {
            var row = Ui.V(10, Ui.H(10, Icons.Get(icon, 24, C.Teal), Ui.Text(title, 16, C.Ink, true)), Ui.Text(body, 13, C.Body, false, 1.55));
            return Ui.Card(row, C.Surface, C.Line, 24, new Thickness(20, 18));
        }
        var content = Ui.V(0,
            Ui.Gap(8), Ui.Title("데이터 처리,\n확인할 내용을 안내해요", 27), Ui.Gap(20),
            Ui.Card(Ui.V(8,
                    Ui.H(8, Icons.Get("info", 20, C.Amber), Ui.Text("측정 영상은 휴대폰 밖으로 나가지 않아요", 15, C.Amber, true)),
                    Ui.Text("얼굴·상체 영상은 휴대폰 안에서 심박수와 호흡수 계산에만 쓰고, 저장하지 않아요.", 13, C.Ink, false, 1.5)),
                C.AmberBg, Colors.Transparent, 20, new Thickness(20, 18)),
            Ui.Gap(14),
            Item("video", "영상 처리 방식", "측정하는 동안 휴대폰이 영상에서 얼굴 색 변화와 가슴 움직임만 계산하고, 영상 자체는 저장하거나 서버로 보내지 않아요. 서버에는 계산된 심박수·호흡수만 저장돼요."),
            Ui.Gap(12),
            Item("map-pin", "위치 정보", "지도 탭에서 주변 병원·약국을 찾을 때만 현재 위치를 써요. 위치는 검색에만 쓰고 앱과 서버 어디에도 저장하지 않아요. 위치를 허용하지 않아도 다른 기능은 그대로 쓸 수 있어요."),
            Ui.Gap(12),
            Item("info", "AI 해설", "리포트에서 AI 해설을 볼 때만, 동의를 받고 선택한 기간의 측정 통계(숫자, 고른 경우 상황·컨디션별 평균 포함)를 Anthropic의 Claude AI로 보내 요약해요. 이메일·영상·위치는 보내지 않아요."),
            Ui.Gap(12),
            Item("database", "측정값 저장·보관", "측정 일시와 심박수·호흡수 추정값, 유효 측정 비율, 직접 고른 측정 메모(상황·컨디션)만 기록으로 보관해요. 본인만 자신의 기록을 조회할 수 있어요."),
            Ui.Gap(12),
            Item("trash", "삭제·문의 절차", "회원 탈퇴 시 계정, 동의 이력, 측정 기록과 영상을 즉시 삭제해요. 자동 백업은 7일 이내에 함께 만료돼요."),
            Ui.Gap(16),
            Ui.Caption("이름, 생년월일 등 직접 식별 정보와 혈압·혈당·산소포화도는 수집하지 않아요."));
        Content = Ui.Screen(Ui.TopBar("개인정보 및 데이터 보호", () => _ = Nav.Pop()), content,
            new ActionButton("내 정보로 돌아가기", false).OnClick(() => _ = Nav.Pop()));
    }
}

/// <summary>[피그마 33] 고객 지원.</summary>
public sealed class SupportPage : WePage
{
    /// <summary>문의 이메일 주소. 팀에서 운영 주소가 정해지면 입력하면 '이메일로 문의하기' 카드가 나타난다.</summary>
    public const string SupportEmail = "";

    public SupportPage()
    {
        View Faq(string icon, string title, string body)
        {
            var g = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 16 };
            var i = Icons.Get(icon, 24, C.Teal);
            i.VerticalOptions = LayoutOptions.Start;
            g.Add(i, 0, 0);
            g.Add(Ui.V(6, Ui.Text(title, 16, C.Ink, true), Ui.Text(body, 13, C.Body, false, 1.55)), 1, 0);
            return g;
        }
        var faq = Ui.Card(Ui.V(22,
                Faq("camera", "카메라·측정", "기기 설정의 카메라 권한과 조명·구도를 확인해 주세요."),
                Faq("login", "계정·로그인", "가입한 이메일과 비밀번호 입력값을 다시 확인해 주세요."),
                Faq("chart", "기록·프로필", "저장 상태를 확인하고, 프로필 변경 후 저장을 눌러 주세요.")),
            C.Surface, C.Line, 24, new Thickness(20, 22));

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Title("어떤 도움이 필요하세요?", 27), Ui.Gap(10), Ui.Body("먼저 아래 내용을 확인해 보세요."),
            Ui.Gap(22), faq);

        if (!string.IsNullOrWhiteSpace(SupportEmail))
        {
            content.Add(Ui.Gap(16));
            content.Add(Ui.Card(Ui.V(12,
                    Icons.Get("message", 28, C.Teal),
                    Ui.Text("문의하기", 16, C.Ink, true),
                    Ui.Text("해결되지 않은 문제는 이메일로 알려 주세요.", 13, C.Body, false, 1.5),
                    new ActionButton("이메일로 문의하기", false, null, 48).OnClick(() => _ = ComposeAsync())),
                C.Mint, Colors.Transparent, 24, new Thickness(20)));
        }
        Content = Ui.Screen(Ui.TopBar("고객 지원", () => _ = Nav.Pop()), content,
            new ActionButton("앱 사용 가이드 보기", false).OnClick(() => _ = Nav.Push(new GuidePage())));
    }

    async Task ComposeAsync()
    {
        try { await Email.Default.ComposeAsync(new EmailMessage { To = new List<string> { SupportEmail }, Subject = "[WaveEye] 문의" }); }
        catch { await Notify("메일 앱을 열지 못했어요", SupportEmail); }
    }
}

/// <summary>[피그마 34] 공지사항.</summary>
public sealed class NoticePage : WePage
{
    public NoticePage()
    {
        var empty = Ui.V(16,
            Ui.IconBadge("megaphone", 84, 34, C.Teal, C.Mint, 26),
            Ui.Text("아직 등록된 공지가 없어요", 18, C.Ink, true, 1.3, TextAlignment.Center),
            Ui.Text("새로운 소식이 생기면\n이곳에서 안내해 드릴게요.", 13, C.Body, false, 1.5, TextAlignment.Center));
        ((View)empty.Children[0]).HorizontalOptions = LayoutOptions.Center;
        var content = Ui.V(0, Ui.Gap(8), Ui.Eyebrow("WaveEye 소식"), Ui.Gap(8), Ui.Title("새로운 소식을 전해요", 27), Ui.Gap(150), empty);
        Content = Ui.Screen(Ui.TopBar("공지사항", () => _ = Nav.Pop()), content,
            new ActionButton("내 정보로 돌아가기", false).OnClick(() => _ = Nav.Pop()));
    }
}
