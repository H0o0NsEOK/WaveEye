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

    /// <summary>사용자가 동의한 약관 문구의 버전(DB consent_records.text_version, 최대 20자). 약관 화면(LegalTexts)과 같은 값.</summary>
    public const string ConsentTextVersion = LegalTexts.TextVersion;

    /// <summary>
    /// true: 실제 서버(Supabase Auth + 백엔드 API)를 사용한다.
    /// false: 서버 없이 화면만 확인하는 기기 내 가짜 구현(LocalAuthService 등)을 사용한다. 화면 작업용.
    /// </summary>
    public static readonly bool UseServer = true;

    /// <summary>분석 결과를 기다리는 최대 시간. 넘으면 "기록에서 나중에 확인" 안내 후 홈으로 간다.</summary>
    public static readonly TimeSpan AnalysisWaitLimit = TimeSpan.FromMinutes(3);
}
