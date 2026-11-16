using System.Diagnostics;
using System.Runtime.InteropServices;
using Android.Hardware.Camera2;
using Android.Runtime;
using AndroidX.Camera.Camera2.InterOp;
using AndroidX.Camera.Core;
using AndroidX.Camera.Core.ResolutionSelector;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.View;
using AndroidX.Core.Content;
using AndroidX.Lifecycle;
using Microsoft.Maui.Handlers;
using WaveEye.Services.OnDevice;
using JInteger = Java.Lang.Integer;
using Range = Android.Util.Range;

namespace WaveEye.Design;

/// <summary>
/// 실시간 측정(MeasuringPage)용 전면 카메라 "화면 미리보기 + 프레임 분석"(녹화 없음).
/// 서버 분석 측정(ServerMeasuringPage)·측정 준비 화면의 카메라(NativeCamera.cs, 미리보기 + 녹화)와는 별개의 부품이라 서로 영향을 주지 않는다.
///
/// 프레임마다 (1) 화면의 '얼굴 맞춤 원' 영역의 평균 R·G·B, (2) '가슴 상자' 영역을 흑백 96×48로 줄인 이미지를 만들어 SampleReady로 알린다.
///   - 프레임 형식: RGBA_8888(색을 바로 읽을 수 있음), 크기 640×480 근처(가벼움), 미리보기와 같은 4:3
///   - 속도: 60fps(전면 카메라가 지원할 때), 아니면 30fps. 실제 처리 장수는 화면에 따로 표시
///   - 얼굴 검출은 아직 없음(화면에 그린 원·상자 자리를 그대로 사용)
///   - 카메라 프레임은 센서 방향(보통 옆으로 누운 채)으로 들어온다. 화면 좌표 → 바로 세운 프레임 → 원래 프레임 순서로
///     좌표를 바꿔서, 화면에서 '아래쪽'이 가슴 이미지에서도 '아래쪽'이 되게 맞춘다.
/// </summary>
public sealed class FrameAnalysisCameraView : View
{
    internal FrameAnalysisCameraHandler? Native => Handler as FrameAnalysisCameraHandler;

    /// <summary>화면에 그린 얼굴 원·가슴 상자 배치(dp). 프레임에서 같은 영역을 계산하는 데 쓴다.</summary>
    public RoiLayout Roi { get; set; } = new();

    /// <summary>프레임 1장 분석이 끝날 때마다(카메라 분석 스레드에서) 호출된다. 두 번째 값은 가슴 상자 흑백 96×48(상자가 화면 밖이면 null).</summary>
    public event Action<RgbSample, byte[]?>? SampleReady;

    public FrameInfo? LastFrame { get; internal set; }

    internal void Raise(RgbSample s, byte[]? chest) => SampleReady?.Invoke(s, chest);

    public Task StartAsync() => Native?.StartAsync() ?? Task.FromException(new InvalidOperationException("카메라 화면이 아직 준비되지 않았어요."));
    public void Stop() => Native?.Unbind();
    public int TargetFps => Native?.Fps ?? 0;
}

public sealed class FrameAnalysisCameraHandler : ViewHandler<FrameAnalysisCameraView, PreviewView>
{
    const int PreferredFps = 60;
    const int FallbackFps = 30;
    static readonly Android.Util.Size AnalysisSize = new(640, 480);

    ProcessCameraProvider? provider;
    Java.Util.Concurrent.IExecutorService? analysisThread;

    public FrameAnalysisCameraHandler() : base(ViewMapper) { }

    public bool IsBound { get; private set; }
    public int Fps { get; private set; }

    protected override PreviewView CreatePlatformView()
    {
        var view = new PreviewView(Context);
        view.SetScaleType(PreviewView.ScaleType.FillCenter!);
        return view;
    }

    protected override void DisconnectHandler(PreviewView platformView)
    {
        Unbind();
        base.DisconnectHandler(platformView);
    }

    public async Task StartAsync()
    {
        var owner = Platform.CurrentActivity as ILifecycleOwner
            ?? throw new InvalidOperationException("카메라를 연결할 화면을 찾지 못했어요.");
        var future = ProcessCameraProvider.GetInstance(Context);
        provider ??= (ProcessCameraProvider)await Task.Run(() => future.Get()!);

        var selector = CameraSelector.DefaultFrontCamera;
        if (!provider.HasCamera(selector)) throw new InvalidOperationException("사용할 수 있는 전면 카메라가 없어요.");

        int fps = SupportsFps(selector, PreferredFps) ? PreferredFps : FallbackFps;
        try { Bind(owner, selector, fps); }
        catch (Exception ex) when (fps != FallbackFps)
        {
            Debug.WriteLine($"[WaveEye/proto] {fps}fps bind failed, retry {FallbackFps}fps: {ex.Message}");
            Bind(owner, selector, FallbackFps);
        }
    }

