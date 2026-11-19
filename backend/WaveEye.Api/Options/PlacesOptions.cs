namespace WaveEye.Api.Options;

/// <summary>
/// "Places" 설정: 주변 병원·약국·응급실 찾기(GET /places/nearby, /places/config).
/// 키 두 개는 appsettings.json에 넣지 않고 user-secrets 또는 환경 변수로만 넣는다.
///   - Places:PublicDataServiceKey  (환경 변수 Places__PublicDataServiceKey) — 공공데이터포털 일반 인증키(Decoding)
///   - Places:KakaoJavaScriptKey    (환경 변수 Places__KakaoJavaScriptKey)   — 카카오 지도 JavaScript 키
/// 둘 중 하나라도 비어 있으면 /places API는 503 PLACES_NOT_CONFIGURED로 답한다(서버의 다른 기능은 그대로 동작).
/// </summary>
public class PlacesOptions
{
    public const string SectionName = "Places";

    /// <summary>
    /// 공공데이터포털(data.go.kr) 인증키. 국립중앙의료원 병·의원 / 약국 / 응급의료기관 API 활용신청 후 받는 "일반 인증키(Decoding)".
    /// 이 서버만 알고 앱에는 내려주지 않는다. 로그에 남기지 않는다.
    /// </summary>
    public string PublicDataServiceKey { get; set; } = string.Empty;

    /// <summary>
    /// 카카오 지도 JavaScript 키. 지도 화면(앱 안 WebView)이 지도를 그릴 때 쓰며, 카카오 콘솔에 등록한 도메인에서만 동작한다.
    /// 앱 화면이 받아 가야 하는 값이라 비밀값은 아니지만, 바꿀 때 앱을 다시 배포하지 않도록 서버에서 내려준다.
    /// </summary>
    public string KakaoJavaScriptKey { get; set; } = string.Empty;

    /// <summary>공공데이터 API 주소(기본: 국립중앙의료원). 바뀌면 여기만 고친다.</summary>
    public string BaseUrl { get; set; } = "https://apis.data.go.kr/B552657";

    /// <summary>한 번에 돌려줄 최대 개수(가까운 순)</summary>
    public int MaxResults { get; set; } = 30;

    /// <summary>이 거리(km)보다 먼 곳은 빼고 돌려준다</summary>
    public double MaxDistanceKm { get; set; } = 5;

    /// <summary>
    /// 같은 위치(약 100m 안)·같은 종류 요청은 이 시간(초) 동안 저장해 둔 결과를 쓴다(공공데이터 하루 호출 한도 절약).
    /// "영업 중" 여부는 저장된 결과를 돌려줄 때마다 지금 시각으로 다시 계산한다.
    /// </summary>
    public int CacheSeconds { get; set; } = 300;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(PublicDataServiceKey) && !string.IsNullOrWhiteSpace(KakaoJavaScriptKey);
}
