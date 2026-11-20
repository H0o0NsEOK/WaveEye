namespace WaveEye;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>()
               .ConfigureMauiHandlers(h =>
               {
                   // 전면 카메라 미리보기·녹화(CameraX 직접 사용, Platforms/Android/NativeCamera.cs) — 서버 측정(영상 업로드)용
                   h.AddHandler<NativeCameraView, NativeCameraViewHandler>();
                   // 전면 카메라 미리보기·프레임 분석(녹화 없음, Platforms/Android/FrameAnalysisCamera.cs) — 휴대폰 분석용
                   h.AddHandler<FrameAnalysisCameraView, FrameAnalysisCameraHandler>();
               });
        return builder.Build();
    }
}
