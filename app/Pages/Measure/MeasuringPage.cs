using System.Diagnostics;
using WaveEye.Platforms.Android;
using WaveEye.Services.OnDevice;
using MShapes = Microsoft.Maui.Controls.Shapes;
using OnDeviceRecorder = WaveEye.Analysis.OnDeviceRecorder;
using StreamRateMonitor = WaveEye.Analysis.StreamRateMonitor;
using StreamReading = WaveEye.Analysis.StreamReading;
using LiveStatus = WaveEye.Analysis.LiveStatus;
using LiveValue = WaveEye.Analysis.LiveValue;
using StreamWave = WaveEye.Analysis.StreamWave;

namespace WaveEye.Pages;

/// <summary>
/// [피그마 16] 실시간 측정(기기 안 분석): 카메라 미리보기 + 진행률·타이머 → 휴대폰에서 심박수·호흡수 계산 → 서버에 결과 저장 → 결과.
/// 영상을 녹화·업로드하지 않는다. 카메라 프레임마다
///   ① 얼굴 맞춤 원 안의 평균 색(심박수용)
///   ② 원 아래 어깨·가슴 상자를 흑백 96×48로 줄인 이미지(호흡수용, 서버 엔진과 같은 크기)
/// 를 기록기(OnDeviceRecorder)에 넣는다. 기록기는 ②를 녹화하면서 바로 가슴 움직임 숫자로 바꿔 둔다.
/// 고른 측정 길이(30초·1분·3분·5분, 2026-12-01 멘토링)가 차면 AppServices.Analysis(DeviceAnalysisService)가 분석 라이브러리(shared/WaveEye.Analysis)로 계산하고
/// 서버에 결과를 저장한다(POST /measurements DEVICE → device-result). 그래서 기록·추이에 서버 분석 결과와 똑같이 남는다.
/// 측정 중에는 재홍의 스트리밍 엔진(ai/engine/stream.py, PR #33)을 옮긴 StreamRateMonitor로 1초마다 심박수(10초부터)·
/// 호흡수(13·15·20·25·30초에 계산)를 보여 주고, 0.2초마다 맥박(최근 6초)·호흡(최근 15초) 파형을 그린다(StreamWave).
/// 퍼짐이 작으면(안정) 진한 숫자, 아니면 흐린 숫자("추정 중"). 모두 참고용이며 저장하지 않는다.
/// (11-18에 만든 LiveRateMonitor·LiveWave는 shared에 남아 있어 되돌릴 수 있다)
/// 예전 서버 분석 흐름(녹화 → 업로드 → 분석 서버)은 ServerMeasuringPage(로고 7번 누르기)에 있다.
/// 화면 구성: 가을(proto/on-device e3b4dc4), 계산·서버 저장 연결: 백엔드 담당(2026-11-16).
/// </summary>
public sealed class MeasuringPage : WePage
{
    const int NoFrameWarnMs = 1000;           // 이 시간 동안 프레임이 없으면 "카메라 화면이 보이지 않아요"
    const int FirstFrameTimeoutSec = 6;        // 카메라를 켠 뒤 이 시간 안에 첫 프레임이 없으면 준비 화면으로
    const int StallExtraSec = 10;              // 측정 길이 + 이 시간이 지나도 끝나지 않으면(프레임이 멈춤) 모은 값으로 계산
    const int LiveEveryMs = 1000;              // 실시간 심박수·호흡수 계산 간격
    const int WaveEveryMs = 200;               // 실시간 파형 갱신 간격(초당 5번, 계산 수 ms)

