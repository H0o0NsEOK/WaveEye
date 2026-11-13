using Android.App;
using Android.Runtime;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace WaveEye;

[Application]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp()
    {
        // [시험 proto/opencv-spike] OpenCV Farneback 자체 시험(화면·카메라 안 씀, 결과는 logcat "WaveEye/opencv")
        WaveEye.Platforms.Android.OpenCvSpike.RunInBackground();
        return MauiProgram.CreateMauiApp();
    }
}
