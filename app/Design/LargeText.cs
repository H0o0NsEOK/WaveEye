namespace WaveEye.Design;

/// <summary>
/// 큰 글씨 모드(2026-11-26). 은행 앱의 "큰 글씨" 보기처럼 홈 화면 위 스위치(또는 마이페이지 → 화면 설정)로 켠다.
///   - 켜면 앱 안 모든 글자가 커진다. 작은 글자일수록 많이 커진다(11 → 15, 13 → 17, 16 → 20, 27 → 31, 숫자 44 → 50).
///     작은 안내 문구(11~12)가 가장 읽기 어려웠으므로 비율보다 "+4"를 기본으로 잡았다.
///   - 버튼·칩·입력칸은 커진 글자가 잘리지 않도록 높이를 조금(6) 늘린다.
///   - 화면은 만들 때 글자 크기가 정해지므로, 바꾸면 메인 화면을 새로 만든다(MainTabsPage.ApplyLargeText).
///   - 설정은 이 휴대폰에만 저장한다(Preferences, 서버로 보내지 않음).
///   - 휴대폰 설정의 글자 크기와 함께 적용된다(둘 다 키우면 더 커진다).
/// 화면 코드에서는 Ui.Text를 쓰면 저절로 적용되고, Label을 직접 만들 때만 LargeText.Size(크기)를 쓴다.
/// </summary>
public static class LargeText
{
    const string Key = "ui.large_text";
    static bool? on;

    /// <summary>큰 글씨 모드가 켜져 있는지(처음 한 번 읽고 기억)</summary>
    public static bool On
    {
        get
        {
            if (on is { } v) return v;
            try { on = Preferences.Default.Get(Key, false); }
            catch { on = false; }
            return on.Value;
        }
        set
        {
            on = value;
            try { Preferences.Default.Set(Key, value); } catch { /* 저장 못 해도 이번 실행에는 적용 */ }
        }
    }

    /// <summary>글자 크기. 꺼져 있으면 그대로, 켜져 있으면 +4(30 이상 큰 숫자는 +6)</summary>
    public static double Size(double size) => !On ? size : size + (size >= 30 ? 6 : 4);

    /// <summary>
    /// 자리가 좁은 곳(아래 탭 이름 등)은 커지더라도 max를 넘지 않게.
    /// 꺼져 있으면 원래 크기 그대로.
    /// </summary>
    public static double Size(double size, double max) => !On ? size : Math.Min(Size(size), Math.Max(size, max));

    /// <summary>버튼·칩·입력칸처럼 높이가 정해진 상자의 높이(켜져 있으면 +6)</summary>
    public static double Height(double height) => On ? height + 6 : height;
}
