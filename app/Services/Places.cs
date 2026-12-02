namespace WaveEye.Services;

// ─────────────────────────────────────────────────────────────────────────────
// 주변 병원·약국·응급실 찾기('지도' 탭). 백엔드 GET /places/config, POST /places/nearby의 응답 모양
// (백엔드 Models/Dtos/PlacesDtos.cs와 같음, 백엔드 테스트 PlacesTests가 이름을 확인한다).
// 공공데이터 인증키는 서버에만 있고, 앱은 위치(위도·경도)만 보내 가까운 목록을 받는다(서버는 위치를 저장하지 않는다).
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>GET /places/config: 카카오 지도 JavaScript 키(카카오 콘솔에 등록한 도메인에서만 동작)</summary>
public sealed record PlacesConfig(string KakaoJavaScriptKey);

/// <summary>POST /places/nearby 응답(가까운 순 최대 20곳)</summary>
public sealed record PlacesResult(string Type, DateTimeOffset CheckedAt, string Source, IReadOnlyList<PlaceItem> Items);

/// <summary>병원·약국·응급실 하나</summary>
/// <param name="OpenStatus">OPEN(영업 중) / CLOSED(영업 종료) / ALWAYS(24시간) / UNKNOWN(영업시간 정보 없음)</param>
/// <param name="EmergencyPhone">응급실 전용 전화. 공공데이터 위치 검색 응답에는 없어 지금은 서버가 보내지 않는다(항상 null → 대표 전화로 건다)</param>
public sealed record PlaceItem(
    string Id, string Name, string Kind, string? Address, string? Phone, string? EmergencyPhone,
    double Latitude, double Longitude, double DistanceKm, string OpenStatus, string? TodayHours)
{
    public bool IsOpenNow => OpenStatus is "OPEN" or "ALWAYS";

    /// <summary>전화 버튼에 쓸 번호: 응급실은 응급실 전화 우선</summary>
    public string? CallNumber => EmergencyPhone ?? Phone;

    public string DistanceText => DistanceKm < 1 ? $"{DistanceKm * 1000:0}m" : $"{DistanceKm:0.0}km";
}

/// <summary>지도 탭의 세 종류(서버 type 값과 화면 이름)</summary>
public static class PlaceTypes
{
    public const string Hospital = "hospital", Pharmacy = "pharmacy", Emergency = "emergency";
    public static readonly string[] All = { Hospital, Pharmacy, Emergency };
    public static readonly string[] Labels = { "병원", "약국", "응급실" };

    // 병원 목록에서 뺄 곳(2026-12-02): 심박·호흡 측정 앱과 관계가 적은 진료 분야.
    // 공공 API의 기관 종류(dutyDivName: 치과의원·한의원·요양병원 등)와 기관 이름(OO피부과의원 등)을 함께 본다.
    // 내과·가정의학과·흉부외과, 진료과가 이름에 없는 일반 의원·병원·종합병원·보건소는 남긴다.
    static readonly string[] ExcludedKinds = { "치과", "한의원", "한방", "요양", "정신", "조산" };
    static readonly string[] ExcludedNames =
    {
        "치과", "한의원", "한방", "한의", "피부과", "성형외과", "안과", "산부인과", "여성의원", "비뇨", "정형외과", "신경외과",
        "마취통증", "통증의학", "재활의학", "정신건강", "소아청소년과", "소아과", "요양", "탈모", "모발", "에스테틱",
    };

    /// <summary>병원 목록에 보여 줄 곳인지(치과·한의원·피부과 등은 false)</summary>
    public static bool IsRelevant(PlaceItem p)
    {
        var kind = p.Kind ?? "";
        var name = p.Name ?? "";
        return !ExcludedKinds.Any(kind.Contains) && !ExcludedNames.Any(name.Contains);
    }

    /// <summary>지도 마커 색(종류별). 병원은 앱 주 색상, 약국은 초록, 응급실은 빨강</summary>
    public static string MarkerColor(string type) => type switch
    {
        Pharmacy => "#0A8F6A",
        Emergency => "#C62828",
        _ => "#1565D0",
    };
}