    // 카메라 화면 + 얼굴 원·가슴 상자: 측정 준비 화면(PrepPage)과 같은 부품이라 크기·보조선이 똑같다
    readonly LiveCameraStage stage = new();
    FrameAnalysisCameraView camera => stage.Camera;
    readonly int durationSec;                  // 이번 측정 길이(준비 화면에서 고름)
    readonly OnDeviceRecorder recorder;        // 가슴 움직임 = OpenCV Farneback, 녹화하면서 계산
    readonly Label progressText = Ui.Text("측정 진행 0%", 15, C.Ink, true);
    readonly Label remainText = Ui.Text("", 24, C.Teal, true);
    readonly ColumnDefinition doneCol = new(new GridLength(0, GridUnitType.Star));
    readonly ColumnDefinition leftCol = new(new GridLength(1, GridUnitType.Star));
    readonly ContentView signalBadge = new();
    readonly View warning;
    readonly Grid analyzing;
    // 실시간 심박수·호흡수(참고용). 계산은 화면 스레드가 아닌 곳에서 1초마다, 한 번에 하나만
    readonly StreamRateMonitor live = new();
    readonly Label hrLive = LiveNumber(), rrLive = LiveNumber();
    readonly Label hrLiveNote = LiveNote(), rrLiveNote = LiveNote();
    readonly LiveWaveLine hrWave = new(C.CameraGuide, 12), rrWave = new(C.CameraGuide, 12);
    int liveBusy;                              // 1 = 계산 중(Interlocked)
    long lastLiveMs = -LiveEveryMs;
    int waveBusy;
    long lastWaveMs = -WaveEveryMs;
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

