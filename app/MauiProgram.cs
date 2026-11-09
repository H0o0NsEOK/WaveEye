namespace WaveEye;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>()
               // 전면 카메라 미리보기·녹화(CameraX 직접 사용, Platforms/Android/NativeCamera.cs)
               .ConfigureMauiHandlers(h => h.AddHandler<NativeCameraView, NativeCameraViewHandler>());
        return builder.Build();
    }
}
