using Android.App;
using Android.Content;
using AndroidX.Core.App;
using WaveEye.Services;

namespace WaveEye.Platforms.Android;

/// <summary>
/// 측정 알림 예약(안드로이드 AlarmManager). 앱이 꺼져 있어도 정한 시각에 알림이 온다.
///   - 한 번에 "다음 1회"만 예약하고, 알림이 울리면(ReminderReceiver) 그다음 회차를 다시 예약한다.
///   - 정한 분(分)에 울리도록 정확한 예약(SetExactAndAllowWhileIdle)을 쓴다. 권한은 AndroidManifest의
///     SCHEDULE_EXACT_ALARM(12 이하)·USE_EXACT_ALARM(13 이상, 설치 시 자동 허용). 혹시 허용이 없으면 대략 예약으로 대신한다
///     (예전에는 대략 예약만 써서 10:20 알림이 10:21에 왔다).
///   - 소리·진동은 안드로이드 8 이상에서 "알림 채널"마다 처음 만들 때 정해지고 바꿀 수 없다.
///     그래서 방식(소리+진동 / 소리 / 진동 / 무음)마다 채널을 따로 만들고, 알림을 보낼 때 고른 채널을 쓴다.
///   - 휴대폰을 다시 켜거나 앱을 업데이트하면 예약이 지워지므로 ReminderBootReceiver가 다시 예약한다.
/// 설정은 앱 전용 저장소(SharedPreferences "waveeye_reminder")에 둔다. 알림 받는 쪽(Receiver)은 앱 화면이 없을 때도
/// 실행되므로 화면 쪽 코드에 기대지 않고 여기서 직접 읽는다.
/// </summary>
public static class MeasureReminderAndroid
{
    const string OldChannelId = "measure_reminder";   // 첫 버전 채널(방식 구분 없음) → 지운다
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
            p.GetInt("days", d.DaysMask) & ReminderSettings.EveryDay,
            (ReminderAlert)Math.Clamp(p.GetInt("alert", (int)d.Alert), 0, 3));
    }

    /// <summary>저장 → 다시 예약. 다음 알림 시각(없으면 null)을 돌려준다.</summary>
    public static DateTime? Save(Context context, ReminderSettings settings)
    {
        var editor = context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!.Edit()!;
        editor.PutBoolean("enabled", settings.Enabled);
        editor.PutInt("hour", settings.Hour);
        editor.PutInt("minute", settings.Minute);
        editor.PutInt("days", settings.DaysMask);
        editor.PutInt("alert", (int)settings.Alert);
        editor.Apply();
        var next = Reschedule(context);
        InactivityReminderAndroid.Reschedule(context);   // 측정 알림을 켜면 잊지 않게 알림은 쉬고, 끄면 다시 예약한다
        return next;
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
        bool exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || alarms.CanScheduleExactAlarms();
        if (exact) alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
        else alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
        AppLog.Info($"reminder scheduled {next.Value:MM-dd HH:mm} exact={exact}");
        return next;
    }

    static PendingIntent AlarmIntent(Context context)
    {
        var intent = new Intent(context, typeof(ReminderReceiver));
        return PendingIntent.GetBroadcast(context, AlarmRequestCode, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    /// <summary>"측정할 시간이에요" 알림. 누르면 앱이 열리고 측정 준비로 간다(MainActivity → MainTabsPage).</summary>
    public static void ShowNotification(Context context) => ShowNotification(context, Load(context).Alert);

    public static void ShowNotification(Context context, ReminderAlert alert)
    {
        var channelId = EnsureChannel(context, alert);
        var open = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!)!;
        open.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        open.PutExtra(ExtraOpenMeasure, true);
        var contentIntent = PendingIntent.GetActivity(context, OpenRequestCode, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        // 상태 표시줄 아이콘은 흰색 한 가지 색이어야 해서 앱 아이콘 대신 전용 그림(Resources/drawable/ic_stat_waveeye.xml)을 쓴다
        int icon = context.Resources!.GetIdentifier("ic_stat_waveeye", "drawable", context.PackageName);
        if (icon == 0) icon = global::Android.Resource.Drawable.IcDialogInfo;

        var builder = new NotificationCompat.Builder(context, channelId);
        builder.SetSmallIcon(icon);
        builder.SetContentTitle("측정할 시간이에요");
        builder.SetContentText("30초만 카메라를 바라보면 오늘의 리듬을 확인할 수 있어요.");
        builder.SetColor(unchecked((int)0xFF1565D0));
        builder.SetContentIntent(contentIntent);
        builder.SetAutoCancel(true);
        // 안드로이드 7 이하는 채널이 없어 알림마다 소리·진동을 정한다(8 이상은 채널 설정이 쓰인다)
        builder.SetPriority(alert == ReminderAlert.Silent ? NotificationCompat.PriorityLow : NotificationCompat.PriorityHigh);
        if (alert is ReminderAlert.SoundAndVibrate or ReminderAlert.SoundOnly)
            builder.SetSound(global::Android.Media.RingtoneManager.GetDefaultUri(global::Android.Media.RingtoneType.Notification));
        builder.SetVibrate(alert is ReminderAlert.SoundAndVibrate or ReminderAlert.VibrateOnly ? VibratePattern : new long[] { 0 });
        var notification = builder.Build();
        if (notification is null) return;
        // 안드로이드 13 이상에서 알림 권한이 꺼져 있으면 아무것도 표시되지 않는다(오류 없음)
        NotificationManagerCompat.From(context)?.Notify(NotificationId, notification);
    }

    static readonly long[] VibratePattern = { 0, 400, 200, 400 };

    static string ChannelIdFor(ReminderAlert alert) => alert switch
    {
        ReminderAlert.SoundOnly => "reminder_sound",
        ReminderAlert.VibrateOnly => "reminder_vibrate",
        ReminderAlert.Silent => "reminder_silent",
        _ => "reminder_sound_vibrate",
    };

    /// <summary>고른 방식의 알림 채널을 (없으면) 만들고 그 ID를 돌려준다.</summary>
    static string EnsureChannel(Context context, ReminderAlert alert)
    {
        var id = ChannelIdFor(alert);
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return id;
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null) return id;
        if (manager.GetNotificationChannel(OldChannelId) is not null) manager.DeleteNotificationChannel(OldChannelId);
        if (manager.GetNotificationChannel(id) is not null) return id;

        // 소리·진동이 있는 방식은 "높음"(화면 위에 잠깐 뜸), 무음은 "낮음"(상단 알림창에만, 소리·진동·팝업 없음)
        var importance = alert == ReminderAlert.Silent ? NotificationImportance.Low : NotificationImportance.High;
        var channel = new NotificationChannel(id, $"측정 알림 ({ReminderSettings.AlertName(alert)})", importance)
        {
            Description = ReminderSettings.AlertDescription(alert),
        };
        if (alert is ReminderAlert.SoundAndVibrate or ReminderAlert.SoundOnly)
        {
            var audio = new global::Android.Media.AudioAttributes.Builder()
                .SetUsage(global::Android.Media.AudioUsageKind.Notification)!
                .SetContentType(global::Android.Media.AudioContentType.Sonification)!
                .Build();
            channel.SetSound(global::Android.Media.RingtoneManager.GetDefaultUri(global::Android.Media.RingtoneType.Notification), audio);
        }
        else channel.SetSound(null, null);
        bool vibrate = alert is ReminderAlert.SoundAndVibrate or ReminderAlert.VibrateOnly;
        channel.EnableVibration(vibrate);
        if (vibrate) channel.SetVibrationPattern(VibratePattern);
        manager.CreateNotificationChannel(channel);
        return id;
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
        try { InactivityReminderAndroid.Reschedule(context); }   // 잊지 않게 알림도 같은 이유로 다시 예약
        catch (Exception ex) { AppLog.Warn($"inactivity reschedule failed: {ex.Message}"); }
    }
}
