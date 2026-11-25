using Android.App;
using Android.Content;
using AndroidX.Core.App;
using WaveEye.Analysis;

namespace WaveEye.Platforms.Android;

/// <summary>
/// 잊지 않게 알림(미접속 알림, 2026-11-25): 측정 알림을 켜지 않은 사람이 3일 동안 앱을 쓰지 않으면 알려 준다.
///   - 앱을 열거나 닫을 때마다 "마지막 사용 시각"을 적고 다음 알림(마지막 사용일 +3일 저녁 8시)을 다시 예약한다.
///     앱을 계속 쓰면 예약이 계속 뒤로 밀려서, 3일 동안 한 번도 안 썼을 때만 울린다. 회차·시각·문구는 shared의 InactivityPlan.
///   - 울리면(InactivityReceiver) 다음 회차(+7일)를 예약하고, 두 번 다 보냈으면 앱을 다시 쓸 때까지 보내지 않는다.
///   - 보내지 않는 경우: 이 알림을 끔 / 측정 알림이 켜져 있음(이미 매일 알림을 받음) / 로그아웃 상태.
///   - 예약 방식(정확한 예약, 재부팅·업데이트 뒤 다시 예약)과 누르면 측정 준비로 가는 동작은 측정 알림과 같다.
/// 설정은 앱 전용 저장소(SharedPreferences "waveeye_inactivity")에 둔다(서버로 보내지 않음).
/// </summary>
public static class InactivityReminderAndroid
{
    const string PrefsName = "waveeye_inactivity";
    const string ChannelId = "inactivity_reminder";
    const int AlarmRequestCode = 7201, OpenRequestCode = 7202, NotificationId = 7203;

    static ISharedPreferences Prefs(Context context) => context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    /// <summary>알림 받기(처음 값: 켜짐)</summary>
    public static bool IsEnabled(Context context) => Prefs(context).GetBoolean("enabled", true);

    public static void SetEnabled(Context context, bool enabled)
    {
        Prefs(context).Edit()!.PutBoolean("enabled", enabled)!.Apply();
        Reschedule(context);
    }

    /// <summary>앱을 열거나 닫을 때: 로그인 상태면 지금을 마지막 사용 시각으로 적고 다시 예약, 로그아웃이면 예약 취소.</summary>
    public static void MarkUsed(Context context, bool signedIn)
    {
        var editor = Prefs(context).Edit()!;
        editor.PutBoolean("signed_in", signedIn);
        if (signedIn) editor.PutLong("last_used", DateTimeOffset.Now.ToUnixTimeMilliseconds());
        editor.Apply();
        Reschedule(context);
    }

    static DateTime? LastUsed(Context context)
    {
        long ms = Prefs(context).GetLong("last_used", 0);
        return ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null;
    }

    /// <summary>지금 이 알림을 보내도 되는지(꺼짐·측정 알림 켜짐·로그아웃이면 안 됨)</summary>
    static bool Active(Context context) =>
        IsEnabled(context) && Prefs(context).GetBoolean("signed_in", false) && !MeasureReminderAndroid.Load(context).Enabled;

    /// <summary>예전 예약을 지우고, 보낼 조건이면 다음 회차를 예약한다. 예약한 시각(없으면 null)을 돌려준다.</summary>
    public static DateTime? Reschedule(Context context)
    {
        var alarms = (AlarmManager?)context.GetSystemService(Context.AlarmService);
        if (alarms is null) return null;
        var pending = AlarmIntent(context);
        alarms.Cancel(pending);

        if (!Active(context) || LastUsed(context) is not { } last) return null;
        var next = InactivityPlan.NextTrigger(last, DateTime.Now);
        if (next is null) return null;
        long when = new DateTimeOffset(next.Value).ToUnixTimeMilliseconds();
        bool exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || alarms.CanScheduleExactAlarms();
        if (exact) alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
        else alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, when, pending);
        AppLog.Info($"inactivity scheduled {next.Value:MM-dd HH:mm} exact={exact}");
        return next;
    }

    static PendingIntent AlarmIntent(Context context)
    {
        var intent = new Intent(context, typeof(InactivityReceiver));
        return PendingIntent.GetBroadcast(context, AlarmRequestCode, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    /// <summary>예약 시각이 되면: 보낼 조건이고 회차가 맞으면 알림을 띄운다(다음 회차 예약은 Reschedule).</summary>
    public static void Fire(Context context)
    {
        if (!Active(context) || LastUsed(context) is not { } last) return;
        int stage = InactivityPlan.StageAt(last, DateTime.Now);
        if (stage == 0) return;
        Show(context, stage);
        AppLog.Info($"inactivity shown stage={stage}");
    }

    /// <summary>알림 띄우기. 누르면 앱이 열리고 측정 준비로 간다(측정 알림과 같은 표시를 쓴다).</summary>
    static void Show(Context context, int stage)
    {
        EnsureChannel(context);
        var open = context.PackageManager!.GetLaunchIntentForPackage(context.PackageName!)!;
        open.SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        open.PutExtra(MeasureReminderAndroid.ExtraOpenMeasure, true);
        var contentIntent = PendingIntent.GetActivity(context, OpenRequestCode, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        int icon = context.Resources!.GetIdentifier("ic_stat_waveeye", "drawable", context.PackageName);
        if (icon == 0) icon = global::Android.Resource.Drawable.IcDialogInfo;

        var (title, text) = InactivityPlan.Message(stage);
        var builder = new NotificationCompat.Builder(context, ChannelId);
        builder.SetSmallIcon(icon);
        builder.SetContentTitle(title);
        builder.SetContentText(text);
        builder.SetStyle(new NotificationCompat.BigTextStyle().BigText(text));   // 두 줄이 넘어도 잘리지 않게
        builder.SetColor(unchecked((int)0xFF1565D0));
        builder.SetContentIntent(contentIntent);
        builder.SetAutoCancel(true);
        builder.SetPriority(NotificationCompat.PriorityDefault);
        var notification = builder.Build();
        if (notification is null) return;
        // 안드로이드 13 이상에서 알림 권한이 꺼져 있으면 아무것도 표시되지 않는다(오류 없음)
        NotificationManagerCompat.From(context)?.Notify(NotificationId, notification);
    }

    /// <summary>알림 채널: 보통 중요도(알림음, 화면 위 팝업 없음). 매일 오는 측정 알림보다 조용하게.</summary>
    static void EnsureChannel(Context context)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null || manager.GetNotificationChannel(ChannelId) is not null) return;
        manager.CreateNotificationChannel(new NotificationChannel(ChannelId, "잊지 않게 알림", NotificationImportance.Default)
        {
            Description = "측정 알림을 꺼 둔 동안 3일 넘게 앱을 쓰지 않으면 알려 드려요.",
        });
    }
}

/// <summary>잊지 않게 알림 예약 시각이 되면 실행된다: 알림을 띄우고 다음 회차를 예약한다.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public class InactivityReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        try
        {
            InactivityReminderAndroid.Fire(context);
            InactivityReminderAndroid.Reschedule(context);
        }
        catch (Exception ex) { AppLog.Warn($"inactivity fire failed: {ex.Message}"); }
    }
}
