using Android.App;
using Android.Runtime;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace WaveEye;

#if WAVEEYE_LOCAL_API
// [시험용 빌드 전용] 내 PC 서버(http://localhost:5268)는 HTTPS가 아니라서 암호화 안 된 연결을 허용한다.
// 일반 빌드는 이 줄이 없어 HTTPS만 쓴다(안드로이드 기본값).
[Application(UsesCleartextTraffic = true)]
#else
[Application]
#endif
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
