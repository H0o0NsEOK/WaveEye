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
            await Dialog.AlertAsync(page, "다시 로그인해 주세요", expired.Message);
            SupabaseAuth.ClearSession();
            Nav.SetRoot(new IntroPage());
            return;
        }
        AppLog.Warn($"server error: {ex}");
        var message = ex is ApiException api ? api.Message : "잠시 후 다시 시도해 주세요.";
        await Dialog.AlertAsync(page, title, message);
    }

    /// <summary>건강 데이터(측정 결과) 저장 동의. 모든 측정에 필요하다.</summary>
    public const string HealthData = "HEALTH_DATA";
    /// <summary>영상 업로드 동의. 영상을 서버에 올리는 서버 분석(숨은 화면, 로고 7번)에만 필요하다.</summary>
    public const string VideoUpload = "VIDEO_UPLOAD";
    /// <summary>AI 리포트 해설 동의(선택). 측정 통계(숫자)를 Anthropic의 Claude AI로 보낸다. 리포트에서 AI 해설을 처음 볼 때 받는다.</summary>
    public const string AiSummary = "AI_SUMMARY";

    /// <summary>
    /// 측정 전 필요한 동의를 확인하고, 없으면 그 자리에서 동의를 받는다. 측정을 진행해도 되면 true.
    ///   - 휴대폰 분석(메인 측정): 영상이 휴대폰 밖으로 나가지 않으므로 건강 데이터 동의만 받는다.
    ///   - 서버 분석(useServer): 영상을 서버에 올리므로 영상 업로드 동의도 받는다.
    /// 서버도 같은 기준으로 확인한다(POST /measurements: DEVICE는 HEALTH_DATA만, SERVER는 둘 다).
    /// 회원가입 때 동의하면 보통 이미 있지만, 다른 경로로 만든 계정이나 동의 철회 후를 대비한다.
    /// </summary>
    public static async Task<bool> EnsureConsentAsync(Page page, bool useServer = false)
    {
        if (!AppConfig.UseServer) return true;
        try
        {
            var status = await ApiClient.GetConsentsAsync();
            var active = status.Active.Select(c => c.Purpose).ToHashSet();
            string[] needed = useServer ? [VideoUpload, HealthData] : [HealthData];
            var missing = needed.Where(p => !active.Contains(p)).ToList();
            if (missing.Count == 0) return true;

            bool agree = useServer
                ? await Dialog.ConfirmAsync(page,
                    "영상 업로드 동의가 필요해요",
                    "서버 분석은 측정 영상을 서버에 올려 심박수·호흡수를 분석하고, 결과를 건강 데이터로 저장해요. " +
                    "원본 영상은 분석이 끝나면 삭제돼요.\n\n자세한 내용은 '개인정보 수집·이용 동의'에서 확인할 수 있어요.",
                    "동의하고 계속", "취소")
                : await Dialog.ConfirmAsync(page,
                    "측정 전 동의가 필요해요",
                    "심박수·호흡수는 휴대폰 안에서 계산하고, 측정 영상은 저장하거나 서버로 보내지 않아요. " +
                    "계산된 결과(심박수·호흡수)만 건강 데이터로 저장해요.\n\n자세한 내용은 '개인정보 수집·이용 동의'에서 확인할 수 있어요.",
                    "동의하고 계속", "취소");
            if (!agree) return false;

            foreach (var purpose in missing) await ApiClient.GiveConsentAsync(purpose);
            return true;
        }
        catch (Exception ex)
        {
            await ShowAsync(page, ex, "동의 상태를 확인하지 못했어요");
            return false;
        }
    }

    /// <summary>
    /// 회원가입 직후: 가입 화면에서 동의한 개인정보 수집·이용을 서버 동의 기록(건강 데이터)으로 남긴다.
    /// 영상 업로드 동의는 여기서 받지 않는다. 메인 측정(휴대폰 분석)은 영상을 올리지 않으므로,
    /// 서버 분석을 처음 쓸 때 EnsureConsentAsync(useServer: true)가 따로 받는다(필요한 동의만 받기).
    /// </summary>
    public static async Task RecordSignupConsentsAsync()
    {
        if (!AppConfig.UseServer) return;
        try
        {
            await ApiClient.GiveConsentAsync(HealthData);
        }
        catch (Exception ex)
        {
            // 실패해도 측정 시작 때 EnsureConsentAsync가 다시 받는다
            AppLog.Warn($"consent save failed: {ex.Message}");
        }
    }
}
