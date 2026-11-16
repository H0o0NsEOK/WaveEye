namespace WaveEye.Pages;

/// <summary>
/// [피그마 16] 서버 분석 측정: 카메라 프리뷰 + 진행률·타이머 + 영상 녹화 → 업로드 → 서버 분석.
/// 홈의 측정 버튼은 이제 기기 안 실시간 측정(MeasuringPage)을 쓴다. 이 화면은 로고를 3초 안에 7번 누르면 열리는
/// 숨은 흐름(서버 분석과 결과를 비교해 볼 때)이다.
/// </summary>
public sealed class ServerMeasuringPage : WePage
{
    readonly CameraPreview preview = new("얼굴은 가이드 안에 · 어깨는 편안하게");
    readonly Label progressText = Ui.Text("측정 진행 0%", 15, C.Ink, true);
    readonly Label remainText = Ui.Text("", 24, C.Teal, true);
    readonly ColumnDefinition doneCol = new(new GridLength(0, GridUnitType.Star));
    readonly ColumnDefinition leftCol = new(new GridLength(1, GridUnitType.Star));
    readonly ContentView signalBadge = new();
    readonly View warning;
    readonly Grid analyzing;
    readonly Label analyzingText = Ui.Text("측정 결과를 분석하고 있어요", 18, C.Ink, true, 1.3, TextAlignment.Center);
    CancellationTokenSource? cts;
    bool started;
    bool finished;

    public ServerMeasuringPage()
    {
        warning = Ui.AmberCard("alert", "카메라 화면이 보이지 않아요", "얼굴이 카메라에 보이도록 정면을 바라봐 주세요.");
        warning.IsVisible = false;

        var head = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8 };
        head.Add(Ui.Text("02 / 측정 중", 14, C.Teal, true), 0, 0);
        var sq = Ui.Text("신호 품질", 13, C.Body);
        sq.VerticalOptions = LayoutOptions.Center;
        head.Add(sq, 1, 0);
        head.Add(signalBadge, 2, 0);
        SetSignal(false);

