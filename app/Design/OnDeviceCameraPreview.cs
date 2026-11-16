using WaveEye.Services.OnDevice;
using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>
/// 휴대폰 분석용 카메라 화면: 전면 카메라 미리보기 + 얼굴 원(위)·어깨·가슴 상자(아래) 안내선 + 하단 안내 띠.
/// 녹화는 하지 않고, 프레임마다 얼굴 원 안 평균 색과 가슴 상자 흑백 이미지를 SampleReady로 넘긴다
/// (실제 카메라 제어는 Platforms/Android/FrameAnalysisCamera.cs).
///
/// 안내선 위치와 카메라가 색을 읽는 위치는 같은 배치 값(Guide)을 쓴다.
/// → 사용자가 얼굴을 원에 맞추면, 앱도 정확히 그 원 안의 색을 읽는다.
/// 서버 측정(영상 녹화)용 화면은 기존 CameraPreview를 그대로 쓴다.
/// </summary>
public sealed class OnDeviceCameraPreview : ContentView
{
    /// <summary>
    /// 얼굴 원 반지름 80dp, 위 여백 40dp, 아래 여백 48dp(하단 안내 띠 40dp가 가슴 상자를 가리지 않게).
    /// 화면 높이 = 40 + 얼굴 160 + 가슴 192 + 48 = 440dp
    /// </summary>
    public static readonly RoiLayout Guide = new(FaceRadius: 80, TopPad: 40, BottomPad: 48);

    /// <summary>마지막 프레임 뒤로 이 시간이 지나면 "카메라 프레임이 안 들어옴"으로 본다</summary>
    static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(1.5);

    readonly Grid stage;
    readonly RoiGuideOverlay overlay = new(Guide);
    readonly Label message = new() { TextColor = Colors.White, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(24, 0) };
    FrameAnalysisCameraView? camera;
    long lastFrameTicks;   // 마지막 프레임을 받은 시각(Environment.TickCount64, ms). 카메라 스레드가 쓰고 화면 스레드가 읽음
    bool started;

    /// <summary>프레임 1장마다(카메라 분석 스레드에서) 호출. 두 번째 값은 가슴 상자 흑백 96×48(상자가 화면 밖이면 null)</summary>
    public event Action<RgbSample, byte[]?>? SampleReady;

    public string? LastError { get; private set; }

    /// <summary>카메라가 시작됐고 최근 1.5초 안에 프레임이 들어왔는지(측정 중 "신호 품질" 표시용)</summary>
    public bool IsRunning => started && Environment.TickCount64 - Interlocked.Read(ref lastFrameTicks) < FrameTimeout.TotalMilliseconds;

    /// <summary>카메라에 요청한 초당 장 수(60, 지원하지 않는 기기는 30). 시작 전에는 0</summary>
    public int TargetFps => camera?.TargetFps ?? 0;

    public bool WarnGuide { get => overlay.Warn; set => overlay.Warn = value; }

    public OnDeviceCameraPreview(string bandText)
    {
        stage = new Grid { HeightRequest = Guide.StageHeight, BackgroundColor = Color.FromArgb("#1E2D3C") };
        stage.Add(message);
        stage.Add(overlay);
        var band = new Grid { HeightRequest = 40, VerticalOptions = LayoutOptions.End, BackgroundColor = C.DarkBand };
        band.Add(new Label { Text = bandText, TextColor = Colors.White, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center });
        stage.Add(band);
        Content = new Border
        {
            Content = stage,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 24 },
            BackgroundColor = Color.FromArgb("#1E2D3C"),
        };
        message.Text = "카메라를 준비하고 있어요";
    }

    /// <summary>
    /// 카메라를 시작하고 첫 프레임이 들어올 때까지 기다린다(최대 3초). 권한은 호출 전에 확인되어 있어야 한다.
    /// 카메라 부품은 권한이 허용된 뒤에 만든다(기존 CameraPreview와 같은 방식).
    /// </summary>
    public async Task<bool> StartAsync()
    {
        LastError = null;
        try
        {
            if (camera is null)
            {
                camera = new FrameAnalysisCameraView { Roi = Guide, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
                camera.SampleReady += OnSample;
                stage.Insert(0, camera);   // 맨 아래 층(안내선·안내 띠가 위에 보이도록)
            }
            message.Text = "카메라를 준비하고 있어요";
            message.IsVisible = true;

            if (!await WaitForHandlerAsync(camera, TimeSpan.FromSeconds(5)))
                return Fail("카메라 화면을 연결하지 못했어요. 다시 시도해 주세요.");

            await Task.Delay(300);   // 카메라 화면 크기가 정해질 시간(크기를 알아야 원·상자 위치를 계산할 수 있다)
            await camera.StartAsync();
            started = true;

            // 첫 프레임 확인: 카메라가 연결돼도 프레임이 안 들어오는 기기가 있어 실제 프레임으로 판단한다
            var deadline = Environment.TickCount64 + 3000;
            while (!IsRunning && Environment.TickCount64 < deadline) await Task.Delay(100);
            if (!IsRunning) return Fail("카메라 화면을 받지 못했어요. 앱을 다시 실행한 뒤 측정해 주세요.");

            message.IsVisible = false;
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] on-device camera start failed: {ex}");
            return Fail("카메라를 시작하지 못했어요. 다른 앱이 카메라를 사용 중인지 확인해 주세요.");
        }
    }

    public void Stop()
    {
        try { camera?.Stop(); } catch { }
        started = false;
    }

    void OnSample(RgbSample sample, byte[]? chest)
    {
        Interlocked.Exchange(ref lastFrameTicks, Environment.TickCount64);
        SampleReady?.Invoke(sample, chest);
    }

    bool Fail(string text)
    {
        started = false;
        LastError = text;
        message.Text = text;
        message.IsVisible = true;
        return false;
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

    /// <summary>
    /// 얼굴 원(점선, 위) + 어깨·가슴 상자(점선, 아래). 시험판(가을 작성)의 안내선을 옮긴 것.
    /// 프레임이 안 들어오면 경고 색으로 그린다.
    /// </summary>
    sealed class RoiGuideOverlay : GraphicsView, IDrawable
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

        public bool Warn { get => warn; set { if (warn == value) return; warn = value; Invalidate(); } }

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
}
