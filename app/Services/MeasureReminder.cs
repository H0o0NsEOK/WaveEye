namespace WaveEye.Services;

// ─────────────────────────────────────────────────────────────────────────────
// 측정 알림: 사용자가 정한 요일·시각에 "측정할 시간이에요" 알림을 보낸다(마이페이지 → 측정 알림).
// 알림은 휴대폰 안에서만 예약한다(서버·계정과 무관, 기기를 바꾸면 다시 설정). 실제 예약은 안드로이드 쪽
// Platforms/Android/MeasureReminderAndroid.cs 가 하고, 여기에는 설정값과 "다음 알림 시각" 계산만 둔다(테스트 가능).
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>알림이 올 때 휴대폰이 하는 일</summary>
public enum ReminderAlert
{
    /// <summary>소리 + 진동, 화면 위에 잠깐 뜸</summary>
    SoundAndVibrate = 0,
    /// <summary>소리만</summary>
    SoundOnly = 1,
    /// <summary>진동만</summary>
    VibrateOnly = 2,
    /// <summary>소리·진동 없이 상단 알림창에만</summary>
    Silent = 3,
}

/// <summary>측정 알림 설정</summary>
/// <param name="Enabled">알림 받기</param>
/// <param name="Hour">시(0~23, 휴대폰 시간대)</param>
/// <param name="Minute">분(0~59)</param>
/// <param name="DaysMask">요일 비트(일=1, 월=2, 화=4 … 토=64). 127 = 매일</param>
/// <param name="Alert">알림 방식(소리·진동·무음)</param>
public sealed record ReminderSettings(bool Enabled, int Hour, int Minute, int DaysMask, ReminderAlert Alert = ReminderAlert.SoundAndVibrate)
{
    public const int EveryDay = 0b111_1111;
    public const int Weekdays = 0b011_1110;   // 월~금

    /// <summary>처음 값: 꺼짐, 매일 저녁 9시</summary>
    public static ReminderSettings Default { get; } = new(false, 21, 0, EveryDay);

    public bool IsOn(DayOfWeek day) => (DaysMask & (1 << (int)day)) != 0;

    /// <summary>
    /// now 이후 첫 알림 시각(휴대폰 시간대). 꺼져 있거나 요일을 하나도 고르지 않았으면 null.
    /// 이미 지난 시각(방금 울린 알림 포함)은 다음 회차로 넘긴다.
    /// </summary>
    public DateTime? NextTrigger(DateTime now)
    {
        if (!Enabled || (DaysMask & EveryDay) == 0) return null;
        var today = now.Date;
        for (int i = 0; i <= 7; i++)
        {
            var day = today.AddDays(i);
            var at = day.AddHours(Hour).AddMinutes(Minute);
            if (at > now.AddSeconds(1) && IsOn(day.DayOfWeek)) return at;
        }
        return null;
    }

    static readonly string[] DayNames = { "일", "월", "화", "수", "목", "금", "토" };
    public static string DayName(DayOfWeek day) => DayNames[(int)day];

    /// <summary>"매일" / "평일" / "주말" / "월·수·금"</summary>
    public string DaysText => (DaysMask & EveryDay) switch
    {
        EveryDay => "매일",
        Weekdays => "평일",
        0b100_0001 => "주말",
        0 => "요일 없음",
        var m => string.Join("·", Enumerable.Range(1, 7).Select(i => i % 7).Where(i => (m & (1 << i)) != 0).Select(i => DayNames[i])),
    };

    /// <summary>"오후 9:00"</summary>
    public string TimeText => FormatTime(Hour, Minute);

    public static string FormatTime(int hour, int minute) =>
        $"{(hour < 12 ? "오전" : "오후")} {(hour % 12 == 0 ? 12 : hour % 12)}:{minute:00}";

    public static string AlertName(ReminderAlert alert) => alert switch
    {
        ReminderAlert.SoundOnly => "소리만",
        ReminderAlert.VibrateOnly => "진동만",
        ReminderAlert.Silent => "무음",
        _ => "소리 + 진동",
    };

    /// <summary>알림 방식 설명(설정 화면 아래 한 줄)</summary>
    public static string AlertDescription(ReminderAlert alert) => alert switch
    {
        ReminderAlert.SoundOnly => "알림음으로 알려 드려요. 화면 위에 알림이 잠깐 떠요.",
        ReminderAlert.VibrateOnly => "소리 없이 진동으로 알려 드려요. 화면 위에 알림이 잠깐 떠요.",
        ReminderAlert.Silent => "소리·진동 없이 상단 알림창에만 조용히 표시돼요.",
        _ => "알림음과 진동으로 알려 드려요. 화면 위에 알림이 잠깐 떠요.",
    };

    /// <summary>마이페이지 메뉴 설명: "매일 오후 9:00" / "꺼짐"</summary>
    public string Summary => Enabled && (DaysMask & EveryDay) != 0 ? $"{DaysText} {TimeText}" : "꺼짐";
}