        var bar = new Grid { HeightRequest = 8, ColumnDefinitions = { doneCol, leftCol } };
        var track = new Border { BackgroundColor = C.Chip, StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 } };
        var fill = new Border { BackgroundColor = C.Teal, StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 } };
        bar.Add(track, 0, 0); Grid.SetColumnSpan(track, 2);
        bar.Add(fill, 0, 0);
        var progressHead = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        progressText.VerticalOptions = LayoutOptions.End;
        progressHead.Add(progressText, 0, 0);
        progressHead.Add(remainText, 1, 0);

        var help = Ui.Card(Ui.V(10,
                Ui.Text("상황별 안내", 14, C.Ink, true),
                Ui.H(10, Icons.Get("scan", 18, C.Body), Ui.Text("얼굴 이탈 시 · 얼굴을 가이드 안으로 맞춰 주세요.", 13, C.Body)),
                Ui.H(10, Icons.Get("sun", 18, C.Body), Ui.Text("조명 변화 시 · 일정한 밝기를 유지해 주세요.", 13, C.Body)),
                Ui.Text("현재 감지된 항목이 아닌, 상황별 도움말이에요.", 11, C.Body)),
            C.Surface, Colors.Transparent, 20, new Thickness(20, 18));

        var content = Ui.V(0,
            Ui.Gap(8), head, Ui.Gap(14), preview, Ui.Gap(20), progressHead, Ui.Gap(10), bar, Ui.Gap(10),
            Ui.Caption("진행률은 측정 정확도가 아니에요."), Ui.Gap(18), warning, Ui.Gap(12), help);

        var stop = new ActionButton("측정 중단", false).OnClick(() => _ = ConfirmStopAsync());
        var screen = Ui.Screen(Ui.TopBar("실시간 측정", () => _ = ConfirmStopAsync()), content, stop);

        analyzing = new Grid { BackgroundColor = C.Bg.WithAlpha(0.96f), IsVisible = false };
        analyzing.Add(Ui.V(16,
            new ActivityIndicator { IsRunning = true, Color = C.Teal, WidthRequest = 40, HeightRequest = 40 },
            analyzingText,
            Ui.Text("잠시만 기다려 주세요. 보통 1~2분 걸려요.", 13, C.Body, false, 1.3, TextAlignment.Center)));
        ((View)analyzing.Children[0]).VerticalOptions = LayoutOptions.Center;

        var root = new Grid();
        root.Add(screen);
        root.Add(analyzing);
        Content = root;
        UpdateProgress(0);
    }

    void SetSignal(bool ok)
        => signalBadge.Content = ok ? Ui.Badge("양호", C.Teal, C.Mint) : Ui.Badge("확인 필요", C.Amber, C.AmberBg);

    void UpdateProgress(double ratio)
    {
        int total = MeasurementConfig.DurationSeconds;
        int remain = (int)Math.Ceiling(total * (1 - ratio));
        progressText.Text = $"측정 진행 {(int)(ratio * 100)}%";
        remainText.Text = $"{remain}초 남음";
        doneCol.Width = new GridLength(Math.Max(ratio, 0.0001), GridUnitType.Star);
        leftCol.Width = new GridLength(Math.Max(1 - ratio, 0.0001), GridUnitType.Star);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (started) return;
        started = true;
        await RunAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!finished) cts?.Cancel();
        preview.Stop();
    }

    async Task RunAsync()
    {
        cts = new CancellationTokenSource();
        var capture = new MeasurementCapture { StartedAt = DateTime.Now, PlannedDurationSec = MeasurementConfig.DurationSeconds };
        bool cameraOk = await preview.StartAsync();
        SetSignal(cameraOk);
        warning.IsVisible = !cameraOk;
        if (cameraOk)
        {
            capture.VideoPath = await preview.StartRecordingAsync();
            if (capture.VideoPath is null)
            {
                // 녹화가 안 되면 30초를 기다려도 결과가 없으므로 바로 알리고 준비 화면으로 돌아간다
                finished = true;
                preview.Stop();
                await Notify("녹화를 시작하지 못했어요", preview.LastError ?? "앱을 다시 실행한 뒤 측정해 주세요.");
                await Nav.Replace(new PrepPage(useServer: true));
                return;
            }
        }

        int total = MeasurementConfig.DurationSeconds * 10;
        bool framesThroughout = cameraOk;
        try
        {
            for (int i = 0; i <= total; i++)
            {
                cts.Token.ThrowIfCancellationRequested();
                UpdateProgress(i / (double)total);
                if (i % 10 == 0)
                {
                    bool running = preview.IsRunning;
                    framesThroughout &= running;
                    SetSignal(running);
                    warning.IsVisible = !running;
                }
                if (i < total) await Task.Delay(100, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            await preview.StopRecordingAsync();
            DeleteQuietly(capture.VideoPath);
            return;
        }

        finished = true;
        await preview.StopRecordingAsync();
        preview.Stop();
        capture.PreviewRunning = framesThroughout;
        capture.OnStatus = text => MainThread.BeginInvokeOnMainThread(() => analyzingText.Text = text);
        analyzing.IsVisible = true;

        var outcome = await AnalyzeWithRetryAsync(capture);
        if (outcome is null) return;   // 안내 후 홈으로 이동했음
        if (outcome.IsHold) await Nav.Replace(new QualityHoldPage(outcome.HoldReason ?? HoldReason.LowSnr, useServer: true));
        else await Nav.Replace(new ResultPage(outcome.Record!));
    }

    /// <summary>
    /// 업로드·분석. 네트워크 오류 등으로 실패하면 다시 시도할 수 있다.
    /// 같은 capture(같은 ClientRequestId)로 다시 보내므로 서버에 측정이 두 번 생기지 않는다.
    /// null이면 결과 화면 대신 홈으로 이동한 것.
    /// </summary>
    async Task<AnalysisOutcome?> AnalyzeWithRetryAsync(MeasurementCapture capture)
    {
        while (true)
        {
            try { return await AppServices.Analysis.AnalyzeAsync(capture); }
            catch (AnalysisPendingException ex)
            {
                // 서버는 계속 분석 중. 끝나면 기록 탭에 나타난다.
                await Notify("분석이 조금 오래 걸리고 있어요", ex.Message);
                DeleteQuietly(capture.VideoPath);
                await MainTabsPage.GoHomeAsync(MainTabsPage.TabHistory);
                return null;
            }
            catch (ApiException ex) when (ex.StatusCode == 401)
            {
                DeleteQuietly(capture.VideoPath);
                await ServerErrors.ShowAsync(this, ex);
                return null;
            }
            catch (ApiException ex) when (ex.Code is "VIDEO_TOO_LARGE" or "CONSENT_REQUIRED" or "INVALID_VIDEO_METADATA" or "INVALID_VIDEO_SIZE" or "INVALID_VIDEO_TYPE"
                                       or "ANALYSIS_UNAVAILABLE" or "DAILY_LIMIT_EXCEEDED" or "TOO_MANY_IN_PROGRESS" or "MEASUREMENT_FAILED" or "ANALYSIS_FAILED")
            {
                // 다시 보내도 같은 결과인 오류 → 재시도 대신 안내 후 홈으로
                DeleteQuietly(capture.VideoPath);
                await Notify(ex.Code == "ANALYSIS_FAILED" ? "분석하지 못했어요" : "측정 결과를 보내지 못했어요", ex.Message);
                await MainTabsPage.GoHomeAsync();
                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WaveEye] analysis failed: {ex}");
                var message = ex is ApiException api ? api.Message : "결과를 받아오지 못했어요.";
                bool retry = await Dialog.ConfirmAsync(this, "측정 결과를 보내지 못했어요", message, "다시 시도", "홈으로 이동");
                if (retry) { analyzingText.Text = "다시 보내고 있어요"; continue; }
                DeleteQuietly(capture.VideoPath);
                await MainTabsPage.GoHomeAsync();
                return null;
            }
        }
    }

    async Task ConfirmStopAsync()
    {
        if (finished) return;
        var choice = await Dialog.ChooseAsync(this, "측정을 중단할까요?", null, "계속 측정하기", "처음부터 다시 측정", "홈으로 이동");
        if (choice == "처음부터 다시 측정") { cts?.Cancel(); await Nav.Replace(new PrepPage(useServer: true)); }
        else if (choice == "홈으로 이동") { cts?.Cancel(); await MainTabsPage.GoHomeAsync(); }
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this)) return true;
        _ = ConfirmStopAsync();
        return true;
    }

    static void DeleteQuietly(string? path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }
}
