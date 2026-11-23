using Android.App;
using Android.Content;
using AndroidX.Core.App;
using WaveEye.Services;

namespace WaveEye.Platforms.Android;

/// <summary>
/// 측정 알림 예약(안드로이드 AlarmManager). 앱이 꺼져 있어도 정한 시각에 알림이 온다.
///   - 한 번에 "다음 1회"만 예약하고, 알림이 울리면(ReminderReceiver) 그다음 회차를 다시 예약한다.
///   - 정확한 시각 예약(SCHEDULE_EXACT_ALARM)은 안드로이드 14부터 사용자가 따로 허용해야 해서 쓰지 않는다.
///     대신 절전 중에도 울리는 SetAndAllowWhileIdle을 쓴다 → 휴대폰 절전 상태에 따라 몇 분 늦게 올 수 있다.
///   - 휴대폰을 다시 켜거나 앱을 업데이트하면 예약이 지워지므로 ReminderBootReceiver가 다시 예약한다.
/// 설정은 앱 전용 저장소(SharedPreferences "waveeye_reminder")에 둔다. 알림 받는 쪽(Receiver)은 앱 화면이 없을 때도
/// 실행되므로 화면 쪽 코드에 기대지 않고 여기서 직접 읽는다.
/// </summary>
public static class MeasureReminderAndroid
{
    public const string ChannelId = "measure_reminder";
    public const string ExtraOpenMeasure = "waveeye_open_measure";
    const string PrefsName = "waveeye_reminder";
    const int AlarmRequestCode = 7101, OpenRequestCode = 7102, NotificationId = 7103;

    public static ReminderSettings Load(Context context)
    {
        var p = context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
        var d = ReminderSettings.Default;
        return new ReminderSettings(
            p.GetBoolean("enabled", d.Enabled),
            Math.Clamp(p.GetInt("hour", d.Hour), 0, 23),
            Math.Clamp(p.GetInt("minute", d.Minute), 0, 59),
            p.GetInt("days", d.DaysMask) & ReminderSettings.EveryDay);
    }

    /// <summary>저장 → 다시 예약. 다음 알림 시각(없으면 null)을 돌려준다.</summary>
    public static DateTime? Save(Context context, ReminderSettings settings)
    {
        var editor = context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!.Edit()!;
        editor.PutBoolean("enabled", settings.Enabled);
        editor.PutInt("hour", settings.Hour);
        editor.PutInt("minute", settings.Minute);
        editor.PutInt("days", settings.DaysMask);
        editor.Apply();
        return Reschedule(context);
    }

    /// <summary>예전 예약을 지우고, 켜져 있으면 다음 1회를 예약한다.</summary>
    public static DateTime? Reschedule(Context context)
    {
        var alarms = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarms is null) return null;
        var pending = AlarmIntent(context);
        alarms.Cancel(pending);

        var next = Load(context).NextTrigger(DateTime.Now);
        if (next is null) return null;
        long when = new DateTimeOffset(next.Value).ToUnixTimeMilliseconds();   // 휴대폰 시간대 → 실제 시각(ms)
        alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
        AppLog.Info($"reminder scheduled {next.Value:MM-dd HH:mm}");
        return next;
    }

    static PendingIntent AlarmIntent(Context context)
    {
        var intent = new Intent(context, typeof(ReminderReceiver));
        return PendingIntent.GetBroadcast(context, AlarmRequestCode, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    /// <summary>"측정할 시간이에요" 알림. 누르면 앱이 열리고 측정 준비로 간다(MainActivity → MainTabsPage).</summary>
    public static void ShowNotification(Context context)
    {
        EnsureChannel(context);
        var open = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!)!;
        open.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        open.PutExtra(ExtraOpenMeasure, true);
        var contentIntent = PendingIntent.GetActivity(context, OpenRequestCode, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        // 상태 표시줄 아이콘은 흰색 한 가지 색이어야 해서 앱 아이콘 대신 전용 그림(Resources/drawable/ic_stat_waveeye.xml)을 쓴다
        int icon = context.Resources!.GetIdentifier("ic_stat_waveeye", "drawable", context.PackageName);
        if (icon == 0) icon = global::Android.Resource.Drawable.IcDialogInfo;

        var builder = new NotificationCompat.Builder(context, ChannelId);
        builder.SetSmallIcon(icon);
        builder.SetContentTitle("측정할 시간이에요");
        builder.SetContentText("30초만 카메라를 바라보면 오늘의 리듬을 확인할 수 있어요.");
        builder.SetColor(unchecked((int)0xFF1565D0));
        builder.SetContentIntent(contentIntent);
        builder.SetAutoCancel(true);
        builder.SetPriority(NotificationCompat.PriorityDefault);
        var notification = builder.Build();
        if (notification is null) return;
        // 안드로이드 13 이상에서 알림 권한이 꺼져 있으면 아무것도 표시되지 않는다(오류 없음)
        NotificationManagerCompat.From(context)?.Notify(NotificationId, notification);
    }

    static void EnsureChannel(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager?.GetNotificationChannel(ChannelId) is not null) return;
        var channel = new NotificationChannel(ChannelId, "측정 알림", NotificationImportance.Default)
        {
            Description = "정한 시간에 측정을 알려 드려요",
        };
        manager?.CreateNotificationChannel(channel);
    }
}

/// <summary>예약한 시각이 되면 실행된다: 알림을 띄우고 다음 회차를 예약한다.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public class ReminderReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        try
        {
            if (MeasureReminderAndroid.Load(context).Enabled) MeasureReminderAndroid.ShowNotification(context);
            MeasureReminderAndroid.Reschedule(context);
        }
        catch (Exception ex) { AppLog.Warn($"reminder fire failed: {ex.Message}"); }
    }
}

/// <summary>
/// 휴대폰을 다시 켜거나, 앱을 업데이트하거나, 시각·시간대를 바꾸면 안드로이드가 예약을 지우거나 어긋나므로 다시 예약한다.
/// (이 방송들은 안드로이드만 보낼 수 있어 다른 앱이 흉내 낼 수 없다)
/// </summary>
[BroadcastReceiver(Enabled = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged })]
public class ReminderBootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        try { MeasureReminderAndroid.Reschedule(context); }
        catch (Exception ex) { AppLog.Warn($"reminder reschedule failed: {ex.Message}"); }
    }
}
