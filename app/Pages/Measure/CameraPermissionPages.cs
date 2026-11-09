namespace WaveEye.Pages;

/// <summary>[피그마 26] 카메라 권한 안내(처음 요청).</summary>
public sealed class CameraPermissionPage : WePage
{
    public CameraPermissionPage()
    {
        var guide = Ui.Card(Ui.V(10, new GuideFigure(), Ui.Text("얼굴부터 어깨까지, 편안하게", 12, C.Teal, false, 1.3, TextAlignment.Center)),
                            C.Mint, Colors.Transparent, 24, new Thickness(16, 20, 16, 18));
        var note = Ui.Card(Ui.V(12,
                Ui.Text("권한을 허용하지 않아도 괜찮아요", 15, C.Ink, true),
                Ui.Body("카메라를 이용한 측정은 시작할 수 없지만, 기록과 마이페이지는 확인할 수 있어요."),
                Ui.Body("나중에 기기 설정에서 WaveEye의 카메라 권한을 변경할 수 있어요.")),
            C.Surface, C.Line, 24, new Thickness(20));

        var content = Ui.V(0,
            Ui.Gap(8), Ui.Eyebrow("측정을 위한 접근 권한"), Ui.Gap(10),
            Ui.Title("카메라로\n나의 리듬을 살펴봐요", 27), Ui.Gap(12),
            Ui.Body("전면 RGB 카메라의 얼굴·상체 영상으로 심박수와 호흡수를 추정하기 위해 필요해요."),
            Ui.Gap(22), guide, Ui.Gap(20), note);

        var bottom = Ui.V(2,
            new ActionButton("카메라 권한 허용", true, "camera").OnClick(() => _ = RequestAsync()),
            Ui.Link("나중에", () => _ = Nav.Pop()));
        Content = Ui.Screen(Ui.TopBar("카메라 권한", () => _ = Nav.Pop()), content, bottom);
    }

    static async Task RequestAsync()
    {
        CameraAccessState.MarkAsked();
        var status = await Permissions.RequestAsync<Permissions.Camera>();
        if (status == PermissionStatus.Granted) await Nav.Replace(new PrepPage());
        else await Nav.Replace(new CameraDeniedPage());
    }
}

/// <summary>[피그마 27] 카메라 권한 거부 시 설정 안내.</summary>
public sealed class CameraDeniedPage : WePage
{
    public CameraDeniedPage()
    {
        var icon = Ui.IconBadge("camera-off", 96, 40, C.Amber, C.AmberBg, 28);
        icon.HorizontalOptions = LayoutOptions.Start;

        var actions = Ui.Columns(10,
            new ActionButton("설정 열기", true, null, 48).OnClick(() => AppInfo.Current.ShowSettingsUI()),
            new ActionButton("다시 확인", false, "refresh", 48).OnClick(() => _ = RecheckAsync(true)));
        var card = Ui.AmberCard("lock", "카메라 접근이 꺼져 있어요",
            "카메라를 사용할 수 없어 환경 확인이 어려워요.\n기기 설정에서 WaveEye의 카메라를 허용해 주세요.", actions);

        var steps = Ui.Card(Ui.V(10,
                Ui.Text("설정에서 이렇게 확인해요", 15, C.Ink, true),
                Ui.Text("1. 기기의 설정 앱을 열어요.\n2. WaveEye의 앱 권한을 찾아요.\n3. 카메라 접근을 허용해 주세요.", 14, C.Body, false, 1.7),
                Ui.Caption("기기에 따라 메뉴 이름은 다를 수 있어요.")),
            C.Surface, C.Line, 24, new Thickness(20));

        var content = Ui.V(0,
            Ui.Gap(8), icon, Ui.Gap(24), Ui.Eyebrow("권한 허용 필요"), Ui.Gap(10),
            Ui.Title("카메라 권한이 없어\n측정을 시작할 수 없어요", 27), Ui.Gap(12),
            Ui.Body("기기 설정에서 카메라 접근을 허용한 후 다시 확인해 주세요."),
            Ui.Gap(20), card, Ui.Gap(16), steps, Ui.Gap(16),
            Ui.Body("카메라 권한 없이도 기록과 마이페이지는 열람할 수 있어요."));

        var bottom = new ActionButton("홈으로 돌아가기", false).OnClick(() => _ = MainTabsPage.GoHomeAsync());
        Content = Ui.Screen(Ui.TopBar("카메라 권한", () => _ = Nav.Pop()), content, bottom);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await RecheckAsync(false);   // 설정 앱에서 돌아온 경우 자동 확인
    }

    async Task RecheckAsync(bool userAction)
    {
        var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
        if (status == PermissionStatus.Granted) { await Nav.Replace(new PrepPage()); return; }
        if (userAction)
        {
            status = await Permissions.RequestAsync<Permissions.Camera>();
            if (status == PermissionStatus.Granted) await Nav.Replace(new PrepPage());
        }
    }
}
