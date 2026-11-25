namespace WaveEye.Analysis;

/// <summary>
/// 잊지 않게 알림(미접속 알림, 2026-11-25 사용자 결정): 측정 알림을 켜지 않은 사람이 3일 동안 앱을 열지 않으면 알려 준다.
///  - 마지막으로 앱을 쓴 날(D) 기준 D+3일 저녁 8시에 한 번, 그래도 안 열면 D+7일 저녁 8시에 한 번 더, 그다음은 보내지 않는다
///    (계속 보내면 귀찮아서 앱을 지울 수 있음).
///  - 시각을 "마지막 사용 시각 + 72시간"이 아니라 저녁 8시로 고정해 새벽에 울리지 않게 한다.
///  - 앱을 다시 쓰면 D가 바뀌어 처음부터 다시 센다(예약은 안드로이드 쪽 InactivityReminderAndroid가 한다).
/// 문구는 건강 상태를 판단하지 않고 측정만 권한다.
/// </summary>
public static class InactivityPlan
{
    /// <summary>마지막 사용일로부터 며칠째에 보낼지</summary>
    public static readonly int[] Days = [3, 7];

    /// <summary>보내는 시각(휴대폰 시간대, 시)</summary>
    public const int Hour = 20;

    /// <summary>예약이 조금 늦게 울려도(휴대폰 절전 등) 같은 회차로 보는 여유</summary>
    static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(30);

    /// <summary>회차별 알림 시각</summary>
    public static DateTime TriggerAt(DateTime lastUsed, int stage) => lastUsed.Date.AddDays(Days[stage - 1]).AddHours(Hour);

    /// <summary>now 다음의 첫 알림 시각. 두 번 모두 지났으면 null(더 보내지 않음).</summary>
    public static DateTime? NextTrigger(DateTime lastUsed, DateTime now)
    {
        for (int stage = 1; stage <= Days.Length; stage++)
        {
            var at = TriggerAt(lastUsed, stage);
            if (at > now.AddSeconds(1)) return at;
        }
        return null;
    }

    /// <summary>
    /// 지금(now) 울린 알림이 몇 번째인지. 아직 첫 회차 시각 전이면 0(보내지 않음), 마지막 회차 시각이 한참 지났으면 0.
    /// </summary>
    public static int StageAt(DateTime lastUsed, DateTime now)
    {
        for (int stage = Days.Length; stage >= 1; stage--)
        {
            var at = TriggerAt(lastUsed, stage);
            if (now >= at - Tolerance)
            {
                // 다음 회차 시각이 지난 뒤에 늦게 울린 앞 회차는 보내지 않는다(휴대폰이 며칠 꺼져 있던 경우)
                if (stage == Days.Length && now > at + TimeSpan.FromDays(1)) return 0;
                return stage;
            }
        }
        return 0;
    }

    /// <summary>회차별 알림 제목·내용</summary>
    public static (string Title, string Text) Message(int stage) => stage >= 2
        ? ("일주일 동안 측정이 없었어요", "30초면 오늘의 심박·호흡을 확인할 수 있어요. 가볍게 다시 시작해 볼까요?")
        : ("며칠 측정을 쉬었어요", "오늘 30초만 카메라를 바라보고 나의 리듬을 확인해 볼까요?");
}
