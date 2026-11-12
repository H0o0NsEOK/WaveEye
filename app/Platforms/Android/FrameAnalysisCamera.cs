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
/// [시험판 proto/on-device 전용] 전면 카메라 "화면 미리보기 + 프레임 분석"(녹화 없음).
/// 기존 측정 화면의 카메라(NativeCamera.cs, 미리보기 + 녹화)와는 별개의 부품이라 서로 영향을 주지 않는다.
///
/// 프레임마다 화면 가운데 '얼굴 맞춤 원'에 해당하는 영역의 평균 R·G·B를 계산해 SampleReady로 알린다.
///   - 프레임 형식: RGBA_8888(색을 바로 읽을 수 있음), 크기 640×480 근처(가벼움), 미리보기와 같은 4:3
///   - 속도: 60fps(전면 카메라가 지원할 때), 아니면 30fps. 실제 처리 장수는 화면에 따로 표시
///   - 얼굴 검출은 아직 없음(원 안의 색만 사용)
/// </summary>
public sealed class FrameAnalysisCameraView : View
{
    internal FrameAnalysisCameraHandler? Native => Handler as FrameAnalysisCameraHandler;

    /// <summary>화면에 그린 얼굴 맞춤 원의 반지름(화면 단위 dp). 프레임에서 같은 영역을 계산하는 데 쓴다.</summary>
    public double RoiRadius { get; set; } = 110;

    /// <summary>프레임 1장 분석이 끝날 때마다(카메라 분석 스레드에서) 호출된다.</summary>
    public event Action<RgbSample>? SampleReady;

    public FrameInfo? LastFrame { get; internal set; }

    internal void Raise(RgbSample s) => SampleReady?.Invoke(s);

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

    /// <summary>
    /// 화면에 그린 원(화면 가운데, 반지름 RoiRadius dp)이 프레임에서는 몇 픽셀인지 계산한다.
    /// 미리보기는 화면을 꽉 채우도록 확대·잘라내기(FillCenter)되므로, 그 배율만큼 나눈다.
    /// 가운데 점은 회전·좌우 반전과 상관없이 같으므로 원의 중심은 프레임 가운데로 둔다.
    /// </summary>
    int RoiRadiusPx(int frameW, int frameH, int rotation)
    {
        double viewW = PlatformView.Width, viewH = PlatformView.Height;
        double imgW = rotation % 180 == 0 ? frameW : frameH;
        double imgH = rotation % 180 == 0 ? frameH : frameW;
        if (viewW <= 0 || viewH <= 0) return (int)(Math.Min(frameW, frameH) * 0.3);
        double scale = Math.Max(viewW / imgW, viewH / imgH);
        double radiusViewPx = VirtualView.RoiRadius * Context.Resources!.DisplayMetrics!.Density;
        return (int)Math.Clamp(radiusViewPx / scale, 8, Math.Min(frameW, frameH) / 2.0);
    }

    /// <summary>프레임마다 원 안 평균 색을 계산한다(2픽셀 간격). 카메라 분석 스레드에서 실행된다.</summary>
    sealed class RoiAnalyzer(FrameAnalysisCameraHandler owner) : Java.Lang.Object, ImageAnalysis.IAnalyzer
    {
        byte[] row = Array.Empty<byte>();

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
                int rowStride = plane.RowStride, pixelStride = plane.PixelStride;
                IntPtr basePtr = JNIEnv.GetDirectBufferAddress(buffer.Handle);
                if (basePtr == IntPtr.Zero) return;

                int r = owner.RoiRadiusPx(w, h, rotation), cx = w / 2, cy = h / 2, r2 = r * r;
                int x0 = Math.Max(0, cx - r), x1 = Math.Min(w - 1, cx + r);
                int y0 = Math.Max(0, cy - r), y1 = Math.Min(h - 1, cy + r);
                int span = (x1 - x0 + 1) * pixelStride;
                if (row.Length < span) row = new byte[span];

                long sr = 0, sg = 0, sb = 0; int n = 0;
                for (int y = y0; y <= y1; y += 2)
                {
                    int dy = y - cy;
                    Marshal.Copy(basePtr + y * rowStride + x0 * pixelStride, row, 0, span);
                    for (int x = x0; x <= x1; x += 2)
                    {
                        int dx = x - cx;
                        if (dx * dx + dy * dy > r2) continue;
                        int o = (x - x0) * pixelStride;   // RGBA 순서
                        sr += row[o]; sg += row[o + 1]; sb += row[o + 2]; n++;
                    }
                }
                if (n == 0) return;
                owner.VirtualView.LastFrame = new FrameInfo(w, h, rotation, r, owner.Fps);
                owner.VirtualView.Raise(new RgbSample(image.ImageInfo.Timestamp, (double)sr / n, (double)sg / n, (double)sb / n, n, watch.Elapsed.TotalMilliseconds));
            }
            catch (Exception ex) { Debug.WriteLine($"[WaveEye/proto] analyze failed: {ex.Message}"); }
            finally { image.Close(); }
        }
    }
}