    public MeasuringPage(int durationSeconds = MeasurementConfig.DurationSeconds)
    {
        durationSec = durationSeconds;
        recorder = OnDeviceSetup.CreateRecorder(durationSeconds);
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
                Ui.IconLine(Icons.Get("scan", 18, C.Body), Ui.Text("얼굴 이탈 시 · 얼굴을 원 안으로 맞춰 주세요.", 13, C.Body)),
                Ui.IconLine(Icons.Get("move", 18, C.Body), Ui.Text("호흡 측정 · 휴대폰은 고정, 상자에는 어깨·가슴만 들어오게 하고 움직이지 마세요.", 13, C.Body)),
                Ui.IconLine(Icons.Get("sun", 18, C.Body), Ui.Text("조명 변화 시 · 일정한 밝기를 유지해 주세요.", 13, C.Body)),
                Ui.Text("현재 감지된 항목이 아닌, 상황별 도움말이에요.", 11, C.Body)),
            C.Surface, Colors.Transparent, 20, new Thickness(20, 18));

        // 실시간 값은 카메라 화면 위쪽(머리 위 빈 곳)에 반투명 표시로 올린다.
        // 카메라 아래에 카드로 두면 화면이 길어져 진행률 막대나 숫자가 "측정 중단" 버튼에 가려졌다(2026-11-18 실기기 확인)
        // 표시 아래에 파형을 붙여 숫자가 나오기 전부터 "신호를 잡고 있다"는 것을 보여 준다.
        // 높이는 얼굴 원 위 여백(56) 안에 들어가게: 위 여백 6 + 표시 약 47(파형 12). 폭은 150으로 고정해 숫자가 바뀌어도 크기가 그대로이고,
        // 두 표시 사이를 띄워 하나로 붙어 보이지 않게 한다(2026-11-18 실기기 화면: 폭 156·파형 16이면 가운데가 붙고 얼굴 원 위쪽을 살짝 가림)
        var liveRow = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 12, Margin = new Thickness(12, 6, 12, 0), InputTransparent = true };
        liveRow.Add(LivePill("heart", "심박", hrLive, hrLiveNote, hrWave, LayoutOptions.Start), 0, 0);
        liveRow.Add(LivePill("wind", "호흡", rrLive, rrLiveNote, rrWave, LayoutOptions.End), 1, 0);
        stage.AddTopOverlay(liveRow);
        ShowLive(live.Update(null, 0));

        var content = Ui.V(0,
            Ui.Gap(8), head, Ui.Gap(14), stage, Ui.Gap(14), progressHead, Ui.Gap(8), bar, Ui.Gap(8),
            Ui.Caption("측정 중 값은 참고용이에요. 최종 결과는 측정이 끝나면 나와요. 진행률은 측정 정확도가 아니에요."),
            Ui.Gap(18), warning, Ui.Gap(12), help);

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

    static Label LiveNumber() => Ui.Text("", 18, Colors.White, true, 1.0);
    static Label LiveNote() => Ui.Text("", 12, Colors.White, false, 1.0);

    /// <summary>카메라 위 실시간 값 표시 하나: [아이콘] 심박 77 BPM + 아래 파형. 값이 없을 때는 숫자 대신 상태(3초 후, 세는 중 등)</summary>
    static View LivePill(string icon, string name, Label number, Label note, LiveWaveLine wave, LayoutOptions align)
    {
        var title = Ui.Text(name, 12, Colors.White, true, 1.0);
        foreach (var l in new[] { title, number, note }) l.VerticalOptions = LayoutOptions.Center;
        // 아이콘은 24 크기로 그린 뒤 화면에서만 0.75배로 줄인다. 15 크기로 바로 그리면 하트 윗부분 곡선(호)이 안드로이드에서 빠져
        // 체크(✓)처럼 보였다(2026-11-18 실기기). 24는 홈 화면 카드에서 정상으로 보이는 크기.
        var glyph = Icons.Get(icon, 24, C.CameraGuide);
        glyph.Scale = 0.75;
        glyph.Margin = new Thickness(-3, -3);
        var row = Ui.H(5, glyph, title, number, note);
        return new Border
        {
            Content = Ui.V(2, row, wave),
            BackgroundColor = C.DarkBand,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 14 },
            Padding = new Thickness(10, 4, 10, 5),
            WidthRequest = 150,
            HorizontalOptions = align,
        };
    }

    /// <summary>
    /// 실시간 값 표시. 안정 → "77 BPM", 아직 흔들림(심박 처음 4초·퍼짐 큼, 호흡 창 20초 전) → 흐린 "77 추정 중",
    /// 아직 모으는 중 → "3초 후", 계산 실패·가슴이 안 보임 → 짧은 이유.
    /// </summary>
    void ShowLive(StreamReading r)
    {
        ShowOne(r.Hr, hrLive, hrLiveNote, "BPM", "얼굴을 원에", "확인 중");
        ShowOne(r.Rr, rrLive, rrLiveNote, "회/분", "가슴을 상자에", "확인 중");

        static void ShowOne(LiveValue v, Label number, Label note, string unit, string roiHint, string unclearHint)
        {
            bool hasValue = v.Status is LiveStatus.Value or LiveStatus.Preview;
            number.IsVisible = hasValue;
            number.Text = hasValue ? v.Bpm!.Value.ToString() : "";
            number.TextColor = v.Status == LiveStatus.Preview ? Colors.White.WithAlpha(0.55f) : Colors.White;
            note.Text = v.Status switch
            {
                LiveStatus.Value => unit,
                LiveStatus.Preview => "추정 중",
                LiveStatus.Unclear => v.Reason == WaveEye.Analysis.HoldReason.RoiLost ? roiHint : unclearHint,
                _ => $"{Math.Max(v.SecondsLeft, 1)}초 후",
            };
        }
    }

    /// <summary>
    /// 1초마다 기록기의 최근 구간을 복사해 실시간 값을 계산한다(약 3ms). 화면 스레드에서 계산하지 않고,
    /// 앞 계산이 끝나지 않았으면 이번은 건너뛴다(느린 휴대폰에서 계산이 쌓이지 않도록).
    /// </summary>
    void RequestLive(long now)
    {
        if (now - lastLiveMs < LiveEveryMs) return;
        if (Interlocked.CompareExchange(ref liveBusy, 1, 0) != 0) return;
        lastLiveMs = now;
        _ = Task.Run(() =>
        {
            try
            {
                var watch = Stopwatch.StartNew();
                double elapsed = recorder.ElapsedSeconds;
                var reading = live.Update(recorder.SnapshotRecent(live.Options.SnapshotSec), elapsed);
                LogLive(elapsed, reading, watch.ElapsedMilliseconds);
                MainThread.BeginInvokeOnMainThread(() => { if (!finished) ShowLive(reading); });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"live estimate failed: {ex}");
            }
            finally
            {
                Interlocked.Exchange(ref liveBusy, 0);
            }
        });
    }

    /// <summary>
    /// 0.2초마다 맥박·호흡 파형을 다시 그린다(계산 수 ms, 화면 스레드 밖). 앞 계산이 끝나지 않았으면 건너뛴다.
    /// </summary>
    void RequestWave(long now)
    {
        if (now - lastWaveMs < WaveEveryMs) return;
        if (Interlocked.CompareExchange(ref waveBusy, 1, 0) != 0) return;
        lastWaveMs = now;
        _ = Task.Run(() =>
        {
            try
            {
                var all = recorder.SnapshotRecent(StreamWave.SnapshotSec);
                var pulse = StreamWave.Pulse(all, 90);
                var breath = StreamWave.Breath(all, 90);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (finished) return;
                    hrWave.SetValues(pulse);
                    rrWave.SetValues(breath);
                });
            }
            catch (Exception ex)
            {
                AppLog.Warn($"live wave failed: {ex}");
            }
            finally
            {
                Interlocked.Exchange(ref waveBusy, 0);
            }
        });
    }

    /// <summary>
    /// 실시간 값 확인용 기록(logcat 태그 WaveEye/live). 숫자만 남긴다.
    /// "이번" = 이번 계산값, "뚜렷" = 리듬 뚜렷함, "판정" = 최종 결과 기준이었다면 숨겼을 이유(표시는 그대로 함), "퍼짐" = 최근 계산값의 최대-최소
    /// </summary>
    static void LogLive(double elapsed, StreamReading r, long ms)
    {
        static string D(LiveValue v) => $"이번 {(v.Raw is { } raw ? raw.ToString("0.0") : "-")}, 뚜렷 {(v.Ratio is { } q ? q.ToString("0.00") : "-")}{(v.Reason is { } why && v.Status != LiveStatus.Unclear ? $", 판정 {why}" : "")}";
        static string S(LiveValue v) => v.Status switch
        {
            LiveStatus.Value => $"{v.Bpm}({D(v)})",
            LiveStatus.Preview => $"~{v.Bpm}({D(v)})",
            LiveStatus.Unclear => $"--({v.Reason})",
            _ => "대기",
        };
        static string F(double? x) => x is { } v ? v.ToString("0.0") : "-";
        global::Android.Util.Log.Info("WaveEye/live",
            $"{elapsed:0.0}초: 심박 {S(r.Hr)} 중앙 {F(r.HrMedian)}{(r.HrHeld ? " 제한중" : "")} 퍼짐 {F(r.HrSpread)}{(r.HrIssue is { } hi ? " 문제 " + hi : "")} · 호흡 {S(r.Rr)} 창 {F(r.RrWindowSec)} 퍼짐 {F(r.RrSpread)}{(r.RrIssue is { } ri ? " 문제 " + ri : "")} · 박동 {r.Beats} · 숨 {r.Breaths} · 계산 {ms}ms");
    }

    void UpdateProgress(double ratio)
    {
        int remain = (int)Math.Ceiling(durationSec * (1 - ratio));
        progressText.Text = $"측정 진행 {(int)(ratio * 100)}%";
        remainText.Text = $"{MeasurementConfig.RemainLabel(remain)} 남음";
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
        KeepScreenOn(false);
    }

    /// <summary>측정 중에는 화면이 꺼지지 않게 한다. 휴대폰 화면 꺼짐 시간이 30초~1분이면 1·3·5분 측정 도중 화면이 꺼져 카메라가 멈춘다</summary>
    static void KeepScreenOn(bool on)
    {
        try { DeviceDisplay.Current.KeepScreenOn = on; }
        catch (Exception ex) { AppLog.Warn($"keep screen on failed: {ex.Message}"); }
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
            KeepScreenOn(true);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"camera start failed: {ex}");
            await GiveUpAsync("카메라를 시작하지 못했어요", ex.Message);
            return;
        }

        // 첫 프레임이 들어오면 기록 시작(시간은 카메라 센서 시각 기준이라 화면이 잠깐 멈춰도 값은 이어서 쌓인다)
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
            UpdateProgress(Math.Clamp(recorder.ElapsedSeconds / durationSec, 0, 1));
            RequestLive(now);
            RequestWave(now);
            // 프레임이 멈춰 기록기가 스스로 끝나지 못하면, 모은 값으로 끝낸다(25초 미만이면 분석 서비스가 "끊김" 안내)
            // FinishAsync가 기록기를 멈추고 모은 값을 꺼낸다(Cancel은 모은 값을 버리므로 여기서 쓰지 않는다)
            if (now - recordStartMs > (durationSec + StallExtraSec) * 1000L)
                _ = FinishAsync();
        }
    }

    /// <summary>측정 끝: 카메라 끄기 → 휴대폰에서 계산 → 서버에 결과 저장 → 결과 또는 품질 확인 화면.</summary>
    async Task FinishAsync()
    {
        if (finished) return;
        finished = true;
        uiTimer?.Stop();
        UpdateProgress(1);
        camera.Stop();
        KeepScreenOn(false);
        analyzing.IsVisible = true;

        // 기록기를 멈추고 남은 가슴 움직임 계산을 기다린 뒤(보통 수 ms) 모은 값을 꺼낸다
        var data = await recorder.FinishAsync();
        LogCapture(data);
        LogIssues(live.FinalIssues());
        var capture = new MeasurementCapture
        {
            StartedAt = startedAt,
            PlannedDurationSec = durationSec,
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
                AppLog.Warn($"on-device save failed: {ex}");
                var message = ex is ApiException api ? api.Message : "결과를 저장하지 못했어요.";
                bool retry = await Dialog.ConfirmAsync(this, "측정 결과를 저장하지 못했어요", message, "다시 시도", "홈으로 이동");
                if (retry) { analyzingText.Text = "다시 보내고 있어요"; continue; }
                await MainTabsPage.GoHomeAsync();
                return null;
            }
        }
    }

    /// <summary>측정 품질 확인용 기록(logcat 태그 WaveEye/ondevice). 숫자만 남긴다(얼굴 이미지·색 값 없음).</summary>
    /// <summary>측정 중 나온 문제 코드 요약(재홍 PR #44, stream.py finish()의 issues와 같은 모양). 결과 화면 안내는 최종 구간으로 정한다(MeasurementGuide)</summary>
    static void LogIssues(WaveEye.Analysis.StreamIssues i)
    {
        static string C(IReadOnlyDictionary<string, int> c) => c.Count == 0 ? "-" : string.Join(",", c.Select(kv => $"{kv.Key}:{kv.Value}"));
        global::Android.Util.Log.Info("WaveEye/live", $"측정 문제: 대표 {i.Main ?? "-"} · 마지막 심박 {i.LastHr ?? "-"} 호흡 {i.LastRr ?? "-"} · 횟수 심박 {C(i.HrCounts)} 호흡 {C(i.RrCounts)}");
    }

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
        // 고르는 동안에도 측정은 멈추지 않는다(멈췄다 이으면 중간이 빈다). 측정 시간이 끝나면 결과 화면으로 넘어가므로 미리 알려 준다
        var choice = await Dialog.ChooseAsync(this, "측정을 중단할까요?", "고르는 동안에도 측정은 계속돼요. 측정 시간이 끝나면 결과 화면으로 넘어가요.",
            "계속 측정하기", "처음부터 다시 측정", "홈으로 이동");
        if (finished) return;   // 고르는 동안 측정 시간이 끝났으면 결과 화면으로 가는 중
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
