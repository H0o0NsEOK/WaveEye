using Android.App;
using Android.Content;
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
        CheckReminderTap(Intent);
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

    // 앱이 이미 열려 있을 때 측정 알림을 누르면 새 화면을 만들지 않고 여기로 온다(LaunchMode.SingleTop)
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        CheckReminderTap(intent);
        Microsoft.Maui.ApplicationModel.MainThread.BeginInvokeOnMainThread(WaveEye.Pages.MainTabsPage.HandleReminderTap);
    }

    /// <summary>측정 알림을 눌러 열렸는지 표시해 둔다 → 홈 화면(MainTabsPage)이 측정 준비로 보낸다</summary>
    static void CheckReminderTap(Intent? intent)
    {
        if (intent?.GetBooleanExtra(WaveEye.Platforms.Android.MeasureReminderAndroid.ExtraOpenMeasure, false) != true) return;
        intent.RemoveExtra(WaveEye.Platforms.Android.MeasureReminderAndroid.ExtraOpenMeasure);   // 화면을 돌려도 다시 열리지 않게
        WaveEye.Services.MeasureReminder.OpenMeasureRequested = true;
    }
}
