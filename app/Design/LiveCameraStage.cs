using MShapes = Microsoft.Maui.Controls.Shapes;
using WaveEye.Services.OnDevice;

namespace WaveEye.Design;

/// <summary>측정 준비 화면이 쓰는 카메라 미리보기의 공통 기능(서버 분석용 CameraPreview, 실시간 측정용 LiveCameraStage).</summary>
public interface ICameraPrepPreview
{
    bool IsRunning { get; }
    string? LastError { get; }
    bool WarnGuide { get; set; }
    Task<bool> StartAsync();
    void Stop();
    Task<LightingLevel> MeasureLightingAsync();
}

/// <summary>
/// 실시간 측정(기기 안 분석) 카메라 화면: 미리보기 + 얼굴 원(위) + 어깨·가슴 상자(아래).
/// 측정 준비 화면(PrepPage)과 실시간 측정 화면(MeasuringPage)이 이 부품 하나를 같이 써서
/// 카메라 화면 크기·비율과 보조선 모양·위치가 두 화면에서 똑같다.
/// 보조선 위치(RoiLayout)는 카메라 계산(원 안 색, 가슴 상자)에도 그대로 쓰인다.
/// </summary>
public sealed class LiveCameraStage : ContentView, ICameraPrepPreview
{
    /// <summary>두 화면이 함께 쓰는 배치: 얼굴 원 반지름 80, 위 여백 56, 아래 여백 24 → 높이 432</summary>
    public static readonly RoiLayout Guide = new(FaceRadius: 80, TopPad: 56, BottomPad: 24);

    readonly Grid stage;
    readonly RoiGuideOverlay overlay = new(Guide);
    readonly Label message = new() { TextColor = Colors.White, FontSize = LargeText.Size(13), HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(24, 0) };

    public FrameAnalysisCameraView Camera { get; } = new() { Roi = Guide };
    public bool IsRunning { get; private set; }
    public string? LastError { get; private set; }
    public bool WarnGuide { get => overlay.Warn; set => overlay.Warn = value; }

