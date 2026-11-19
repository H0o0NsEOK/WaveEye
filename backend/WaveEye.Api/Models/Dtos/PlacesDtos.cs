namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /places/nearby 요청 본문. 예: { "type": "pharmacy", "latitude": 37.5665, "longitude": 126.9780 }
/// 위치를 주소(?lat=)가 아니라 본문으로 받는 이유: 주소는 서버·프록시 요청 기록에 남을 수 있다.
/// 값 검사는 PlacesService가 한다(앱이 분기할 수 있는 고정 code를 주려고).
/// </summary>
public class NearbyPlacesRequest
{
    /// <summary>hospital(병·의원) / pharmacy(약국) / emergency(응급실). 대소문자 구분 없음</summary>
    public string? Type { get; set; }

    /// <summary>위도(WGS84). 한국 범위 33~39</summary>
    public double? Latitude { get; set; }

    /// <summary>경도(WGS84). 한국 범위 124~132</summary>
    public double? Longitude { get; set; }

    /// <summary>true면 지금 영업 중인 곳(응급실은 항상)만</summary>
    public bool OpenNow { get; set; }
}

/// <summary>GET /places/config 응답: 앱 지도 탭이 카카오 지도를 그릴 JavaScript 키</summary>
public record PlacesConfigResponse(string KakaoJavaScriptKey);

/// <summary>
/// 병원·약국·응급실 하나(앱 app/Services/Places.cs의 PlaceItem과 같은 모양).
/// </summary>
/// <param name="Id">공공데이터 기관 ID(hpid)</param>
/// <param name="Kind">세부 종류(예: 의원, 한의원, 치과의원, 약국, 종합병원)</param>
/// <param name="DistanceKm">요청 위치에서 직선거리(km, 소수 둘째 자리)</param>
/// <param name="OpenStatus">OPEN(영업 중) / CLOSED(영업 종료) / UNKNOWN(시간 정보 없음) / ALWAYS(응급실, 24시간)</param>
/// <param name="TodayHours">오늘 운영 시간 "09:00~19:00"(한국 시간, 오늘 요일 기준). 시간 정보가 없거나 응급실이면 null</param>
public record PlaceResponse(
    string Id, string Name, string Kind, string? Address, string? Phone,
    double Latitude, double Longitude, double DistanceKm,
    string OpenStatus, string? TodayHours);

/// <summary>POST /places/nearby 응답. 가까운 순. Type은 소문자(hospital / pharmacy / emergency)</summary>
public record NearbyPlacesResponse(string Type, DateTimeOffset CheckedAt, string Source, IReadOnlyList<PlaceResponse> Items);
