namespace WaveEye.Api.Models.Dtos;

/// <summary>GET /places/config 응답: 앱 지도 화면이 카카오 지도를 그릴 때 쓰는 JavaScript 키.</summary>
public record PlacesConfigResponse(string KakaoJavaScriptKey);

/// <summary>GET /places/nearby 응답</summary>
/// <param name="Type">요청한 종류: hospital(병·의원) / pharmacy(약국) / emergency(응급실)</param>
/// <param name="CheckedAt">"영업 중"을 계산한 시각(한국 시간)</param>
/// <param name="Source">자료 출처 표시(공공누리 출처 표시 조건)</param>
public record PlacesResponse(string Type, DateTimeOffset CheckedAt, string Source, IReadOnlyList<PlaceDto> Items);

/// <summary>병원·약국·응급실 하나</summary>
/// <param name="Id">공공데이터 기관 ID(hpid)</param>
/// <param name="Kind">세부 종류(예: 의원, 병원, 종합병원, 한의원, 치과의원, 약국, 응급실). 지도 마커·목록 표시용</param>
/// <param name="Phone">대표 전화(없으면 null)</param>
/// <param name="EmergencyPhone">응급실 전화(응급실만, 없으면 null)</param>
/// <param name="DistanceKm">요청 위치에서 직선거리(km, 소수 2자리)</param>
/// <param name="OpenStatus">OPEN(영업 중) / CLOSED(영업 종료) / ALWAYS(24시간) / UNKNOWN(영업시간 정보 없음)</param>
/// <param name="TodayHours">오늘 영업시간 "09:00~18:00"(정보가 없으면 null)</param>
public record PlaceDto(
    string Id,
    string Name,
    string Kind,
    string? Address,
    string? Phone,
    string? EmergencyPhone,
    double Latitude,
    double Longitude,
    double DistanceKm,
    string OpenStatus,
    string? TodayHours);
