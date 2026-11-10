namespace WaveEye.Pages;

/// <summary>
/// 카카오 로그인 흐름.
/// 카카오 로그인 → 서비스 동의 기록 확인
///   ├ 이미 동의함 → 홈
///   └ 동의 기록 없음(첫 카카오 로그인) → 약관 동의 화면 → 프로필 설정 → 홈
/// </summary>
public static class KakaoLogin
{
    static bool busy;

    public static async Task StartAsync(Page page)
    {
        if (busy) return;   // 버튼 연타 방지
        busy = true;
        try
        {
            try
            {
                await SupabaseAuth.SignInWithKakaoAsync();
            }
            catch (OperationCanceledException)
            {
                return;   // 사용자가 카카오 로그인 화면을 닫음 → 아무 안내 없이 그대로
            }
            catch (Exception ex)
            {
                await ServerErrors.ShowAsync(page, ex, "카카오로 로그인하지 못했어요");
                return;
            }

            bool consented = true;
            try { consented = (await ApiClient.GetConsentsAsync()).RequiredSatisfied; }
            catch (Exception ex)
            {
                // 확인이 안 되면 일단 홈으로. 측정 시작 전에 EnsureConsentAsync가 다시 확인한다.
                System.Diagnostics.Debug.WriteLine($"[WaveEye] consent check failed: {ex.Message}");
            }

            if (consented) Nav.SetRoot(new MainTabsPage());
            else await Nav.Push(new ConsentPage());
        }
        finally { busy = false; }
    }
}
