using Android.Runtime;
using Android.Content;
using AndroidX.Camera.Core;
using AndroidX.Camera.Lifecycle;
using AndroidX.Camera.Video;
using AndroidX.Camera.View;
using AndroidX.Core.Content;
using AndroidX.Lifecycle;
using Microsoft.Maui.Handlers;
using JInteger = Java.Lang.Integer;

namespace WaveEye.Design;

/// <summary>
/// 전면 카메라 미리보기 + 측정 영상 녹화(안드로이드 CameraX 직접 사용).
///
/// 왜 직접 만들었나: 이전 녹화 라이브러리(CommunityToolkit CameraView)는 화질을 지정할 수 없어
/// 최신 갤럭시에서 4K·48Mbps로 녹화됐다(30초 = 226MB, 업로드 한도 50MB 초과, 2026-11-09 기기 측정).
/// 여기서는 녹화 설정을 직접 정한다.
///   - 해상도: 720p(HD). 없으면 가장 가까운 화질
///   - 비트레이트: 8Mbps → 30초 약 30MB
///   - 프레임: 전면 카메라가 지원하면 60fps(팀 결정), 아니면 30fps
///   - 소리: 녹음하지 않는다(마이크 권한 불필요, rPPG 분석에 소리는 쓰지 않음)
/// 화면 쪽에서는 CameraPreview(Design/CameraPreview.cs)를 통해서만 쓴다.
/// </summary>
public sealed class NativeCameraView : View
{
    internal NativeCameraViewHandler? Native => Handler as NativeCameraViewHandler;
}

public sealed class NativeCameraViewHandler : ViewHandler<NativeCameraView, PreviewView>
{
    public const int VideoBitRate = 8_000_000;
    const int PreferredFps = 60;
    const int FallbackFps = 30;

    ProcessCameraProvider? provider;
    Recorder? recorder;
    Recording? recording;
    TaskCompletionSource<string?>? finalized;

    public NativeCameraViewHandler() : base(ViewMapper) { }

    public bool IsBound { get; private set; }
    public int Fps { get; private set; }

    protected override PreviewView CreatePlatformView()
    {
        var view = new PreviewView(Context);
        // TextureView 방식: 미리보기 화면을 비트맵으로 읽을 수 있어 조도 확인에 쓴다
        view.SetImplementationMode(PreviewView.ImplementationMode.Compatible!);
        return view;
    }

    protected override void ConnectHandler(PreviewView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.SetScaleType(PreviewView.ScaleType.FillCenter!);
    }

    protected override void DisconnectHandler(PreviewView platformView)
    {
        Unbind();
        base.DisconnectHandler(platformView);
    }

