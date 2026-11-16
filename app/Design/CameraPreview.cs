using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>
/// 전면 카메라 실시간 프리뷰 + 얼굴 가이드 + 하단 안내 띠(피그마 '측정 준비'·'실시간 측정').
/// - 카메라 뷰는 권한이 허용된 뒤에 만들고, 네이티브 핸들러가 연결된 다음에 프리뷰를 시작한다.
/// - 영상 녹화(StartRecording/StopRecording)와 조도 확인(MeasureLightingAsync)을 제공한다.
/// - 실제 카메라 제어는 NativeCameraView(Platforms/Android/NativeCamera.cs, CameraX 직접 사용)가 한다.
///   녹화 설정: 720p · 8Mbps · 60fps(지원 시) · 소리 없음 → 30초 약 30MB
/// </summary>
public sealed class CameraPreview : ContentView, ICameraPrepPreview
{
    readonly Grid stage;
    readonly CameraGuideOverlay overlay = new();
    readonly Label message = new() { TextColor = Colors.White, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(24, 0) };
    NativeCameraView? camera;
    bool recording;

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
                camera = new NativeCameraView { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill };
                stage.Insert(0, camera);
            }
            message.Text = "카메라를 준비하고 있어요";
            message.IsVisible = true;

            if (!await WaitForHandlerAsync(camera, TimeSpan.FromSeconds(5)) || camera.Native is null)
                return Fail("카메라 화면을 연결하지 못했어요. 다시 시도해 주세요.");

            await camera.Native.StartAsync();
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
        try { camera?.Native?.Unbind(); } catch { }
        recording = false;
        IsRunning = false;
    }

    /// <summary>측정 영상 녹화를 시작한다(소리 없음, 마이크 권한 불필요). 실패하면 null과 LastError.</summary>
    public Task<string?> StartRecordingAsync()
    {
        if (camera?.Native is null || !IsRunning) return Task.FromResult<string?>(null);
        try
        {
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, $"waveeye_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            camera.Native.StartRecording(path);
            recording = true;
            return Task.FromResult<string?>(path);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] recording start failed: {ex.Message}");
            LastError = "녹화를 시작하지 못했어요. 앱을 다시 실행한 뒤 측정해 주세요.";
            return Task.FromResult<string?>(null);
        }
    }

    /// <summary>녹화를 멈추고 파일이 완성될 때까지 기다린다.</summary>
    public async Task StopRecordingAsync()
    {
        if (camera?.Native is null || !recording) return;
        recording = false;
        var error = await camera.Native.StopRecordingAsync();
        if (error is not null) LastError = error;
    }

    /// <summary>
    /// 미리보기 화면의 평균 밝기로 조도를 판정한다(FR-04 사전 검사 중 조도 항목).
    /// 얼굴·상체 검출은 분석 모듈 연결 후 추가한다.
    /// </summary>
    public async Task<LightingLevel> MeasureLightingAsync()
    {
        if (camera?.Native is null || !IsRunning) return LightingLevel.Unknown;
        try
        {
            await Task.Delay(500);   // 카메라 자동 노출이 자리 잡을 시간
            var luma = camera.Native.AverageLuma();
            if (luma is null) return LightingLevel.Unknown;
            return luma < 55 ? LightingLevel.Low : luma > 235 ? LightingLevel.High : LightingLevel.Ok;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WaveEye] lighting check failed: {ex.Message}");
            return LightingLevel.Unknown;
        }
    }
}