    public LiveCameraStage()
    {
        stage = new Grid { HeightRequest = Guide.StageHeight, BackgroundColor = Color.FromArgb("#1E2D3C") };
        stage.Add(Camera);
        stage.Add(message);
        stage.Add(overlay);
        message.IsVisible = false;
        Content = new Border
        {
            Content = stage,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 24 },
            BackgroundColor = Color.FromArgb("#1E2D3C"),
        };
    }

    /// <summary>
    /// 카메라 화면 맨 위(얼굴 원 위 여백 TopPad 56 안)에 표시를 겹쳐 올린다. 실시간 측정 화면의 실시간 심박수·호흡수용.
    /// 보조선보다 위에 그려지고, 얼굴 원·가슴 상자는 가리지 않는 높이(약 40 이하)로 쓴다. 화면 표시일 뿐 카메라 계산에는 영향 없음.
    /// </summary>
    public void AddTopOverlay(View view)
    {
        view.VerticalOptions = LayoutOptions.Start;
        stage.Add(view);
    }

    /// <summary>미리보기를 시작한다(권한은 미리 확인). 실패하면 false와 LastError.</summary>
    public async Task<bool> StartAsync()
    {
        LastError = null;
        try
        {
            message.Text = "카메라를 준비하고 있어요";
            message.IsVisible = true;
            if (!await WaitForHandlerAsync(Camera, TimeSpan.FromSeconds(5)))
                return Fail("카메라 화면을 연결하지 못했어요. 다시 시도해 주세요.");
            await Task.Delay(300);   // 카메라 화면이 배치될 시간(보조선 위치 계산에 화면 크기가 필요)
            await Camera.StartAsync();
            IsRunning = true;
            message.IsVisible = false;
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"live camera start failed: {ex}");
            return Fail("카메라를 시작하지 못했어요. 다른 앱이 카메라를 사용 중인지 확인해 주세요.");
        }
    }

    bool Fail(string text)
    {
        IsRunning = false;
        LastError = text;
        message.Text = text;
        message.IsVisible = true;
        return false;
    }

    public void Stop()
    {
        try { Camera.Stop(); } catch { }
        IsRunning = false;
    }

    /// <summary>
    /// 조도 판정: 0.5초 동안 들어온 프레임의 '얼굴 원 안' 평균 밝기(0.299R + 0.587G + 0.114B).
    /// 실제 측정에 쓰는 바로 그 영역의 밝기라, 서버 분석 미리보기(화면 전체 평균)보다 측정 조건에 가깝다. 기준값은 같다(55 미만 어두움, 235 초과 너무 밝음).
    /// </summary>
    public async Task<LightingLevel> MeasureLightingAsync()
    {
        if (!IsRunning) return LightingLevel.Unknown;
        double sum = 0; int n = 0;
        var gate = new object();
        void OnSample(RgbSample s, byte[]? _) { lock (gate) { sum += 0.299 * s.R + 0.587 * s.G + 0.114 * s.B; n++; } }
        Camera.SampleReady += OnSample;
        try { await Task.Delay(500); }
        finally { Camera.SampleReady -= OnSample; }
        double luma;
        lock (gate) { if (n == 0) return LightingLevel.Unknown; luma = sum / n; }
        return luma < 55 ? LightingLevel.Low : luma > 235 ? LightingLevel.High : LightingLevel.Ok;
    }

    // ───────── 측정 준비: 실제로 준비가 됐는지(2026-11-24) ─────────
    // 조도(얼굴 원 안 최근 0.5초 평균 밝기)와 얼굴 찾기 결과를 계속 받아 PrepReadiness로 판단한다.
    // 카메라 분석 스레드에서 들어오므로 lock으로 지킨다.

    readonly object readyGate = new();
    readonly WaveEye.Analysis.PrepReadiness readiness = new();
    readonly Queue<(long Ms, double Luma)> lumas = new();
    readonly System.Diagnostics.Stopwatch readyClock = System.Diagnostics.Stopwatch.StartNew();
    bool tracking;

    /// <summary>준비 확인 시작: 얼굴 찾기를 켜고 밝기·얼굴 결과를 모은다(측정 준비 화면에 들어올 때)</summary>
    public void StartReadiness()
    {
        lock (readyGate) { readiness.Reset(); lumas.Clear(); }
        if (tracking) return;
        tracking = true;
        Camera.SampleReady += OnReadySample;
        Camera.FaceChecked += OnFaceChecked;
        Camera.DetectFaces = true;
    }

    /// <summary>준비 확인 끝(화면을 떠날 때). 측정 화면에서는 얼굴 찾기를 하지 않는다.</summary>
    public void StopReadiness()
    {
        Camera.DetectFaces = false;
        if (!tracking) return;
        tracking = false;
        Camera.SampleReady -= OnReadySample;
        Camera.FaceChecked -= OnFaceChecked;
    }

    void OnReadySample(RgbSample s, byte[]? _)
    {
        long now = readyClock.ElapsedMilliseconds;
        lock (readyGate)
        {
            lumas.Enqueue((now, 0.299 * s.R + 0.587 * s.G + 0.114 * s.B));
            while (lumas.Count > 0 && now - lumas.Peek().Ms > 500) lumas.Dequeue();
        }
    }

    void OnFaceChecked(WaveEye.Analysis.FaceObservation f)
    {
        lock (readyGate) readiness.Add(f);
    }

    /// <summary>지금 준비 상태(화면이 0.3초마다 묻는다)</summary>
    public WaveEye.Analysis.PrepState EvaluateReadiness()
    {
        lock (readyGate)
        {
            long now = readyClock.ElapsedMilliseconds;
            while (lumas.Count > 0 && now - lumas.Peek().Ms > 500) lumas.Dequeue();
            double? luma = lumas.Count == 0 ? null : lumas.Average(x => x.Luma);
            return readiness.Evaluate(luma, faceCheckAvailable: !Camera.FaceCheckBroken);
        }
    }

    static Task<bool> WaitForHandlerAsync(View view, TimeSpan timeout)
    {
        if (view.Handler != null) return Task.FromResult(true);
        var tcs = new TaskCompletionSource<bool>();
        void Changed(object? s, EventArgs e) { if (view.Handler != null) tcs.TrySetResult(true); }
        view.HandlerChanged += Changed;
        _ = Task.Delay(timeout).ContinueWith(_ => tcs.TrySetResult(view.Handler != null));
        return tcs.Task.ContinueWith(t => { view.HandlerChanged -= Changed; return t.Result; });
    }
}

/// <summary>얼굴 맞춤 원(점선, 위) + 어깨·가슴 상자(점선, 아래). 환경이 맞지 않으면 주황색.</summary>
public sealed class RoiGuideOverlay : GraphicsView, IDrawable
{
    readonly RoiLayout layout;
    bool warn;

    public RoiGuideOverlay(RoiLayout layout)
    {
        this.layout = layout;
        Drawable = this;
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
    }

    public bool Warn { get => warn; set { warn = value; Invalidate(); } }

    public void Draw(ICanvas canvas, RectF r)
    {
        var color = warn ? C.CameraGuideWarn : C.CameraGuide;
        var fc = layout.FaceCenter(r.Width);
        float cx = (float)fc.X, cy = (float)fc.Y, rad = (float)layout.FaceRadius;
        canvas.StrokeColor = color;
        canvas.StrokeSize = 3;
        canvas.StrokeDashPattern = new float[] { 8, 6 };
        canvas.DrawCircle(cx, cy, rad);
        var box = layout.ChestBox(r.Width);
        canvas.DrawRoundedRectangle((float)box.X, (float)box.Y + 6, (float)box.Width, (float)box.Height - 6, 14);
        canvas.StrokeDashPattern = null;

        canvas.FontColor = color;
        canvas.FontSize = 12;
        canvas.DrawString("얼굴", cx + rad - 4, cy - rad, 60, 16, HorizontalAlignment.Left, VerticalAlignment.Top);
        canvas.DrawString("어깨·가슴", (float)box.X, (float)box.Bottom - 22, (float)box.Width, 16, HorizontalAlignment.Center, VerticalAlignment.Top);
    }
}