    /// <summary>전면 카메라에 미리보기 + 녹화 기능을 연결한다. 60fps 연결이 안 되면 30fps로 다시 시도한다.</summary>
    public async Task StartAsync()
    {
        var activity = Platform.CurrentActivity as ILifecycleOwner
            ?? throw new InvalidOperationException("카메라를 연결할 화면을 찾지 못했어요.");
        var future = ProcessCameraProvider.GetInstance(Context);
        provider ??= (ProcessCameraProvider)await Task.Run(() => future.Get()!);

        var selector = CameraSelector.DefaultFrontCamera;
        if (!provider.HasCamera(selector)) throw new InvalidOperationException("사용할 수 있는 전면 카메라가 없어요.");

        int fps = SupportsFps(selector, PreferredFps) ? PreferredFps : FallbackFps;
        try { Bind(activity, selector, fps); }
        catch (Exception ex) when (fps != FallbackFps)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] {fps}fps bind failed, retry {FallbackFps}fps: {ex.Message}");
            Bind(activity, selector, FallbackFps);
        }
    }

    void Bind(ILifecycleOwner owner, CameraSelector selector, int fps)
    {
        provider!.UnbindAll();
        IsBound = false;

        var preview = new Preview.Builder().Build();
        preview.SetSurfaceProvider(ContextCompat.GetMainExecutor(Context)!, PlatformView.SurfaceProvider);

        var quality = QualitySelector.From(Quality.Hd!, FallbackStrategy.HigherQualityOrLowerThan(Quality.Hd!));
        recorder = new Recorder.Builder()
            .SetQualitySelector(quality)
            .SetTargetVideoEncodingBitRate(VideoBitRate)
            .Build();
        var videoCapture = new VideoCapture.Builder(recorder)
            .SetTargetFrameRate(new Android.Util.Range(JInteger.ValueOf(fps), JInteger.ValueOf(fps)))
            .Build();

        provider.BindToLifecycle(owner, selector, preview, videoCapture.JavaCast<UseCase>()!);
        IsBound = true;
        Fps = fps;
        System.Diagnostics.Debug.WriteLine($"[WaveEye] camera bound: HD, {VideoBitRate / 1_000_000}Mbps, {fps}fps");
    }

    /// <summary>전면 카메라가 정확히 fps 고정 범위(예: 60~60)를 지원하는지</summary>
    bool SupportsFps(CameraSelector selector, int fps)
    {
        try
        {
            foreach (var info in selector.Filter(provider!.AvailableCameraInfos))
                foreach (var range in info.SupportedFrameRateRanges)
                    if (((JInteger)range.Lower!).IntValue() == fps && ((JInteger)range.Upper!).IntValue() == fps)
                        return true;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[WaveEye] fps check failed: {ex.Message}"); }
        return false;
    }

    public void Unbind()
    {
        try { recording?.Stop(); } catch { }
        recording = null;
        try { provider?.UnbindAll(); } catch { }
        IsBound = false;
    }

    /// <summary>녹화 시작(소리 없음). 끝나면 StopRecordingAsync로 파일이 완성될 때까지 기다린다.</summary>
    public void StartRecording(string path)
    {
        if (recorder is null || !IsBound) throw new InvalidOperationException("카메라가 준비되지 않았어요.");
        finalized = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new FileOutputOptions.Builder(new Java.IO.File(path)).Build();
        recording = recorder.PrepareRecording(Context, options)
            .Start(ContextCompat.GetMainExecutor(Context)!, new RecordListener(this));
    }

    /// <summary>녹화를 멈추고 파일이 완성되면 반환한다. 오류가 있으면 오류 문구, 정상이면 null.</summary>
    public async Task<string?> StopRecordingAsync()
    {
        if (recording is null || finalized is null) return "녹화 중이 아니에요.";
        recording.Stop();
        recording = null;
        var done = await Task.WhenAny(finalized.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        return done == finalized.Task ? finalized.Task.Result : "녹화 파일을 완성하지 못했어요.";
    }

    /// <summary>미리보기 화면의 평균 밝기(0~255). 읽지 못하면 null.</summary>
    public double? AverageLuma()
    {
        using var full = PlatformView.Bitmap;
        if (full is null) return null;
        using var small = Android.Graphics.Bitmap.CreateScaledBitmap(full, 64, 48, true);
        var pixels = new int[64 * 48];
        small.GetPixels(pixels, 0, 64, 0, 0, 64, 48);
        double sum = 0;
        foreach (var p in pixels)
            sum += 0.299 * ((p >> 16) & 0xFF) + 0.587 * ((p >> 8) & 0xFF) + 0.114 * (p & 0xFF);
        return sum / pixels.Length;
    }

    /// <summary>녹화 이벤트 수신. Finalize(파일 완성)만 처리한다.</summary>
    sealed class RecordListener(NativeCameraViewHandler owner) : Java.Lang.Object, AndroidX.Core.Util.IConsumer
    {
        public void Accept(Java.Lang.Object? e)
        {
            if (e is not VideoRecordEvent.Finalize f) return;
            string? error = f.HasError ? $"녹화 오류(코드 {f.Error}): {f.Cause?.Message}" : null;
            if (error is not null) System.Diagnostics.Debug.WriteLine($"[WaveEye] {error}");
            owner.finalized?.TrySetResult(error);
        }
    }
}
