namespace WaveEye.Pages;

/// <summary>
/// [피그마 15·3·4·5] 측정 준비.
/// - 정상: 실시간 카메라 프리뷰 + '측정할 준비가 되었어요' + 조도 상태
/// - 권한 꺼짐: 가이드 일러스트 + '카메라 접근이 꺼져 있어요'
/// - 환경 부적합: 주황 가이드 + '측정 환경을 조정해 주세요'
/// '측정 시작'은 기본으로 기기 안 실시간 측정(MeasuringPage)으로 간다.
/// 실시간 측정은 '측정 시작'을 누르면 "정확하게 재려면"(휴대폰 고정 · 상자에는 어깨·가슴만 · 말하거나 움직이지 않기) 팝업을 띄운 뒤 시작한다.
///   (처음에는 준비 화면 아래 카드로 넣었지만 카메라 화면이 커서 내려 보지 않게 됨 → 시작 직전 팝업으로, 2026-11-18 사용자 의견)
///   2026-11-18 팀원 측정: 흔들리는 휴대폰 + 상자에 팔·배경이 많이 들어간 경우 호흡이 3번 모두 틀렸고(분당 20회 → 8.6 등),
///   바닥에 고정하고 상자를 맞춘 경우는 직접 센 호흡과 분당 2회 이내로 맞았다.
/// useServer = true(로고 7번 누르기로 들어온 숨은 흐름)면 영상 녹화 → 서버 분석(ServerMeasuringPage)으로 간다.
/// 카메라 미리보기는 다음 화면과 똑같이 맞춘다(크기·비율·보조선이 달라 헷갈리지 않게):
///   - 실시간 측정: LiveCameraStage(얼굴 원 + 어깨·가슴 상자, 실시간 측정 화면과 같은 부품)
///   - 서버 분석: CameraPreview(얼굴 가이드 + 어깨 점선, 서버 분석 측정 화면과 같은 부품)
/// </summary>
public sealed class PrepPage : WePage
{
    readonly ICameraPrepPreview preview;
    readonly View previewView;
    readonly bool useServer;
    readonly ContentView visual = new();
    readonly ContentView status = new();
    readonly Label title = Ui.Title("나의 리듬을 확인할 준비", 24);
    readonly Label subtitle = Ui.Body("");
    readonly ActionButton start = new("측정 시작");
    readonly Label foot = Ui.FootNote("웰니스용 추정치이며, 의료 진단에 사용할 수 없어요.");
    readonly LiveCameraStage? live;   // 실시간 측정(메인)일 때만: 얼굴·조도를 계속 확인한다
    CancellationTokenSource? watchCts;
    WaveEye.Analysis.PrepState? shownState;
    bool checking;

    public PrepPage(bool useServer = false)
    {
        this.useServer = useServer;
        subtitle.Text = ReadySubtitle;
        if (useServer)
        {
            var server = new CameraPreview("얼굴은 가이드 안에 · 어깨는 편안하게");
            preview = server; previewView = server;
        }
        else
        {
            live = new LiveCameraStage();
            preview = live; previewView = live;
        }
        start.Clicked += async (_, _) =>
        {
            if (useServer) { await Nav.Push(new ServerMeasuringPage()); return; }
            if (!IsLiveReady()) return;
            int seconds = SelectedSeconds;
            if (!await Dialog.ConfirmAsync(this, "정확하게 재려면", TipsText(seconds), "측정 시작", "다시 맞추기")) return;
            // 팝업을 읽는 동안 자세가 바뀌었을 수 있다 → 한 번 더 확인하고, 벗어났으면 시작하지 않고 안내를 보여 준다
            if (!IsLiveReady()) return;
            await Nav.Push(new MeasuringPage(seconds));
        };
        start.Enabled = false;
        var content = Ui.V(0,
            Ui.Gap(8), Ui.Eyebrow(useServer ? "01 / 환경 확인 · 서버 분석" : "01 / 환경 확인"), Ui.Gap(8), title, Ui.Gap(8), subtitle,
            Ui.Gap(18), visual, Ui.Gap(16), status);
        // 측정 시간 선택은 실시간 측정만(서버 분석은 업로드 용량 때문에 30초 고정). [측정 시작] 바로 위에 두어 누르기 전에 보이게 한다
        var bottom = useServer ? Ui.V(10, start, foot) : Ui.V(10, DurationRow(), start, foot);
        Content = Ui.Screen(Ui.TopBar(useServer ? "측정 준비 (서버 분석)" : "측정 준비", () => _ = Nav.Pop()), content, bottom);
        visual.Content = previewView;
    }