    void Bind(ILifecycleOwner owner, CameraSelector selector, int fps)
    {
        provider!.UnbindAll();
        IsBound = false;
        var range = new Range(JInteger.ValueOf(fps), JInteger.ValueOf(fps));

        // 미리보기와 분석을 같은 4:3으로 맞춰야 화면의 원과 프레임의 원이 같은 곳을 가리킨다
        var resolution = new ResolutionSelector.Builder()
            .SetAspectRatioStrategy(AspectRatioStrategy.Ratio43FallbackAutoStrategy!)
            .SetResolutionStrategy(new ResolutionStrategy(AnalysisSize, ResolutionStrategy.FallbackRuleClosestHigherThenLower))
            .Build();

        var previewBuilder = new Preview.Builder()
            .SetResolutionSelector(new ResolutionSelector.Builder().SetAspectRatioStrategy(AspectRatioStrategy.Ratio43FallbackAutoStrategy!).Build());
        new Camera2Interop.Extender(previewBuilder).SetCaptureRequestOption(CaptureRequest.ControlAeTargetFpsRange!, range);
        var preview = previewBuilder.Build();
        preview.SetSurfaceProvider(ContextCompat.GetMainExecutor(Context)!, PlatformView.SurfaceProvider);

        var analysisBuilder = new ImageAnalysis.Builder()
            .SetResolutionSelector(resolution)
            .SetOutputImageFormat(ImageAnalysis.OutputImageFormatRgba8888)
            .SetBackpressureStrategy(ImageAnalysis.StrategyKeepOnlyLatest);
        new Camera2Interop.Extender(analysisBuilder).SetCaptureRequestOption(CaptureRequest.ControlAeTargetFpsRange!, range);
        var analysis = analysisBuilder.Build();

        analysisThread ??= Java.Util.Concurrent.Executors.NewSingleThreadExecutor();
        analysis.SetAnalyzer(analysisThread!, new RoiAnalyzer(this));

        provider.BindToLifecycle(owner, selector, preview, analysis);
        IsBound = true;
        Fps = fps;
        Debug.WriteLine($"[WaveEye/proto] camera bound: preview + analysis, {fps}fps");
    }

    bool SupportsFps(CameraSelector selector, int fps)
    {
        try
        {
            foreach (var info in selector.Filter(provider!.AvailableCameraInfos))
                foreach (var r in info.SupportedFrameRateRanges)
                    if (((JInteger)r.Lower!).IntValue() == fps && ((JInteger)r.Upper!).IntValue() == fps)
                        return true;
        }
        catch (Exception ex) { Debug.WriteLine($"[WaveEye/proto] fps check failed: {ex.Message}"); }
        return false;
    }

    public void Unbind()
    {
        try { provider?.UnbindAll(); } catch { }
        IsBound = false;
    }

    FrameMapping? MakeMapping(int w, int h, int rotation)
    {
        double viewW = PlatformView.Width, viewH = PlatformView.Height;
        if (viewW <= 0 || viewH <= 0) return null;
        return new FrameMapping(w, h, rotation, viewW, viewH, mirror: true);   // 전면 카메라 미리보기 = 거울
    }

    float Density => Context.Resources!.DisplayMetrics!.Density;

    /// <summary>프레임마다 원 안 평균 색 + 가슴 상자 흑백 96×48을 만든다. 카메라 분석 스레드에서 실행된다.</summary>
    sealed class RoiAnalyzer(FrameAnalysisCameraHandler owner) : Java.Lang.Object, ImageAnalysis.IAnalyzer
    {
        byte[] frame = Array.Empty<byte>();
        readonly ChestResizer resizer = new();

        // CameraX가 분석기에 묻는 기본값 3가지. Java 쪽 "기본 구현" 메서드라 C#에서 직접 만들어 주지 않으면
        // 카메라 연결 때 "abstract method ... getDefaultTargetResolution()" 오류로 멈춘다. 값은 CameraX 기본값 그대로.
        public Android.Util.Size? DefaultTargetResolution => null;                              // 해상도는 ResolutionSelector가 정함
        public int TargetCoordinateSystem => ImageAnalysis.CoordinateSystemOriginal;            // 좌표 변환 없음
        public void UpdateTransform(Android.Graphics.Matrix? matrix) { }                        // 좌표 변환 안 씀

