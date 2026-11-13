namespace WaveEye;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>()
               // 전면 카메라 미리보기·녹화(CameraX 직접 사용, Platforms/Android/NativeCamera.cs)
               .ConfigureMauiHandlers(h =>
               {
                   h.AddHandler<NativeCameraView, NativeCameraViewHandler>();
                   // [시험판 proto/on-device] 숨은 시험 화면 전용 카메라(미리보기 + 프레임 분석, Platforms/Android/FrameAnalysisCamera.cs)
                   h.AddHandler<FrameAnalysisCameraView, FrameAnalysisCameraHandler>();
               });
        // [시험판 proto/on-device] 5번: 백엔드 분석 라이브러리를 시험 화면에 연결
        WaveEye.Services.OnDevice.OnDeviceHeartRate.Estimator = new WaveEye.Services.OnDevice.BackendHrAdapter();
        // [시험판 proto/on-device] 호흡수: 가슴 상자 프레임 → OpenCV Farneback → 라이브러리 (Platforms/Android/BackendRrAdapter.cs)
        WaveEye.Services.OnDevice.OnDeviceRespiration.Estimator = new WaveEye.Platforms.Android.BackendRrAdapter();
        return builder.Build();
    }
}
