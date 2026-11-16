using System.Diagnostics;
using WaveEye.Platforms.Android;
using WaveEye.Services.OnDevice;
using MShapes = Microsoft.Maui.Controls.Shapes;
using OnDeviceRecorder = WaveEye.Analysis.OnDeviceRecorder;

namespace WaveEye.Pages;

/// <summary>
/// [피그마 16] 실시간 측정(기기 안 분석): 카메라 미리보기 + 진행률·타이머 → 휴대폰에서 심박수·호흡수 계산 → 서버에 결과 저장 → 결과.
/// 영상을 녹화·업로드하지 않는다. 카메라 프레임마다
///   ① 얼굴 맞춤 원 안의 평균 색(심박수용)
///   ② 원 아래 어깨·가슴 상자를 흑백 96×48로 줄인 이미지(호흡수용, 서버 엔진과 같은 크기)
/// 를 기록기(OnDeviceRecorder)에 넣는다. 기록기는 ②를 녹화하면서 바로 가슴 움직임 숫자로 바꿔 둔다.
/// 30초가 차면 AppServices.Analysis(DeviceAnalysisService)가 분석 라이브러리(shared/WaveEye.Analysis)로 계산하고
/// 서버에 결과를 저장한다(POST /measurements DEVICE → device-result). 그래서 기록·추이에 서버 분석 결과와 똑같이 남는다.
/// 예전 서버 분석 흐름(녹화 → 업로드 → 분석 서버)은 ServerMeasuringPage(로고 7번 누르기)에 있다.
/// 화면 구성: 가을(proto/on-device e3b4dc4), 계산·서버 저장 연결: 백엔드 담당(2026-11-16).
/// </summary>
public sealed class MeasuringPage : WePage
{
    const int NoFrameWarnMs = 1000;           // 이 시간 동안 프레임이 없으면 "카메라 화면이 보이지 않아요"
    const int FirstFrameTimeoutSec = 6;        // 카메라를 켠 뒤 이 시간 안에 첫 프레임이 없으면 준비 화면으로
    const int StallExtraSec = 10;              // 30초 + 이 시간이 지나도 끝나지 않으면(프레임이 멈춤) 모은 값으로 계산

    // 카메라 화면 + 얼굴 원·가슴 상자: 측정 준비 화면(PrepPage)과 같은 부품이라 크기·보조선이 똑같다
    readonly LiveCameraStage stage = new();
    FrameAnalysisCameraView camera => stage.Camera;
    readonly OnDeviceRecorder recorder = OnDeviceSetup.CreateRecorder();   // 가슴 움직임 = OpenCV Farneback, 녹화하면서 계산
    readonly Label progressText = Ui.Text("측정 진행 0%", 15, C.Ink, true);
    readonly Label remainText = Ui.Text("", 24, C.Teal, true);
    readonly ColumnDefinition doneCol = new(new GridLength(0, GridUnitType.Star));
    readonly ColumnDefinition leftCol = new(new GridLength(1, GridUnitType.Star));
    readonly ContentView signalBadge = new();
    readonly View warning;
    readonly Grid analyzing;
    readonly Label analyzingText = Ui.Text("측정 결과를 계산하고 있어요", 18, C.Ink, true, 1.3, TextAlignment.Center);

    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Queue<long> recentTicks = new();  // 최근 1초 동안 들어온 프레임(clock 기준 ms)
    long lastFrameMs = -1;
    IDispatcherTimer? uiTimer;
    DateTime startedAt;
    long recordStartMs;
    bool started;
    bool finished;
    bool? signalShown;

    public MeasuringPage()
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
        var track = new Border { BackgroundColor = C.Chip, StrokeThickness = 0, StrokeShape = new MShapes.RoundRectangle { CornerRadius = 4 } };
        var fill = new Border { BackgroundColor = C.Teal, StrokeThickness = 0, StrokeShape = new MShapes.RoundRectangle { CornerRadius = 4 } };
        bar.Add(track, 0, 0); Grid.SetColumnSpan(track, 2);
        bar.Add(fill, 0, 0);
        var progressHead = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        progressText.VerticalOptions = LayoutOptions.End;
        progressHead.Add(progressText, 0, 0);
        progressHead.Add(remainText, 1, 0);

