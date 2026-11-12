using System.Diagnostics;
using System.Globalization;
using WaveEye.Services.OnDevice;
using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Pages;

/// <summary>
/// [시험판 proto/on-device 전용] 숨은 시험 화면. 들어가는 법: 로고(소개·로그인·홈 상단 WaveEye)를 빠르게 7번 누르기.
/// 서버 측정 흐름과 별개다(업로드·분석 서버·DB를 쓰지 않음). 기존 측정 화면은 그대로다.
///   ② 미리보기 + 프레임 분석, 초당 처리 장수 표시
///   ③ 가운데 얼굴 맞춤 원 안의 평균 색을 30초 동안 쌓기(끊김 확인)
///   ④ 30초가 끝나면 파일로 저장 → 공유
///   ⑤ 심박수 라이브러리 결과와 '촬영 종료 → 결과'까지 걸린 시간
///   ⑥ 시험표에 붙일 한 줄 복사
/// </summary>
public sealed class OnDeviceTestPage : WePage
{
    const double RoiRadius = 105;   // 화면의 얼굴 맞춤 원 반지름(dp)
    static int runNumber;           // 앱을 켠 뒤 몇 번째 기록인지(시험표 '회차')

    readonly FrameAnalysisCameraView camera = new() { RoiRadius = RoiRadius };
    readonly OnDeviceRecorder recorder = new();
    readonly Label fpsBadge = Ui.Text("초당 처리 -- 장", 13, Colors.White, true);
    readonly Label status = Ui.Text("카메라를 준비하고 있어요", 14, C.Ink, true);
    readonly Label detail = Ui.Text("", 12, C.Body, false, 1.5);
    readonly Label rgb = Ui.Text("R -- · G -- · B --", 12, C.Body);
    readonly ProgressBar progress = new() { ProgressColor = C.Teal, Progress = 0 };
    readonly SparkLine spark = new();
    readonly ActionButton start = new("30초 기록 시작", true, "camera");
    readonly ActionButton share = new("파일 공유", false, "report");
    readonly ActionButton copyRow = new("시험표 한 줄 복사", false, "check");
    readonly Label resultHr = Ui.Text("-", 28, C.Ink, true, 1.1);
    readonly Label resultTime = Ui.Text("", 13, C.Body);
    readonly Border resultCard;

    readonly Queue<long> recentTicks = new();     // 최근 1초 동안 처리한 프레임(화면 시계, ms)
    readonly Stopwatch clock = Stopwatch.StartNew();
    IDispatcherTimer? uiTimer;
    RgbSample last;
    string? savedPath;
    string tableRow = "";
    DateTime startedAt;
    bool started;

    public OnDeviceTestPage()
    {
        // ── 카메라 + 얼굴 맞춤 원 + 초당 처리 장수
        var stage = new Grid { HeightRequest = 380, BackgroundColor = Color.FromArgb("#1E2D3C") };
        stage.Add(camera);
        stage.Add(new GraphicsView { Drawable = new RoiCircle(RoiRadius), InputTransparent = true });
        var badge = new Border
        {
            BackgroundColor = C.DarkBand, StrokeThickness = 0, Padding = new Thickness(12, 6),
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 12 },
            HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start, Margin = 12,
            Content = fpsBadge,
        };
        stage.Add(badge);
        var stageBorder = new Border { Content = stage, StrokeThickness = 0, StrokeShape = new MShapes.RoundRectangle { CornerRadius = 24 } };

        var info = Ui.Card(Ui.V(8, status, progress, detail, rgb, spark), C.Surface, C.Line, 20, new Thickness(18, 16));

        resultCard = Ui.Card(Ui.V(6,
                Ui.Text("심박수 (기기 안 계산)", 13, C.Body),
                Ui.H(6, resultHr, Ui.Text("bpm", 13, C.Body)),
                resultTime),
            C.Mint, Colors.Transparent, 20, new Thickness(18, 16));
        resultCard.IsVisible = false;

        start.Clicked += (_, _) => StartRecording();
        share.Clicked += async (_, _) => await ShareAsync();
        copyRow.Clicked += async (_, _) => { await Clipboard.Default.SetTextAsync(tableRow); await Notify("복사했어요", "시험표(app/docs/ONDEVICE_PROTO.md)에 붙여 넣으세요.\n\n" + tableRow); };
        share.IsVisible = copyRow.IsVisible = false;

        var content = Ui.V(0,
            Ui.Gap(4), Ui.Eyebrow("시험판 · proto/on-device"), Ui.Gap(6),
            Ui.Title("기기 안 프레임 분석 시험", 22), Ui.Gap(6),
            Ui.Body("녹화·업로드 없이, 원 안의 평균 색을 30초 동안 모아요. 얼굴을 원에 맞추고 움직이지 마세요."),
            Ui.Gap(14), stageBorder, Ui.Gap(12), info, Ui.Gap(12), resultCard);