/// <summary>화면에서 쓰는 측정 알림 입구. 안드로이드에서만 실제로 예약된다.</summary>
public static class MeasureReminder
{
    /// <summary>알림을 눌러 앱이 열렸는지(홈 화면이 받으면 측정 흐름을 시작하고 지운다)</summary>
    public static bool OpenMeasureRequested { get; set; }

    public static ReminderSettings Load()
    {
#if ANDROID
        return WaveEye.Platforms.Android.MeasureReminderAndroid.Load(global::Android.App.Application.Context);
#else
        return ReminderSettings.Default;
#endif
    }

    /// <summary>저장하고 다시 예약한다(꺼짐이면 예약 취소). 다음 알림 시각을 돌려준다.</summary>
    public static DateTime? Save(ReminderSettings settings)
    {
#if ANDROID
        return WaveEye.Platforms.Android.MeasureReminderAndroid.Save(global::Android.App.Application.Context, settings);
#else
        return null;
#endif
    }

    /// <summary>고른 방식으로 지금 바로 알림을 한 번 보낸다(설정 화면의 "미리 받아 보기").</summary>
    public static void SendPreview(ReminderAlert alert)
    {
#if ANDROID
        WaveEye.Platforms.Android.MeasureReminderAndroid.ShowNotification(global::Android.App.Application.Context, alert);
#endif
    }

    /// <summary>알림을 받을 수 있는지(안드로이드 13 이상은 사용자가 알림을 허용해야 한다). 없으면 한 번 묻는다.</summary>
    public static async Task<bool> EnsurePermissionAsync()
    {
        if (DeviceInfo.Platform != DevicePlatform.Android || !OperatingSystem.IsAndroidVersionAtLeast(33)) return true;
        var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
        if (status == PermissionStatus.Granted) return true;
        status = await Permissions.RequestAsync<Permissions.PostNotifications>();
        return status == PermissionStatus.Granted;
    }

    /// <summary>알림 권한이 이미 있는지(묻지 않고 확인만)</summary>
    public static async Task<bool> HasPermissionAsync()
    {
        if (DeviceInfo.Platform != DevicePlatform.Android || !OperatingSystem.IsAndroidVersionAtLeast(33)) return true;
        return await Permissions.CheckStatusAsync<Permissions.PostNotifications>() == PermissionStatus.Granted;
    }
}

/// <summary>
/// 잊지 않게 알림(미접속 알림, 2026-11-25): 측정 알림을 켜지 않은 사람이 3일 동안 앱을 쓰지 않으면 저녁 8시에 한 번,
/// 7일째 한 번 더 알려 준다(회차·문구는 shared InactivityPlan, 예약은 Platforms/Android/InactivityReminderAndroid).
/// 처음 값은 켜짐이고 마이페이지 → 측정 알림 화면에서 끌 수 있다. 서버는 쓰지 않는다.
/// </summary>
public static class InactivityReminder
{
    /// <summary>첫 결과 저장 때 "잊지 않게 알려 드릴까요?"를 이미 물었는지(한 번만 묻는다)</summary>
    const string AskedKey = "inactivity.asked";

    public static bool IsEnabled
    {
        get
        {
#if ANDROID
            return WaveEye.Platforms.Android.InactivityReminderAndroid.IsEnabled(global::Android.App.Application.Context);
#else
            return false;
#endif
        }
    }

    public static void SetEnabled(bool enabled)
    {
#if ANDROID
        WaveEye.Platforms.Android.InactivityReminderAndroid.SetEnabled(global::Android.App.Application.Context, enabled);
#endif
    }

    /// <summary>앱을 열거나 닫을 때 부른다: 마지막 사용 시각을 적고 다음 알림을 다시 예약(로그아웃 상태면 취소).</summary>
    public static void MarkUsed(bool signedIn)
    {
#if ANDROID
        try { WaveEye.Platforms.Android.InactivityReminderAndroid.MarkUsed(global::Android.App.Application.Context, signedIn); }
        catch (Exception ex) { AppLog.Warn($"inactivity mark failed: {ex.Message}"); }
#endif
    }

    /// <summary>
    /// 첫 측정 결과를 저장했을 때 한 번만 물어볼지: 안드로이드 13 이상이고, 이 알림이 켜져 있고, 측정 알림은 꺼져 있고,
    /// 알림 권한이 아직 없을 때. (권한이 없으면 예약해도 알림이 뜨지 않는다)
    /// </summary>
    public static async Task<bool> ShouldAskAsync()
    {
        if (Preferences.Default.Get(AskedKey, false)) return false;
        if (!IsEnabled || MeasureReminder.Load().Enabled) return false;
        return !await MeasureReminder.HasPermissionAsync();
    }

    /// <summary>물어본 것으로 적어 둔다(다시 묻지 않음)</summary>
    public static void MarkAsked() => Preferences.Default.Set(AskedKey, true);
}