        var help = Ui.Card(Ui.V(10,
                Ui.Text("상황별 안내", 14, C.Ink, true),
                Ui.H(10, Icons.Get("scan", 18, C.Body), Ui.Text("얼굴 이탈 시 · 얼굴을 원 안으로 맞춰 주세요.", 13, C.Body)),
                Ui.H(10, Icons.Get("move", 18, C.Body), Ui.Text("호흡 측정 · 어깨·가슴을 아래 상자에 맞추고 움직이지 마세요.", 13, C.Body)),
                Ui.H(10, Icons.Get("sun", 18, C.Body), Ui.Text("조명 변화 시 · 일정한 밝기를 유지해 주세요.", 13, C.Body)),
                Ui.Text("현재 감지된 항목이 아닌, 상황별 도움말이에요.", 11, C.Body)),
            C.Surface, Colors.Transparent, 20, new Thickness(20, 18));

        var content = Ui.V(0,
            Ui.Gap(8), head, Ui.Gap(14), stage, Ui.Gap(20), progressHead, Ui.Gap(10), bar, Ui.Gap(10),
            Ui.Caption("진행률은 측정 정확도가 아니에요."), Ui.Gap(18), warning, Ui.Gap(12), help);

        var stop = new ActionButton("측정 중단", false).OnClick(() => _ = ConfirmStopAsync());
        var screen = Ui.Screen(Ui.TopBar("실시간 측정", () => _ = ConfirmStopAsync()), content, stop);

        analyzing = new Grid { BackgroundColor = C.Bg.WithAlpha(0.96f), IsVisible = false };
        analyzing.Add(Ui.V(16,
            new ActivityIndicator { IsRunning = true, Color = C.Teal, WidthRequest = 40, HeightRequest = 40 },
            analyzingText,
            Ui.Text("휴대폰에서 바로 계산해요. 잠시만 기다려 주세요.", 13, C.Body, false, 1.3, TextAlignment.Center)));
        ((View)analyzing.Children[0]).VerticalOptions = LayoutOptions.Center;

        var root = new Grid();
        root.Add(screen);
        root.Add(analyzing);
        Content = root;
        UpdateProgress(0);

