namespace WaveEye.Services;

/// <summary>
/// 서버 주소와 공개 설정값. 여기에는 "앱에 넣어도 되는" 공개값만 둔다.
/// ⚠️ service_role / secret 키, DB 비밀번호는 절대 앱에 넣지 않는다(앱 파일은 누구나 풀어볼 수 있음).
/// </summary>
public static class AppConfig
{
    /// <summary>백엔드 API (Render). 무료 서버라 잠들어 있으면 첫 요청이 최대 1분 걸린다.</summary>
    public const string ApiBaseUrl = "https://waveeye-api.onrender.com";

    /// <summary>Supabase 프로젝트 주소 (로그인·영상 업로드에 사용)</summary>
    public const string SupabaseUrl = "https://zmxggaqtbqensvzjoflm.supabase.co";

    /// <summary>Supabase publishable key — 앱에 넣도록 만들어진 공개용 키(RLS로 보호됨)</summary>
    public const string SupabasePublishableKey = "sb_publishable_duc6S0Hn3nUHbs6TjHj67g_aBoI68qG";

    /// <summary>사용자가 동의하는 약관 문구의 버전. 약관이 바뀌면 올리고, 앱이 다시 동의를 받는다.</summary>
    public const string ConsentTextVersion = "2026-11-04";

    /// <summary>촬영 길이(초). 팀 결정: 60초 (서버는 55~65초 허용)</summary>
    public const int RecordingSeconds = 60;
}
