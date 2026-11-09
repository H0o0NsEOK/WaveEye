using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;

namespace WaveEye;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.ScreenSize
        | ConfigChanges.Orientation
        | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize
        | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (Window is null) return;
        // 상태 표시줄·내비게이션 바를 화면 배경(#F5F8FA)과 맞추고 아이콘을 어둡게 표시
#pragma warning disable CA1422 // Android 15+에서는 무시되며, 이하 버전에서만 적용
        Window.SetStatusBarColor(Android.Graphics.Color.ParseColor("#F5F8FA"));
        Window.SetNavigationBarColor(Android.Graphics.Color.ParseColor("#FFFFFF"));
#pragma warning restore CA1422
        var insets = WindowCompat.GetInsetsController(Window, Window.DecorView);
        if (insets is null) return;
        insets.AppearanceLightStatusBars = true;
        insets.AppearanceLightNavigationBars = true;
    }
}