    /// <summary>
    /// 측정 시간 선택(2026-12-01 멘토링: 30초·1분·3분·5분). 마지막 선택을 기억한다.
    /// 최종 결과는 20초 구간을 5초씩 옮기며 계산하므로 길게 잴수록 구간이 많아진다(30초 3개, 5분 57개).
    /// </summary>
    View DurationRow()
    {
        var choices = MeasurementConfig.DeviceDurationChoices;
        durations = new Segmented(choices.Select(MeasurementConfig.DurationLabel).ToArray());
        durations.Select(Math.Max(0, Array.IndexOf(choices, MeasurementConfig.DeviceDurationSeconds)), false);
        durations.Changed += (_, i) => MeasurementConfig.DeviceDurationSeconds = choices[i];
        var label = Ui.Text("측정 시간", 14, C.Ink, true);
        label.VerticalOptions = LayoutOptions.Center;
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 12 };
        row.Add(label, 0, 0);
        row.Add(durations, 1, 0);
        return row;
    }

    Segmented? durations;

    int SelectedSeconds => durations is null
        ? MeasurementConfig.DurationSeconds
        : MeasurementConfig.DeviceDurationChoices[durations.Index];

    /// <summary>준비 중·완료 화면의 부제목. 실시간 측정은 휴대폰을 세워 고정하라는 말을 함께 한다</summary>
    string ReadySubtitle => useServer
        ? "밝은 곳에 앉아 카메라를 눈높이에 맞춰 주세요."
        : "밝은 곳에서 휴대폰을 세워 고정하고, 카메라를 눈높이에 맞춰 주세요.";

    /// <summary>
    /// 실시간 측정 시작 직전 팝업 내용. 결과를 가장 크게 바꾸는 촬영 습관 3가지(휴대폰 흔들림, 상자 안 팔·배경, 말·움직임).
    /// 3분 이상은 오래 같은 자세로 있어야 하므로 등을 기대라는 말과, 휴대폰이 따뜻해진다는 안내를 더한다
    /// (2026-12-01 S948N 5분 측정: 충전 중 배터리 32.5℃ → 39.2℃, 성능 제한까지는 가지 않음).
    /// </summary>
    static string TipsText(int seconds) =>
        "• 휴대폰은 바닥이나 거치대에 세워 고정해 주세요. 손에 들면 흔들려서 호흡이 틀리게 나와요.\n\n" +
        "• 아래 상자에는 어깨·가슴만 들어오게 해 주세요. 팔이나 배경이 많으면 정확도가 떨어져요.\n\n" +
        $"• {MeasurementConfig.DurationLabel(seconds)} 동안 말하거나 움직이지 말고, 평소처럼 숨 쉬어 주세요." +
        (seconds >= 180
            ? "\n\n• 오래 재는 동안 자세가 흐트러지지 않게 등을 기대고 편하게 앉아 주세요." +
              "\n\n• 오래 재면 휴대폰이 따뜻해질 수 있어요. 충전 중에는 피해 주세요."
            : "");

    /// <summary>준비 완료 안내: 실시간 측정은 원·상자, 서버 분석은 가이드·어깨에 맞추라고 안내한다.</summary>
    string FitHint => useServer ? "얼굴과 양쪽 어깨를 가이드에 맞춰 주세요" : "얼굴은 원에, 어깨·가슴은 아래 상자에 맞춰 주세요";

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await CheckAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        StopWatching();
        preview.Stop();
    }

    /// <summary>지금 준비 완료인지 다시 확인(아니면 화면 안내를 그 상태로 바꾼다)</summary>
    bool IsLiveReady()
    {
        if (live is null) return true;
        var state = live.EvaluateReadiness();
        ShowLiveState(state);
        return state == WaveEye.Analysis.PrepState.Ready;
    }

    /// <summary>
    /// 실시간 측정 준비: 0.3초마다 조도·얼굴을 확인해 화면 안내와 [측정 시작]을 바꾼다(2026-11-24).
    /// 예전에는 들어올 때 조도만 한 번 재고, 얼굴이 원 안에 있는지는 보지 않은 채 "준비됐어요"를 띄웠다.
    /// </summary>
    void StartWatching()
    {
        if (live is null) return;
        StopWatching();
        shownState = null;
        live.StartReadiness();
        var cts = watchCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(300, cts.Token);
                    var state = live.EvaluateReadiness();
                    MainThread.BeginInvokeOnMainThread(() => { if (!cts.IsCancellationRequested) ShowLiveState(state); });
                }
            }
            catch (OperationCanceledException) { }
        });
    }

    void StopWatching()
    {
        watchCts?.Cancel();
        watchCts = null;
        live?.StopReadiness();
    }

    /// <summary>준비 상태 화면. 같은 상태면 다시 그리지 않는다(0.3초마다 불려도 깜빡이지 않게).</summary>
    void ShowLiveState(WaveEye.Analysis.PrepState state)
    {
        if (shownState == state) return;
        shownState = state;
        var (head, body) = WaveEye.Analysis.PrepReadiness.Message(state);
        bool ready = state == WaveEye.Analysis.PrepState.Ready;
        preview.WarnGuide = state is not (WaveEye.Analysis.PrepState.Ready or WaveEye.Analysis.PrepState.Checking);
        title.Text = ready || state == WaveEye.Analysis.PrepState.Checking ? "나의 리듬을 확인할 준비" : "자세와 환경을 맞춰 주세요";
        subtitle.Text = ReadySubtitle;
        if (ready)
        {
            status.Content = Ui.V(18,
                Ui.StatusCard("check-circle", head, body),
                Ui.Body("다음 측정 화면도 지금과 같은 원과 상자가 보여요. 지금 맞춘 자세 그대로 측정을 시작해 주세요."));
            foot.Text = "웰니스용 추정치이며, 의료 진단에 사용할 수 없어요.";
        }
        else if (state == WaveEye.Analysis.PrepState.Checking)
        {
            status.Content = Ui.StatusCard("refresh", head, body);
            foot.Text = "얼굴이 원 안에 있고 조명이 충분하면 측정을 시작할 수 있어요.";
        }
        else
        {
            var list = new VerticalStackLayout { Spacing = 12 };
            Numbered(list);
            status.Content = Ui.V(16, Ui.AmberCard(state is WaveEye.Analysis.PrepState.Dark or WaveEye.Analysis.PrepState.Bright ? "sun" : "scan", head, body), list);
            foot.Text = "얼굴이 원 안에 있고 조명이 충분하면 측정을 시작할 수 있어요.";
        }
        start.Enabled = ready;
    }

    async Task CheckAsync()
    {
        if (checking) return;
        checking = true;
        try
        {
            var permission = await Permissions.CheckStatusAsync<Permissions.Camera>();
            if (permission != PermissionStatus.Granted) { ShowPermissionOff(); return; }

            visual.Content = previewView;
            ShowChecking();
            if (!preview.IsRunning && !await preview.StartAsync()) { ShowCameraError(preview.LastError); return; }

            // 실시간 측정(메인): 조도·얼굴을 계속 확인한다(준비가 됐을 때만 [측정 시작])
            if (live is not null) { StartWatching(); return; }

            await Task.Delay(700);   // 자동 노출이 안정될 때까지 잠시 대기
            var light = await preview.MeasureLightingAsync();
            if (light is LightingLevel.Low or LightingLevel.High) ShowEnvironmentIssue(light);
            else ShowReady(light);
        }
        finally { checking = false; }
    }

    void Numbered(VerticalStackLayout host)
    {
        string[] tips = useServer
            ? new[] { "정면을 바라봐 주세요", "얼굴 전체가 가이드 안에 들어오도록 해 주세요", "몸을 편안하게 유지해 주세요" }
            : new[] { "정면을 바라봐 주세요", "얼굴은 원 안에, 어깨·가슴은 아래 상자에 들어오도록 해 주세요", "휴대폰을 세워 고정하고, 몸을 편안하게 유지해 주세요" };
        for (int i = 0; i < tips.Length; i++)
        {
            double box = LargeText.On ? 28 : 24;
            var num = new Border
            {
                WidthRequest = box, HeightRequest = box, BackgroundColor = C.Chip, StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
                Content = Ui.Text((i + 1).ToString(), 12, C.Body, true, 1.0, TextAlignment.Center),
            };
            ((Label)num.Content).VerticalTextAlignment = TextAlignment.Center;
            var label = Ui.Text(tips[i], 14, C.Ink, false, 1.4);
            label.VerticalOptions = LayoutOptions.Center;
            // 번호 | 글(남은 폭 안에서 줄바꿈). 예전 가로 스택(Ui.H)은 폭 제한이 없어 긴 문장이 화면 오른쪽 밖으로 나갔다(2026-11-26)
            var line = Ui.IconLine(num, label, 12);
            num.VerticalOptions = LayoutOptions.Center;
            host.Add(line);
        }
    }

    void ShowChecking()
    {
        preview.WarnGuide = false;
        title.Text = "나의 리듬을 확인할 준비";
        subtitle.Text = ReadySubtitle;
        status.Content = Ui.StatusCard("refresh", "촬영 환경을 확인하고 있어요", "잠시 정면을 바라봐 주세요.");
        start.Enabled = false;
        foot.Text = "웰니스용 추정치이며, 의료 진단에 사용할 수 없어요.";
    }

    void ShowReady(LightingLevel light)
    {
        preview.WarnGuide = false;
        title.Text = "나의 리듬을 확인할 준비";
        subtitle.Text = ReadySubtitle;
        var lightRow = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 12 };
        lightRow.Add(Icons.Get("sun", 26, C.Teal), 0, 0);
        var lightLabel = Ui.Text("조도 상태", 15, C.Ink, true);
        lightLabel.VerticalOptions = LayoutOptions.Center;
        lightRow.Add(lightLabel, 1, 0);
        lightRow.Add(Ui.Badge(light == LightingLevel.Ok ? "양호" : "확인됨", C.Teal, C.Mint), 2, 0);
        status.Content = useServer
            ? Ui.V(18,
                Ui.StatusCard("check-circle", "측정할 준비가 되었어요", "조명 충분 · " + FitHint),
                lightRow,
                Ui.Body("얼굴 전체와 양쪽 어깨가 보이도록 맞춘 뒤, 정면을 바라보고 몸을 편안하게 유지해 주세요."))
            : Ui.V(18,
                Ui.StatusCard("check-circle", "측정할 준비가 되었어요", "조명 충분 · " + FitHint),
                lightRow,
                Ui.Body("다음 측정 화면도 지금과 같은 원과 상자가 보여요. 지금 맞춘 자세 그대로 측정을 시작해 주세요."));
        start.Enabled = true;
        foot.Text = "웰니스용 추정치이며, 의료 진단에 사용할 수 없어요.";
    }

    void ShowEnvironmentIssue(LightingLevel light)
    {
        preview.WarnGuide = true;
        title.Text = "주변 환경을 확인해 주세요";
        subtitle.Text = "조명과 구도를 조정한 뒤 다시 확인해 주세요.";
        var body = light == LightingLevel.Low
            ? "조명이 어두워요 → 얼굴 앞쪽을 밝게 해 주세요.\n구도가 벗어났다면 → " + FitHint + "."
            : "빛이 너무 강해요 → 역광이나 직사광을 피해 주세요.\n구도가 벗어났다면 → " + FitHint + ".";
        var recheck = new ActionButton("환경 다시 확인", false, "refresh", 50).OnClick(() => _ = CheckAsync());
        var list = new VerticalStackLayout { Spacing = 12 };
        Numbered(list);
        status.Content = Ui.V(16, Ui.AmberCard("alert", "측정 환경을 조정해 주세요", body, recheck), list);
        start.Enabled = false;
        foot.Text = "카메라 권한과 환경 확인을 완료하면 시작할 수 있어요.";
    }

    void ShowPermissionOff()
    {
        preview.Stop();
        title.Text = "카메라를 허용해 주세요";
        subtitle.Text = "측정을 시작하려면 카메라 권한이 필요해요.";
        var off = Ui.IconBadge("camera-off", 56, 26, C.Body, C.Surface, 28);
        off.HorizontalOptions = LayoutOptions.End;
        off.VerticalOptions = LayoutOptions.Center;
        off.Margin = new Thickness(0, 0, 18, 30);
        var art = new Grid();
        art.Add(Ui.Card(Ui.V(10, new GuideFigure(), Ui.Text("카메라 허용 후 환경을 확인할 수 있어요", 12, C.Teal, false, 1.3, TextAlignment.Center)),
                        C.Mint, Colors.Transparent, 24, new Thickness(16, 20, 16, 18)));
        art.Add(off);
        visual.Content = art;

        var actions = Ui.Columns(10,
            new ActionButton("설정 열기", true, null, 48).OnClick(() => AppInfo.Current.ShowSettingsUI()),
            new ActionButton("다시 확인", false, "refresh", 48).OnClick(() => _ = RecheckPermissionAsync()));
        var list = new VerticalStackLayout { Spacing = 12 };
        Numbered(list);
        status.Content = Ui.V(16, Ui.AmberCard("lock", "카메라 접근이 꺼져 있어요",
            "카메라를 사용할 수 없어 환경 확인이 어려워요.\n기기 설정에서 WaveEye의 카메라를 허용해 주세요.", actions), list);
        start.Enabled = false;
        foot.Text = "카메라 권한과 환경 확인을 완료하면 시작할 수 있어요.";
    }

    void ShowCameraError(string? message)
    {
        title.Text = "카메라를 확인해 주세요";
        subtitle.Text = "카메라 화면이 보여야 측정을 시작할 수 있어요.";
        var retry = new ActionButton("다시 확인", false, "refresh", 50).OnClick(() => _ = CheckAsync());
        status.Content = Ui.AmberCard("alert", "카메라를 시작하지 못했어요", message ?? "잠시 후 다시 시도해 주세요.", retry);
        start.Enabled = false;
        foot.Text = "카메라 권한과 환경 확인을 완료하면 시작할 수 있어요.";
    }

    async Task RecheckPermissionAsync()
    {
        var status = await Permissions.RequestAsync<Permissions.Camera>();
        if (status == PermissionStatus.Granted) await CheckAsync();
    }
}
