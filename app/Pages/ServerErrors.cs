namespace WaveEye.Pages;

/// <summary>
/// 서버 오류를 사용자 문구로 안내하는 공통 처리.
/// - 401(로그인 만료·탈퇴한 계정): 로그인 정보를 지우고 서비스 소개 화면으로 보낸다.
/// - 그 밖의 서버 오류: 서버가 준 한국어 설명(ApiException.Message)을 보여 준다.
/// </summary>
public static class ServerErrors
{
    public static async Task ShowAsync(Page page, Exception ex, string title = "문제가 생겼어요")
    {
        if (ex is ApiException { StatusCode: 401 } expired)
        {
            await page.DisplayAlertAsync("다시 로그인해 주세요", expired.Message, "확인");
            SupabaseAuth.ClearSession();
            Nav.SetRoot(new IntroPage());
            return;
        }
        System.Diagnostics.Debug.WriteLine($"[WaveEye] server error: {ex}");
        var message = ex is ApiException api ? api.Message : "잠시 후 다시 시도해 주세요.";
        await page.DisplayAlertAsync(title, message, "확인");
    }

    /// <summary>
    /// 측정 전 필수 동의(영상 업로드·건강 데이터)를 확인하고, 없으면 그 자리에서 동의를 받는다.
    /// 회원가입 때 동의하면 보통 이미 있지만, 다른 경로로 만든 계정이나 동의 철회 후를 대비한다.
    /// 측정을 진행해도 되면 true.
    /// </summary>
    public static async Task<bool> EnsureConsentAsync(Page page)
    {
        if (!AppConfig.UseServer) return true;
        try
        {
            var status = await ApiClient.GetConsentsAsync();
            if (status.RequiredSatisfied) return true;

            bool agree = await page.DisplayAlertAsync(
                "측정 전 동의가 필요해요",
                "측정 영상을 서버에 올려 심박수·호흡수를 분석하고, 결과를 건강 데이터로 저장해요. " +
                "원본 영상은 분석이 끝나면 삭제돼요.\n\n자세한 내용은 '개인정보 수집·이용 동의'에서 확인할 수 있어요.",
                "동의하고 계속", "취소");
            if (!agree) return false;

            var active = status.Active.Select(c => c.Purpose).ToHashSet();
            foreach (var purpose in new[] { "VIDEO_UPLOAD", "HEALTH_DATA" })
                if (!active.Contains(purpose)) await ApiClient.GiveConsentAsync(purpose);
            return true;
        }
        catch (Exception ex)
        {
            await ShowAsync(page, ex, "동의 상태를 확인하지 못했어요");
            return false;
        }
    }

    /// <summary>회원가입 직후: 가입 화면에서 동의한 개인정보 수집·이용(영상 처리 포함)을 서버 동의 기록으로 남긴다.</summary>
    public static async Task RecordSignupConsentsAsync()
    {
        if (!AppConfig.UseServer) return;
        try
        {
            await ApiClient.GiveConsentAsync("VIDEO_UPLOAD");
            await ApiClient.GiveConsentAsync("HEALTH_DATA");
        }
        catch (Exception ex)
        {
            // 실패해도 측정 시작 때 EnsureConsentAsync가 다시 받는다
            System.Diagnostics.Debug.WriteLine($"[WaveEye] consent save failed: {ex.Message}");
        }
    }
}
