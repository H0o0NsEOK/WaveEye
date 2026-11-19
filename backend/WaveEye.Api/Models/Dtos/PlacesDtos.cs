namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /places/nearby 요청 본문. 예: { "type": "PHARMACY", "latitude": 37.5665, "longitude": 126.9780, "openNow": false }
/// 위치를 주소(?lat=)가 아니라 본문으로 받는 이유: 주소는 서버·프록시 요청 기록에 남을 수 있다.
/// 값 검사는 PlacesService가 한다(앱이 분기할 수 있는 고정 code를 주려고).
/// </summary>
public class NearbyPlacesRequest
{
    /// <summary>PHARMACY(약국) / HOSPITAL(병·의원) / EMERGENCY(응급실)</summary>
    public string? Type { get; set; }

    /// <summary>위도(WGS84). 한국 범위 33~39</summary>
    public double? Latitude { get; set; }

    /// <summary>경도(WGS84). 한국 범위 124~132</summary>
    public double? Longitude { get; set; }

    /// <summary>true면 지금 영업 중인 곳(응급실은 항상)만</summary>
    public bool OpenNow { get; set; }
}

/// <summary>오늘 운영 시간(한국 시간, "09:00"). 공공 API의 오늘 요일 시간이며 공휴일·임시 휴무는 반영되지 않을 수 있다</summary>
public record PlaceHours(string Open, string Close);

/// <summary>
/// 한 곳. OpenStatus: OPEN(영업 중) / CLOSED(영업 종료) / UNKNOWN(시간 정보 없음) / ALWAYS(응급실, 24시간)
/// DistanceM은 요청한 위치에서 직선거리(m)
/// </summary>
public record PlaceResponse(
    string Id, string Name, string Kind, string? Address, string? Phone,
    int DistanceM, double? Latitude, double? Longitude,
    PlaceHours? TodayHours, string OpenStatus);

/// <summary>POST /places/nearby 응답. 가까운 순</summary>
public record NearbyPlacesResponse(string Type, IReadOnlyList<PlaceResponse> Places, DateTimeOffset CheckedAt, string Source);