        Content = Ui.Screen(Ui.TopBar("온디바이스 시험", () => _ = Nav.Pop()), content, Ui.V(10, start, share, copyRow));

        camera.SampleReady += OnSample;
        recorder.Completed += () => MainThread.BeginInvokeOnMainThread(async () => await FinishAsync());
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (uiTimer is null)
        {
            uiTimer = Dispatcher.CreateTimer();
            uiTimer.Interval = TimeSpan.FromMilliseconds(250);
            uiTimer.Tick += (_, _) => RefreshLive();
        }
        uiTimer.Start();
        if (started) return;
        started = true;
        try
        {
            var permission = await Permissions.CheckStatusAsync<Permissions.Camera>();
            if (permission != PermissionStatus.Granted) permission = await Permissions.RequestAsync<Permissions.Camera>();
            if (permission != PermissionStatus.Granted) { status.Text = "카메라 권한이 필요해요"; start.Enabled = false; return; }
            await Task.Delay(300);   // 카메라 화면이 배치될 시간
            await camera.StartAsync();
            status.Text = $"준비됐어요 · 목표 {camera.TargetFps}fps";
        }
        catch (Exception ex)
        {
            status.Text = "카메라를 시작하지 못했어요";
            detail.Text = ex.Message;
            start.Enabled = false;
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        uiTimer?.Stop();
        recorder.Cancel();
        camera.Stop();
        started = false;
    }

    /// <summary>카메라 분석 스레드에서 호출: 처리 장수 세기 + 기록기에 넘기기.</summary>
    void OnSample(RgbSample s)
    {
        lock (recentTicks)
        {
            long now = clock.ElapsedMilliseconds;
            recentTicks.Enqueue(now);
            while (recentTicks.Count > 0 && now - recentTicks.Peek() > 1000) recentTicks.Dequeue();
        }
        last = s;
        recorder.Add(s);
        spark.Push(s.G);
    }

    /// <summary>초당 4번 화면 갱신(분석 스레드와 분리해 화면이 무거워도 값은 계속 쌓인다).</summary>
    void RefreshLive()
    {
        int fps;
        lock (recentTicks)
        {
            long now = clock.ElapsedMilliseconds;
            while (recentTicks.Count > 0 && now - recentTicks.Peek() > 1000) recentTicks.Dequeue();
            fps = recentTicks.Count;
        }
        fpsBadge.Text = $"초당 처리 {fps} 장";
        if (last.Pixels > 0) rgb.Text = $"R {last.R:0.0} · G {last.G:0.0} · B {last.B:0.0} · 처리 {last.ProcessMs:0.0}ms";
        spark.Invalidate();

        if (recorder.IsRecording)
        {
            double sec = recorder.ElapsedSeconds;
            progress.Progress = Math.Clamp(sec / OnDeviceRecorder.DurationSeconds, 0, 1);
            var st = TraceStats.From(recorder.Snapshot());
            status.Text = $"기록 중 · {sec:0.0}초 / {OnDeviceRecorder.DurationSeconds}초";
            detail.Text = $"쌓인 장수 {st.Frames} · 평균 {st.AvgFps:0.0}fps · 가장 긴 간격 {st.MaxGapMs:0}ms · 끊김 {st.Gaps}회";
        }
    }

    void StartRecording()
    {
        if (!start.Enabled || recorder.IsRecording) return;
        savedPath = null;
        resultCard.IsVisible = share.IsVisible = copyRow.IsVisible = false;
        progress.Progress = 0;
        startedAt = DateTime.Now;
        recorder.Start();
        start.Enabled = false;
        start.Text = "기록 중…";
    }

