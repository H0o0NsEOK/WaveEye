using System.Globalization;
using System.Xml.Linq;

namespace WaveEye.Api.Services;

/// <summary>
/// 주변 병원·약국·응급실 찾기의 순수 계산(DB·네트워크 없음 → 테스트하기 쉽다).
///   - 공공데이터(국립중앙의료원) 응답 XML → 항목 목록
///   - 오늘 영업시간("0900", "1800") → 지금 영업 중인지
///   - 두 좌표 사이 직선거리(km)
/// </summary>
public static class PlaceRules
{
    public const string Hospital = "hospital";
    public const string Pharmacy = "pharmacy";
    public const string Emergency = "emergency";
    public static readonly IReadOnlyList<string> Types = [Hospital, Pharmacy, Emergency];

    public const string Open = "OPEN";
    public const string Closed = "CLOSED";
    public const string Always = "ALWAYS";
    public const string Unknown = "UNKNOWN";

    /// <summary>
    /// 국립중앙의료원 API의 "위치 기준 목록" 기능 이름. 종류마다 서비스가 다르다.
    /// (요청: WGS84_LON=경도, WGS84_LAT=위도, pageNo, numOfRows / 응답: 가까운 순)
    /// </summary>
    public static string OperationPath(string type) => type switch
    {
        Hospital => "HsptlAsembySearchService/getHsptlMdcncLcinfoInqire",
        Pharmacy => "ErmctInsttInfoInqireService/getParmacyLcinfoInqire",
        Emergency => "ErmctInfoInqireService/getEgytLcinfoInqire",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>한국 안의 좌표인지(대략 제주 남쪽 ~ 강원 북쪽, 서해 ~ 독도). 잘못된 값·다른 나라 좌표를 미리 막는다.</summary>
    public static bool IsInKorea(double lat, double lng) =>
        double.IsFinite(lat) && double.IsFinite(lng) && lat is >= 32.5 and <= 39.5 && lng is >= 124 and <= 132;

    /// <summary>공공데이터 응답 한 줄(항목 이름 → 값). 이름은 API 문서의 영문 항목명 그대로다.</summary>
    public sealed record RawItem(IReadOnlyDictionary<string, string> Fields)
    {
        /// <summary>여러 후보 이름 중 처음 값이 있는 것(서비스마다 같은 뜻의 항목 이름이 조금씩 다를 수 있다)</summary>
        public string? Get(params string[] names)
        {
            foreach (var name in names)
            {
                if (Fields.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v)) return v.Trim();
            }
            return null;
        }
    }

