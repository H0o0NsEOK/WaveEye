namespace WaveEye.Api.Options;

/// <summary>
/// "PublicData" 설정 섹션: 공공데이터포털(국립중앙의료원) 병·의원·약국·응급의료기관 조회 API.
/// ServiceKey는 비밀값이라 appsettings.json에 넣지 않고 user-secrets(PublicData:ServiceKey) 또는
/// 환경 변수(PublicData__ServiceKey)로만 넣는다. 공공데이터포털의 "일반 인증키(Decoding)"를 넣는다
/// (코드가 주소에 붙일 때 한 번 인코딩하므로, Encoding 키를 넣으면 두 번 인코딩되어 "등록되지 않은 키" 오류가 난다).
/// </summary>
public class PublicDataOptions
{
    public const string SectionName = "PublicData";

    /// 공공데이터포털 인증키(Decoding). 비어 있으면 주변 찾기 API가 503을 돌려준다. 로그에 절대 남기지 않는다.
    public string ServiceKey { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://apis.data.go.kr";

    /// 한 번에 돌려줄 곳 수(가까운 순)
    public int MaxResults { get; set; } = 20;

    /// 같은 동네(좌표 약 100m 단위)·같은 종류 결과를 메모리에 두는 시간(분). 공공 API 하루 호출 한도를 아낀다
    public int CacheMinutes { get; set; } = 5;

    /// 공공 API 응답을 기다리는 최대 시간(초)
    public int TimeoutSeconds { get; set; } = 10;
}