    /// <summary>30초 끝: 파일 저장 → 심박수 계산(라이브러리) → 걸린 시간 표시.</summary>
    async Task FinishAsync()
    {
        var stopwatch = Stopwatch.StartNew();   // 촬영 종료 → 결과까지
        var samples = recorder.Snapshot();
        var stats = TraceStats.From(samples);
        progress.Progress = 1;
        status.Text = "기록 끝 · 파일을 만들고 있어요";
        detail.Text = $"쌓인 장수 {stats.Frames} · 평균 {stats.AvgFps:0.0}fps · 가장 긴 간격 {stats.MaxGapMs:0}ms · 끊김 {stats.Gaps}회 · 프레임당 {stats.AvgProcessMs:0.0}ms";

        string fileMs = "-", hrText = "-", hrMs = "-";
        try
        {
            var path = Path.Combine(FileSystem.CacheDirectory, OnDeviceCsv.FileName(startedAt));
            var frame = camera.LastFrame;
            await Task.Run(() => OnDeviceCsv.SaveZip(path, samples, frame, stats, startedAt));   // rgb.csv + meta.json
            savedPath = path;
            fileMs = $"{stopwatch.Elapsed.TotalMilliseconds:0}";
        }
        catch (Exception ex) { detail.Text += $"\n파일 저장 실패: {ex.Message}"; }

        var estimator = OnDeviceHeartRate.Estimator;
        double? bpm = null;
        if (estimator != null)
        {
            var hrWatch = Stopwatch.StartNew();
            try { bpm = await Task.Run(() => estimator.EstimateBpm(samples, stats.AvgFps)); }
            catch (Exception ex) { detail.Text += $"\n심박수 계산 오류: {ex.Message}"; }
            hrMs = $"{hrWatch.Elapsed.TotalMilliseconds:0}";
        }
        var totalMs = stopwatch.Elapsed.TotalMilliseconds;

        resultHr.Text = estimator is null ? "라이브러리 연결 전" : bpm?.ToString("0.0") ?? "계산 불가";
        resultHr.FontSize = estimator is null ? 18 : 28;
        hrText = bpm?.ToString("0.0") ?? (estimator is null ? "연결 전" : "계산 불가");
        resultTime.Text = estimator is null
            ? $"촬영 종료 → 파일 저장까지 {totalMs:0}ms (심박수 라이브러리를 붙이면 계산 시간도 표시돼요)"
            : $"촬영 종료 → 결과까지 {totalMs:0}ms (파일 {fileMs}ms + 계산 {hrMs}ms) · {estimator.Name}";
        resultCard.IsVisible = true;

        runNumber++;
        var inv = CultureInfo.InvariantCulture;
        tableRow = string.Join(" | ", new[]
        {
            "", DeviceInfo.Current.Model, runNumber.ToString(), DateTime.Now.ToString("MM-dd HH:mm"),
            camera.TargetFps.ToString(), stats.AvgFps.ToString("0.0", inv), stats.Frames.ToString(),
            stats.MaxGapMs.ToString("0", inv), stats.Gaps.ToString(), savedPath != null ? "O" : "X",
            hrText, totalMs.ToString("0", inv), "",
        }).Trim();

        status.Text = savedPath != null ? "저장했어요 · 공유 버튼으로 내보내세요" : "기록 끝 (파일 저장 실패)";
        share.IsVisible = savedPath != null;
        copyRow.IsVisible = true;
        start.Text = "다시 30초 기록";
        start.Enabled = true;
    }

    async Task ShareAsync()
    {
        if (savedPath is null || !File.Exists(savedPath)) return;
        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = "WaveEye 온디바이스 시험 파일",
            File = new ShareFile(savedPath, "application/zip"),
        });
    }

    /// <summary>화면 가운데 얼굴 맞춤 원(점선) + 가운데 십자.</summary>
    sealed class RoiCircle(double radius) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF r)
        {
            canvas.StrokeColor = C.CameraGuide;
            canvas.StrokeSize = 3;
            canvas.StrokeDashPattern = new float[] { 8, 6 };
            canvas.DrawCircle(r.Center.X, r.Center.Y, (float)radius);
            canvas.StrokeDashPattern = null;
            canvas.StrokeSize = 1.5f;
            canvas.DrawLine(r.Center.X - 8, r.Center.Y, r.Center.X + 8, r.Center.Y);
            canvas.DrawLine(r.Center.X, r.Center.Y - 8, r.Center.X, r.Center.Y + 8);
        }
    }

    /// <summary>최근 5초의 초록(G) 값 그래프. 맥박이 있으면 잔물결이 보인다.</summary>
    sealed class SparkLine : GraphicsView, IDrawable
    {
        readonly double[] values = new double[300];
        int count, head;
        readonly object gate = new();

        public SparkLine() { Drawable = this; HeightRequest = 56; InputTransparent = true; }

        public void Push(double v)
        {
            lock (gate) { values[head] = v; head = (head + 1) % values.Length; count = Math.Min(count + 1, values.Length); }
        }

        public void Draw(ICanvas canvas, RectF r)
        {
            double[] data;
            lock (gate)
            {
                data = new double[count];
                for (int i = 0; i < count; i++) data[i] = values[(head - count + i + values.Length) % values.Length];
            }
            canvas.StrokeColor = C.Line; canvas.StrokeSize = 1;
            canvas.DrawLine(0, r.Height / 2, r.Width, r.Height / 2);
            if (data.Length < 2) return;
            double min = data.Min(), max = data.Max(), span = Math.Max(max - min, 0.5);
            var path = new PathF();
            for (int i = 0; i < data.Length; i++)
            {
                float x = r.Width * i / (values.Length - 1);
                float y = (float)(r.Height - 4 - (data[i] - min) / span * (r.Height - 8));
                if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
            }
            canvas.StrokeColor = C.Teal; canvas.StrokeSize = 1.6f;
            canvas.DrawPath(path);
        }
    }
}
