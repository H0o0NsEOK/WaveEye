using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Views;
using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>
/// 전면 카메라 실시간 프리뷰 + 얼굴 가이드 + 하단 안내 띠(피그마 '측정 준비'·'실시간 측정').
/// - 카메라 뷰는 권한이 허용된 뒤에 만들고, 네이티브 핸들러가 연결된 다음에 프리뷰를 시작한다.
/// - 영상 녹화(StartRecording/StopRecording)와 조도 확인(MeasureLightingAsync)을 제공한다.
/// </summary>
public sealed class CameraPreview : ContentView
{
    readonly Grid stage;
    readonly CameraGuideOverlay overlay = new();
    readonly Label message = new() { TextColor = Colors.White, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(24, 0) };
    CameraView? camera;
    Stream? recording;
    TaskCompletionSource<Stream?>? captureWaiter;

    public bool IsRunning { get; private set; }
    public string? LastError { get; private set; }

    public CameraPreview(string bandText, double height = 292)
    {
        stage = new Grid { HeightRequest = height, BackgroundColor = Color.FromArgb("#1E2D3C") };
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

    public bool WarnGuide { get => overlay.Warn; set => overlay.Warn = value; }

    /// <summary>프리뷰를 시작한다. 권한은 호출 전에 확인되어 있어야 한다.</summary>
    public async Task<bool> StartAsync()
    {
        LastError = null;
        try
        {
            if (camera is null)
            {
                camera = new CameraView { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
                camera.MediaCaptured += OnMediaCaptured;
                stage.Insert(0, camera);
            }
            message.Text = "카메라를 준비하고 있어요";
            message.IsVisible = true;

            if (!await WaitForHandlerAsync(camera, TimeSpan.FromSeconds(5)))
                return Fail("카메라 화면을 연결하지 못했어요. 다시 시도해 주세요.");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var cameras = await camera.GetAvailableCameras(cts.Token);
            var front = cameras.FirstOrDefault(c => c.Position == CameraPosition.Front) ?? cameras.FirstOrDefault();
            if (front is null) return Fail("사용할 수 있는 전면 카메라가 없어요.");
            camera.SelectedCamera = front;
            await camera.StartCameraPreview(cts.Token);
            IsRunning = true;
            message.IsVisible = false;
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] camera start failed: {ex}");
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

    static Task<bool> WaitForHandlerAsync(View view, TimeSpan timeout)
    {
        if (view.Handler != null) return Task.FromResult(true);
        var tcs = new TaskCompletionSource<bool>();
        void Changed(object? s, EventArgs e) { if (view.Handler != null) tcs.TrySetResult(true); }
        view.HandlerChanged += Changed;
        _ = Task.Delay(timeout).ContinueWith(_ => tcs.TrySetResult(view.Handler != null));
        return tcs.Task.ContinueWith(t => { view.HandlerChanged -= Changed; return t.Result; });
    }

    public void Stop()
    {
        try { camera?.StopCameraPreview(); } catch { }
        IsRunning = false;
    }

    /// <summary>
    /// 측정 영상 녹화를 시작한다(실패해도 프리뷰는 유지).
    /// 녹화 라이브러리가 소리 트랙을 항상 함께 녹음하므로 마이크 권한이 없으면 녹화가 시작되지 않는다
    /// → 녹화 직전에 마이크 권한을 확인·요청한다. (소리는 분석에 쓰지 않음)
    /// </summary>
    public async Task<string?> StartRecordingAsync()
    {
        if (camera is null || !IsRunning) return null;
        var mic = await Permissions.CheckStatusAsync<Permissions.Microphone>();
        if (mic != PermissionStatus.Granted) mic = await Permissions.RequestAsync<Permissions.Microphone>();
        if (mic != PermissionStatus.Granted)
        {
            LastError = "녹화하려면 마이크 권한이 필요해요. 소리는 분석에 사용하지 않아요. 설정에서 마이크 권한을 허용해 주세요.";
            return null;
        }
        try
        {
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, $"waveeye_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            recording = File.Create(path);
            await camera.StartVideoRecording(recording, CancellationToken.None);
            return path;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] recording start failed: {ex.Message}");
            LastError = "녹화를 시작하지 못했어요. 앱을 다시 실행한 뒤 측정해 주세요.";
            recording?.Dispose();
            recording = null;
            return null;
        }
    }

    public async Task StopRecordingAsync()
    {
        if (camera is null || recording is null) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var stream = await camera.StopVideoRecording(cts.Token);
            await stream.FlushAsync();
            if (!ReferenceEquals(stream, recording)) stream.Dispose();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[WaveEye] recording stop failed: {ex.Message}"); }
        finally { recording?.Dispose(); recording = null; }
    }

    /// <summary>
    /// 사진 한 장을 찍어 평균 밝기로 조도를 판정한다(FR-04 사전 검사 중 조도 항목).
    /// 얼굴·상체 검출은 분석 모듈 연결 후 추가한다.
    /// </summary>
    public async Task<LightingLevel> MeasureLightingAsync()
    {
        if (camera is null || !IsRunning) return LightingLevel.Unknown;
        try
        {
            captureWaiter = new TaskCompletionSource<Stream?>();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            await camera.CaptureImage(cts.Token);
            var done = await Task.WhenAny(captureWaiter.Task, Task.Delay(6000));
            if (done != captureWaiter.Task) return LightingLevel.Unknown;
            using var image = await captureWaiter.Task;
            if (image is null) return LightingLevel.Unknown;
            var luma = AverageLuma(image);
            if (luma is null) return LightingLevel.Unknown;
            return luma < 55 ? LightingLevel.Low : luma > 235 ? LightingLevel.High : LightingLevel.Ok;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] lighting check failed: {ex.Message}");
            return LightingLevel.Unknown;
        }
    }

    void OnMediaCaptured(object? sender, MediaCapturedEventArgs e)
    {
        try
        {
            var copy = new MemoryStream();
            e.Media.CopyTo(copy);
            copy.Position = 0;
            captureWaiter?.TrySetResult(copy);
        }
        catch { captureWaiter?.TrySetResult(null); }
    }

    static double? AverageLuma(Stream image)
    {
#if ANDROID
        var options = new Android.Graphics.BitmapFactory.Options { InSampleSize = 16 };
        using var bitmap = Android.Graphics.BitmapFactory.DecodeStream(image, null, options);
        if (bitmap is null) return null;
        int w = bitmap.Width, h = bitmap.Height;
        var pixels = new int[w * h];
        bitmap.GetPixels(pixels, 0, w, 0, 0, w, h);
        double sum = 0;
        foreach (var p in pixels)
        {
            int r = (p >> 16) & 0xFF, g = (p >> 8) & 0xFF, b = p & 0xFF;
            sum += 0.299 * r + 0.587 * g + 0.114 * b;
        }
        return pixels.Length == 0 ? null : sum / pixels.Length;
#else
        return null;
#endif
    }
}