    /// <summary>
    /// 응답 XML에서 결과 코드와 항목들을 꺼낸다. 결과 코드가 "00"이 아니면(키 오류·한도 초과 등) 코드와 메시지를 돌려준다.
    /// 공공데이터포털은 키가 틀리면 표준 응답 대신 &lt;OpenAPI_ServiceResponse&gt;(returnReasonCode)를 주기도 해서 둘 다 본다.
    /// </summary>
    public static (IReadOnlyList<RawItem> Items, string? ErrorCode, string? ErrorMessage) ParseResponse(string xml)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException) { return ([], "NOT_XML", Snippet(xml)); }

        string? Find(string name) => doc.Descendants(name).FirstOrDefault()?.Value?.Trim();

        var resultCode = Find("resultCode");
        if (resultCode is not null && resultCode != "00")
        {
            return ([], resultCode, Find("resultMsg"));
        }
        var reasonCode = Find("returnReasonCode");
        if (resultCode is null && reasonCode is not null && reasonCode != "00")
        {
            return ([], reasonCode, Find("returnAuthMsg") ?? Find("errMsg"));
        }

        var items = doc.Descendants("item")
            .Select(item => new RawItem(item.Elements()
                .GroupBy(e => e.Name.LocalName)
                .ToDictionary(g => g.Key, g => g.First().Value)))
            .ToList();
        return (items, null, null);
    }

    static string Snippet(string text) => text.Length <= 120 ? text : text[..120];

    /// <summary>"0900" → 540(분). "2400"은 하루 끝(1440). 형식이 틀리면 null.</summary>
    public static int? ParseHhmm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        if (digits.Length is 3) digits = "0" + digits;   // "900" → "0900"
        if (digits.Length != 4) return null;
        int h = int.Parse(digits[..2], CultureInfo.InvariantCulture), m = int.Parse(digits[2..], CultureInfo.InvariantCulture);
        if (m >= 60 || h > 24 || (h == 24 && m != 0)) return null;
        return h * 60 + m;
    }

    /// <summary>
    /// 오늘 영업시간으로 지금 영업 중인지 판단한다(시각은 한국 시간 기준 하루 중 분).
    ///   - 시작·끝이 없거나 형식이 틀림 → UNKNOWN(영업시간 정보 없음)
    ///   - 0000~2400 → ALWAYS(24시간)
    ///   - 시작 = 끝 → UNKNOWN(자료 오류로 보고 "영업 중"이라고 단정하지 않는다)
    ///   - 끝이 시작보다 이르면 자정을 넘기는 영업으로 본다. 단 끝이 06시 이후면(예: 1830~1330) 시작·끝이 뒤바뀐 자료로 보고 UNKNOWN
    /// </summary>
    public static string OpenStatus(string? start, string? end, int nowMinutes)
    {
        var s = ParseHhmm(start);
        var e = ParseHhmm(end);
        if (s is null || e is null) return Unknown;
        if (s == 0 && e == 1440) return Always;
        if (s == e) return Unknown;
        if (s < e) return nowMinutes >= s && nowMinutes < e ? Open : Closed;
        if (e > 6 * 60) return Unknown;
        return nowMinutes >= s || nowMinutes < e ? Open : Closed;
    }

    /// <summary>"0900","1800" → "09:00~18:00". 정보가 없으면 null.</summary>
    public static string? HoursText(string? start, string? end)
    {
        var s = ParseHhmm(start);
        var e = ParseHhmm(end);
        if (s is null || e is null) return null;
        return $"{s / 60:00}:{s % 60:00}~{e / 60:00}:{e % 60:00}";
    }

    /// <summary>두 좌표 사이 직선거리(km, 하버사인 공식)</summary>
    public static double DistanceKm(double lat1, double lng1, double lat2, double lng2)
    {
        const double R = 6371.0;
        double ToRad(double d) => d * Math.PI / 180;
        double dLat = ToRad(lat2 - lat1), dLng = ToRad(lng2 - lng1);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>
    /// 공공데이터 항목 → 앱에 보낼 장소. 좌표·이름이 없는 항목은 null(지도에 찍을 수 없으므로 뺀다).
    /// 응급실은 응급의료기관이므로 영업시간 대신 24시간(ALWAYS)으로 보여 준다.
    /// </summary>
    public static Models.Dtos.PlaceDto? ToPlace(RawItem item, string type, double fromLat, double fromLng, int nowMinutes)
    {
        var name = item.Get("dutyName");
        var lat = ParseDouble(item.Get("latitude", "wgs84Lat"));
        var lng = ParseDouble(item.Get("longitude", "wgs84Lon"));
        if (name is null || lat is null || lng is null) return null;

        var start = item.Get("startTime");
        var end = item.Get("endTime");
        var kind = type switch
        {
            Pharmacy => "약국",
            Emergency => item.Get("dutyEmclsName") ?? "응급실",
            _ => item.Get("dutyDivName", "dutyDivNam") ?? "병·의원",
        };
        return new Models.Dtos.PlaceDto(
            Id: item.Get("hpid") ?? $"{name}:{lat:0.00000}:{lng:0.00000}",
            Name: name,
            Kind: kind,
            Address: item.Get("dutyAddr"),
            Phone: item.Get("dutyTel1"),
            EmergencyPhone: type == Emergency ? item.Get("dutyTel3") : null,
            Latitude: lat.Value,
            Longitude: lng.Value,
            DistanceKm: Math.Round(DistanceKm(fromLat, fromLng, lat.Value, lng.Value), 2),
            OpenStatus: type == Emergency ? Always : OpenStatus(start, end, nowMinutes),
            TodayHours: type == Emergency ? "24시간" : HoursText(start, end));
    }

    static double? ParseDouble(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}
