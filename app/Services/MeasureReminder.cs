namespace WaveEye.Services;

// ─────────────────────────────────────────────────────────────────────────────
// 측정 알림: 사용자가 정한 요일·시각에 "측정할 시간이에요" 알림을 보낸다(마이페이지 → 측정 알림).
// 알림은 휴대폰 안에서만 예약한다(서버·계정과 무관, 기기를 바꾸면 다시 설정). 실제 예약은 안드로이드 쪽
// Platforms/Android/MeasureReminderAndroid.cs 가 하고, 여기에는 설정값과 "다음 알림 시각" 계산만 둔다(테스트 가능).
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>측정 알림 설정</summary>
/// <param name="Enabled">알림 받기</param>
/// <param name="Hour">시(0~23, 휴대폰 시간대)</param>
/// <param name="Minute">분(0~59)</param>
/// <param name="DaysMask">요일 비트(일=1, 월=2, 화=4 … 토=64). 127 = 매일</param>
public sealed record ReminderSettings(bool Enabled, int Hour, int Minute, int DaysMask)
{
    public const int EveryDay = 0b111_1111;
    public const int Weekdays = 0b011_1110;   // 월~금

    /// <summary>처음 값: 꺼짐, 매일 저녁 9시</summary>
    public static ReminderSettings Default { get; } = new(false, 21, 0, EveryDay);

    public bool IsOn(DayOfWeek day) => (DaysMask & (1 << (int)day)) != 0;

    /// <summary>
    /// now 이후 첫 알림 시각(휴대폰 시간대). 꺼져 있거나 요일을 하나도 고르지 않았으면 null.
    /// 지금과 같은 분이면 다음 회차로 넘긴다(방금 울린 알림이 같은 시각에 다시 예약되지 않게).
    /// </summary>
    public DateTime? NextTrigger(DateTime now)
    {
        if (!Enabled || (DaysMask & EveryDay) == 0) return null;
        var today = now.Date;
        for (int i = 0; i <= 7; i++)
        {
            var day = today.AddDays(i);
            var at = day.AddHours(Hour).AddMinutes(Minute);
            if (at > now.AddSeconds(30) && IsOn(day.DayOfWeek)) return at;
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

    /// <summary>알림을 받을 수 있는지(안드로이드 13 이상은 사용자가 알림을 허용해야 한다). 없으면 한 번 묻는다.</summary>
    public static async Task<bool> EnsurePermissionAsync()
    {
        if (DeviceInfo.Platform != DevicePlatform.Android || !OperatingSystem.IsAndroidVersionAtLeast(33)) return true;
        var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
        if (status == PermissionStatus.Granted) return true;
        status = await Permissions.RequestAsync<Permissions.PostNotifications>();
        return status == PermissionStatus.Granted;
    }
}