        camera.SampleReady += OnSample;
        recorder.Completed += () => MainThread.BeginInvokeOnMainThread(() => _ = FinishAsync());
    }

    void SetSignal(bool ok)
    {
        if (signalShown == ok) return;   // 같은 배지를 매번 새로 만들지 않는다
        signalShown = ok;
        signalBadge.Content = ok ? Ui.Badge("양호", C.Teal, C.Mint) : Ui.Badge("확인 필요", C.Amber, C.AmberBg);
    }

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
        uiTimer?.Stop();
        if (!finished) recorder.Cancel();
        camera.Stop();
    }

    /// <summary>카메라 분석 스레드에서 호출: 프레임 수 세기 + 기록기에 넘기기.</summary>
    void OnSample(RgbSample s, byte[]? chest)
    {
        lock (recentTicks)
        {
            long now = clock.ElapsedMilliseconds;
            lastFrameMs = now;
            recentTicks.Enqueue(now);
            while (recentTicks.Count > 0 && now - recentTicks.Peek() > 1000) recentTicks.Dequeue();
        }
        recorder.Add(s, chest);
    }

    async Task RunAsync()
    {
        try
        {
            var permission = await Permissions.CheckStatusAsync<Permissions.Camera>();
            if (permission != PermissionStatus.Granted) throw new InvalidOperationException("카메라 권한이 필요해요.");
            await Task.Delay(300);   // 카메라 화면이 배치될 시간
            await camera.StartAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[WaveEye] camera start failed: {ex}");
            await GiveUpAsync("카메라를 시작하지 못했어요", ex.Message);
            return;
        }

        // 첫 프레임이 들어오면 30초 기록 시작(시간은 카메라 센서 시각 기준이라 화면이 잠깐 멈춰도 값은 이어서 쌓인다)
        var waitUntil = clock.ElapsedMilliseconds + FirstFrameTimeoutSec * 1000;
        while (Interlocked.Read(ref lastFrameMs) < 0)
        {
            if (finished) return;
            if (clock.ElapsedMilliseconds > waitUntil)
            {
                await GiveUpAsync("카메라 화면이 들어오지 않아요", "앱을 다시 실행한 뒤 측정해 주세요.");
                return;
            }
            await Task.Delay(100);
        }
        if (finished) return;

        startedAt = DateTime.Now;
        recordStartMs = clock.ElapsedMilliseconds;
        recorder.Start(camera.TargetFps);
        uiTimer = Dispatcher.CreateTimer();
        uiTimer.Interval = TimeSpan.FromMilliseconds(100);
        uiTimer.Tick += (_, _) => RefreshLive();
        uiTimer.Start();
    }

    /// <summary>초당 10번 화면 갱신(분석 스레드와 분리해 화면이 무거워도 값은 계속 쌓인다).</summary>
    void RefreshLive()
    {
        if (finished) return;
        long now = clock.ElapsedMilliseconds;
        int fps;
        bool frameRecently;
        lock (recentTicks)
        {
            while (recentTicks.Count > 0 && now - recentTicks.Peek() > 1000) recentTicks.Dequeue();
            fps = recentTicks.Count;
            frameRecently = now - lastFrameMs <= NoFrameWarnMs;
        }
        bool ok = frameRecently && fps >= 15;   // 초당 15장 미만이면 신호 계산이 불안정해진다
        SetSignal(ok);
        warning.IsVisible = !frameRecently;

        if (recorder.IsRecording)
        {
            UpdateProgress(Math.Clamp(recorder.ElapsedSeconds / MeasurementConfig.DurationSeconds, 0, 1));
            // 프레임이 멈춰 기록기가 스스로 끝나지 못하면, 모은 값으로 끝낸다(25초 미만이면 분석 서비스가 "끊김" 안내)
            // FinishAsync가 기록기를 멈추고 모은 값을 꺼낸다(Cancel은 모은 값을 버리므로 여기서 쓰지 않는다)
            if (now - recordStartMs > (MeasurementConfig.DurationSeconds + StallExtraSec) * 1000L)
                _ = FinishAsync();
        }
    }

    /// <summary>30초 끝: 카메라 끄기 → 휴대폰에서 계산 → 서버에 결과 저장 → 결과 또는 품질 확인 화면.</summary>
    async Task FinishAsync()
    {
        if (finished) return;
        finished = true;
        uiTimer?.Stop();
        UpdateProgress(1);
        camera.Stop();
        analyzing.IsVisible = true;

        // 기록기를 멈추고 남은 가슴 움직임 계산을 기다린 뒤(보통 수 ms) 모은 값을 꺼낸다
        var data = await recorder.FinishAsync();
        LogCapture(data);
        var capture = new MeasurementCapture
        {
            StartedAt = startedAt,
            PlannedDurationSec = MeasurementConfig.DurationSeconds,
            OnDevice = data,                                   // 값이 있으면 AppServices.Analysis가 휴대폰 분석으로 처리
            PreviewRunning = (data?.FrameCount ?? 0) > 0,
            OnStatus = text => MainThread.BeginInvokeOnMainThread(() => analyzingText.Text = text),
        };

        var outcome = await AnalyzeWithRetryAsync(capture);
        if (outcome is null) return;   // 안내 후 홈으로 이동했음
        if (outcome.IsHold) await Nav.Replace(new QualityHoldPage(outcome.HoldReason ?? HoldReason.LowSnr));
        else await Nav.Replace(new ResultPage(outcome.Record!));
    }

    /// <summary>
    /// 계산 + 서버 저장. 네트워크 오류 등으로 실패하면 다시 시도할 수 있다.
    /// 같은 capture로 다시 보내므로 계산을 다시 하지 않고, 서버에도 측정이 두 번 생기지 않는다(같은 clientRequestId, 결과 재전송은 저장된 결과 반환).
    /// null이면 결과 화면 대신 홈으로 이동한 것. (서버 측정 화면 ServerMeasuringPage의 같은 메서드에서 영상 처리만 뺀 것)
    /// </summary>
    async Task<AnalysisOutcome?> AnalyzeWithRetryAsync(MeasurementCapture capture)
    {
        while (true)
        {
            try { return await AppServices.Analysis.AnalyzeAsync(capture); }
            catch (ApiException ex) when (ex.StatusCode == 401)
            {
                await ServerErrors.ShowAsync(this, ex);
                return null;
            }
            catch (ApiException ex) when (ex.Code is "CONSENT_REQUIRED" or "ANALYSIS_UNAVAILABLE" or "DAILY_LIMIT_EXCEEDED" or "TOO_MANY_IN_PROGRESS"
                                       or "MEASUREMENT_FAILED" or "ANALYSIS_FAILED"
                                       // 휴대폰 분석 결과를 서버가 거절한 경우(다시 보내도 같음). UNKNOWN_ENGINE은 서버 문구가 "앱 업데이트" 안내
                                       or "UNKNOWN_ENGINE" or "INVALID_CAPTURE" or "INVALID_SEGMENTS" or "NOT_DEVICE_MEASUREMENT")
            {
                // 다시 보내도 같은 결과인 오류 → 재시도 대신 안내 후 홈으로
                await Notify(ex.Code == "ANALYSIS_FAILED" ? "분석하지 못했어요" : "측정 결과를 저장하지 못했어요", ex.Message);
                await MainTabsPage.GoHomeAsync();
                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WaveEye] on-device save failed: {ex}");
                var message = ex is ApiException api ? api.Message : "결과를 저장하지 못했어요.";
                bool retry = await Dialog.ConfirmAsync(this, "측정 결과를 저장하지 못했어요", message, "다시 시도", "홈으로 이동");
                if (retry) { analyzingText.Text = "다시 보내고 있어요"; continue; }
                await MainTabsPage.GoHomeAsync();
                return null;
            }
        }
    }

    /// <summary>측정 품질 확인용 기록(logcat 태그 WaveEye/ondevice). 숫자만 남긴다(얼굴 이미지·색 값 없음).</summary>
    static void LogCapture(WaveEye.Analysis.OnDeviceCaptureData? data)
    {
        if (data is null) { global::Android.Util.Log.Warn("WaveEye/ondevice", "기록 없음(취소됨)"); return; }
        var t = data.TimesSec();
        double seconds = t.Length > 1 ? t[^1] : 0;
        global::Android.Util.Log.Info("WaveEye/ondevice",
            $"기록 끝: 프레임 {data.FrameCount}장 · {seconds:0.00}초 · 평균 {(seconds > 0 ? (data.FrameCount - 1) / seconds : 0):0.0}fps (목표 {data.TargetFps}) · " +
            $"가슴 없음 {data.ChestPresent.Count(p => !p)}장");
    }

    /// <summary>측정을 시작할 수 없을 때: 안내 후 준비 화면으로.</summary>
    async Task GiveUpAsync(string title, string message)
    {
        finished = true;
        recorder.Cancel();
        camera.Stop();
        await Notify(title, message);
        await Nav.Replace(new PrepPage());
    }

    async Task ConfirmStopAsync()
    {
        if (finished) return;
        var choice = await Dialog.ChooseAsync(this, "측정을 중단할까요?", null, "계속 측정하기", "처음부터 다시 측정", "홈으로 이동");
        if (finished) return;   // 고르는 동안 30초가 끝났으면 결과 화면으로 가는 중
        if (choice == "처음부터 다시 측정") { Abort(); await Nav.Replace(new PrepPage()); }
        else if (choice == "홈으로 이동") { Abort(); await MainTabsPage.GoHomeAsync(); }
    }

    void Abort()
    {
        finished = true;
        uiTimer?.Stop();
        recorder.Cancel();
        camera.Stop();
    }

    protected override bool OnBackButtonPressed()
    {
        if (Dialog.TryDismiss(this)) return true;
        _ = ConfirmStopAsync();
        return true;
    }
}
