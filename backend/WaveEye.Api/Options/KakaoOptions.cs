namespace WaveEye.Api.Options;

/// "Kakao" 설정 섹션. AdminKey는 비밀값이라 appsettings.json에 넣지 않고
/// user-secrets(Kakao:AdminKey) 또는 환경 변수(Kakao__AdminKey)로만 넣는다.
public class KakaoOptions
{
    public const string SectionName = "Kakao";

    /// 카카오 어드민 키. 비어 있으면 연결 끊기를 건너뛴다. 로그에 절대 남기지 않는다.
    public string AdminKey { get; set; } = string.Empty;

    /// 카카오 지도 JavaScript 키. 앱 지도 탭(WebView)이 지도를 그릴 때 GET /places/config로 받아 간다.
    /// 카카오 콘솔에 등록한 도메인(https://waveeye-api.onrender.com)에서만 동작해 비밀값은 아니지만,
    /// 바꿀 때 앱을 다시 배포하지 않도록 서버 설정(Kakao:JavaScriptKey / 환경 변수 Kakao__JavaScriptKey)으로 둔다. 비어 있으면 503 PLACES_NOT_CONFIGURED
    public string JavaScriptKey { get; set; } = string.Empty;
}