        public void Analyze(IImageProxy image)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                int w = image.Width, h = image.Height, rotation = image.ImageInfo.RotationDegrees;
                var planes = image.GetPlanes();
                if (planes.Length == 0) return;
                var plane = planes[0];
                var buffer = plane.Buffer;
                int rowStride = plane.RowStride, ps = plane.PixelStride;
                IntPtr basePtr = JNIEnv.GetDirectBufferAddress(buffer.Handle);
                if (basePtr == IntPtr.Zero) return;
                var map = owner.MakeMapping(w, h, rotation);
                if (map is null) return;   // 화면 배치 전

                // 프레임 전체를 한 번에 복사(약 1.2MB, 1ms 미만) → 얼굴·가슴 둘 다 여기서 읽는다
                int length = Math.Min(buffer.Capacity(), rowStride * (h - 1) + w * ps);
                if (frame.Length < length) frame = new byte[length];
                Marshal.Copy(basePtr, frame, 0, length);

                var layout = owner.VirtualView.Roi;
                double d = owner.Density;
                double stageW = owner.PlatformView.Width / d;

                // (1) 얼굴 원: 화면 원 → 바로 세운 프레임 → 원래 프레임 (회전·확대만 있으므로 원은 원 그대로)
                var fcView = layout.FaceCenter(stageW);
                var fcU = map.ViewToUpright(fcView.X * d, fcView.Y * d);
                var fcR = map.UprightToRaw(fcU.X, fcU.Y);
                int r = (int)Math.Clamp(layout.FaceRadius * d / map.Scale, 8, Math.Min(w, h) / 2.0);
                int cx = (int)Math.Round(fcR.X), cy = (int)Math.Round(fcR.Y), r2 = r * r;
                int x0 = Math.Max(0, cx - r), x1 = Math.Min(w - 1, cx + r);
                int y0 = Math.Max(0, cy - r), y1 = Math.Min(h - 1, cy + r);
                long sr = 0, sg = 0, sb = 0; int n = 0;
                for (int y = y0; y <= y1; y += 2)
                {
                    int dy = y - cy, rowBase = y * rowStride;
                    for (int x = x0; x <= x1; x += 2)
                    {
                        int dx = x - cx;
                        if (dx * dx + dy * dy > r2) continue;
                        int o = rowBase + x * ps;   // RGBA 순서
                        sr += frame[o]; sg += frame[o + 1]; sb += frame[o + 2]; n++;
                    }
                }
                if (n == 0) return;

                // (2) 가슴 상자: 화면 상자 → 바로 세운 프레임의 상자 → 흑백 96×48 (위·아래 방향은 화면과 같게)
                int[]? chestBox = null;
                byte[]? chest = null;
                var cbView = layout.ChestBox(stageW);
                var a = map.ViewToUpright(cbView.Left * d, cbView.Top * d);
                var b = map.ViewToUpright(cbView.Right * d, cbView.Bottom * d);
                int ux0 = (int)Math.Round(Math.Max(0, Math.Min(a.X, b.X))), ux1 = (int)Math.Round(Math.Min(map.Wu, Math.Max(a.X, b.X)));
                int uy0 = (int)Math.Round(Math.Max(0, Math.Min(a.Y, b.Y))), uy1 = (int)Math.Round(Math.Min(map.Hu, Math.Max(a.Y, b.Y)));
                if (ux1 - ux0 >= 20 && uy1 - uy0 >= 10)
                {
                    chestBox = new[] { ux0, uy0, ux1 - ux0, uy1 - uy0 };
                    chest = resizer.Resize(frame, rowStride, ps, map, ux0, uy0, ux1 - ux0, uy1 - uy0);
                }

                owner.VirtualView.LastFrame = new FrameInfo(w, h, rotation, r, owner.Fps,
                    new[] { (int)Math.Round(fcU.X), (int)Math.Round(fcU.Y) }, chestBox, Mirrored: true);
                owner.VirtualView.Raise(new RgbSample(image.ImageInfo.Timestamp, (double)sr / n, (double)sg / n, (double)sb / n, n, watch.Elapsed.TotalMilliseconds), chest);
            }
            catch (Exception ex) { Debug.WriteLine($"[WaveEye/proto] analyze failed: {ex.Message}"); }
            finally { image.Close(); }
        }
    }
}
