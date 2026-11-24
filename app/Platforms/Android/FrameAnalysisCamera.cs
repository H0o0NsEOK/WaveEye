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
///   - 측정 계산은 화면에 그린 원·상자 자리를 그대로 사용. 얼굴 찾기는 측정 준비 화면의 "준비 완료" 확인에만 쓴다(DetectFaces)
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

    /// <summary>
    /// 얼굴 찾기 켜기(측정 준비 화면만, 2026-11-24). 켜면 0.3초마다 얼굴 원 둘레를 128×128로 줄여 안드로이드 기본 얼굴 찾기
    /// (android.media.FaceDetector, 추가 라이브러리 없음)로 두 눈 위치를 찾는다. 측정 화면은 끈다(녹화 중 프레임을 놓치지 않게).
    /// </summary>
    public bool DetectFaces { get; set; }

    /// <summary>얼굴 찾기 결과(카메라 분석 스레드에서). 측정 준비 화면이 PrepReadiness에 넣는다.</summary>
    public event Action<WaveEye.Analysis.FaceObservation>? FaceChecked;

    /// <summary>이 휴대폰에서 얼굴 찾기가 오류로 멈췄으면 true → 준비 화면은 예전처럼 조도만 본다</summary>
    public bool FaceCheckBroken { get; internal set; }

    internal void Raise(RgbSample s, byte[]? chest) => SampleReady?.Invoke(s, chest);
    internal void RaiseFace(WaveEye.Analysis.FaceObservation f) => FaceChecked?.Invoke(f);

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
            AppLog.Warn($"{fps}fps bind failed, retry {FallbackFps}fps: {ex.Message}");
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
        AppLog.Info($"camera bound: preview + analysis, {fps}fps");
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
        catch (Exception ex) { AppLog.Warn($"fps check failed: {ex.Message}"); }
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

        // 얼굴 찾기(측정 준비 화면에서만): 얼굴 원 둘레 정사각형(반지름의 2.6배)을 128×128 RGB_565로 줄여 찾는다.
        // 128이면 원에 꽉 찬 얼굴의 두 눈 사이가 약 35px라 충분히 찾고, 한 번에 수 ms라 미리보기가 끊기지 않는다.
        const int FaceSize = 128;            // FaceDetector는 짝수 폭이 필요하다
        const double FaceCropScale = 2.6;    // 원 지름(2r)보다 조금 넓게 → 원에서 살짝 벗어난 얼굴도 찾아서 "가운데로" 안내
        const long FaceEveryMs = 300;
        readonly int[] facePixels = new int[FaceSize * FaceSize];
        readonly Android.Media.FaceDetector.Face[] faces = new Android.Media.FaceDetector.Face[1];
        Android.Media.FaceDetector? detector;
        Android.Graphics.Bitmap? faceBitmap;
        readonly Stopwatch faceClock = Stopwatch.StartNew();
        long lastFaceMs = -FaceEveryMs;
        int faceLogs;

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

                // (3) 얼굴 찾기(측정 준비 화면에서만, 0.3초마다)
                var view = owner.VirtualView;
                if (view.DetectFaces && !view.FaceCheckBroken && faceClock.ElapsedMilliseconds - lastFaceMs >= FaceEveryMs)
                {
                    lastFaceMs = faceClock.ElapsedMilliseconds;
                    view.RaiseFace(FindFace(rowStride, ps, map, fcU.X, fcU.Y, r));
                }
            }
            catch (Exception ex) { AppLog.Warn($"analyze failed: {ex.Message}"); }
            finally { image.Close(); }
        }

        /// <summary>
        /// 얼굴 원 둘레(바로 세운 프레임 기준 정사각형)를 128×128로 줄여 얼굴을 찾는다.
        /// 결과의 거리·크기는 얼굴 원 반지름을 1로 본 값(원 반지름은 줄인 그림에서 128/2.6 ≈ 49px).
        /// 검출기가 오류를 내면 FaceCheckBroken을 켜고 다시 쓰지 않는다(준비 화면은 조도만 본다).
        /// </summary>
        WaveEye.Analysis.FaceObservation FindFace(int rowStride, int ps, FrameMapping map, double cxU, double cyU, int r)
        {
            try
            {
                double side = FaceCropScale * r, x0 = cxU - side / 2, y0 = cyU - side / 2, step = side / FaceSize;
                for (int j = 0; j < FaceSize; j++)
                {
                    int yu = (int)(y0 + (j + 0.5) * step);
                    for (int i = 0; i < FaceSize; i++)
                    {
                        int xu = (int)(x0 + (i + 0.5) * step);
                        int c = unchecked((int)0xFF000000);   // 프레임 밖은 검정
                        if (xu >= 0 && yu >= 0 && xu < map.Wu && yu < map.Hu)
                        {
                            var (xr, yr) = map.UprightPixelToRaw(xu, yu);
                            int o = yr * rowStride + xr * ps;   // RGBA
                            c = unchecked((int)0xFF000000) | (frame[o] << 16) | (frame[o + 1] << 8) | frame[o + 2];
                        }
                        facePixels[j * FaceSize + i] = c;
                    }
                }
                faceBitmap ??= Android.Graphics.Bitmap.CreateBitmap(FaceSize, FaceSize, Android.Graphics.Bitmap.Config.Rgb565!)!;
                faceBitmap.SetPixels(facePixels, 0, FaceSize, 0, 0, FaceSize, FaceSize);
                detector ??= new Android.Media.FaceDetector(FaceSize, FaceSize, 1);
                faces[0] = null!;
                int found = detector.FindFaces(faceBitmap, faces);
                var f = faces[0];
                if (found <= 0 || f is null) return Log(WaveEye.Analysis.FaceObservation.None);

                var mid = new Android.Graphics.PointF();
                f.GetMidPoint(mid);
                double rCrop = FaceSize / FaceCropScale;
                double offset = Math.Sqrt(Math.Pow(mid.X - FaceSize / 2.0, 2) + Math.Pow(mid.Y - FaceSize / 2.0, 2)) / rCrop;
                return Log(new WaveEye.Analysis.FaceObservation(true, offset, f.EyesDistance() / rCrop));
            }
            catch (Exception ex)
            {
                AppLog.Warn($"face check unavailable: {ex.Message}");
                owner.VirtualView.FaceCheckBroken = true;
                return WaveEye.Analysis.FaceObservation.None;
            }
        }

        /// <summary>처음 몇 번만 기록(기준값을 실기기에서 맞추려고, 로그 태그 WaveEye)</summary>
        WaveEye.Analysis.FaceObservation Log(WaveEye.Analysis.FaceObservation f)
        {
            if (faceLogs++ % 10 == 0) AppLog.Info($"face found={f.Found} offset={f.Offset:0.00} eye={f.EyeRatio:0.00}");
            return f;
        }
    }
}
