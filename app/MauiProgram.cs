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
                   // 실시간 측정(기기 안 분석) 카메라: 미리보기 + 프레임 분석, 녹화 없음 (Platforms/Android/FrameAnalysisCamera.cs)
                   h.AddHandler<FrameAnalysisCameraView, FrameAnalysisCameraHandler>();
               });
        // 심박수: 얼굴 원 평균 색 → 분석 라이브러리(shared/WaveEye.Analysis)
        WaveEye.Services.OnDevice.OnDeviceHeartRate.Estimator = new WaveEye.Services.OnDevice.BackendHrAdapter();
        // 호흡수: 가슴 상자 프레임 → OpenCV Farneback → 라이브러리 (Platforms/Android/BackendRrAdapter.cs)
        WaveEye.Services.OnDevice.OnDeviceRespiration.Estimator = new WaveEye.Platforms.Android.BackendRrAdapter();
        return builder.Build();
    }
}
