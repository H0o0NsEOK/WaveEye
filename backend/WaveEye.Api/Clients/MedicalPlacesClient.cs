using System.Globalization;
using System.Xml.Linq;
using Microsoft.Extensions.Options;
using WaveEye.Api.Options;

namespace WaveEye.Api.Clients;

/// <summary>찾을 곳의 종류</summary>
public enum PlaceType
{
    Pharmacy,
    Hospital,
    Emergency,
}

/// <summary>공공 API가 돌려준 한 곳(가공 전). 시각은 "0900"처럼 4자리 문자열 그대로</summary>
public record RawPlace(
    string Id, string Name, string Kind, string? Address, string? Phone,
    double? DistanceKm, double? Latitude, double? Longitude,
    string? StartTime, string? EndTime);

/// <summary>공공 API가 오류를 돌려줬을 때(예: 30 = 등록되지 않은 인증키, 22 = 하루 호출 한도 초과)</summary>
public class PublicDataException(string reasonCode, string message) : Exception(message)
{
    public string ReasonCode { get; } = reasonCode;
}

/// <summary>
/// 국립중앙의료원 위치 기반 조회 API(공공데이터포털) 호출.
///   약국: ErmctInsttInfoInqireService/getParmacyLcinfoInqire
///   병·의원: HsptlAsembySearchService/getHsptlMdcncLcinfoInqire
///   응급의료기관: ErmctInfoInqireService/getEgytLcinfoInqire
/// 좌표를 주면 가까운 순으로 돌려준다(거리 km, 오늘 운영 시간 startTime·endTime 포함). 응답은 XML.
///
/// 주의: 이 API는 인증키와 좌표를 주소 뒤(?serviceKey=…&amp;WGS84_LAT=…)에 붙여야 한다.
/// 그래서 Program.cs에서 이 HttpClient의 로그 기록을 끈다(RemoveAllLoggers). 그대로 두면 .NET이 호출 주소를 로그에 남겨
/// 인증키와 사용자 위치가 서버 로그에 남을 수 있다. 오류 메시지에도 주소를 넣지 않는다.
/// </summary>
public class MedicalPlacesClient(HttpClient httpClient, IOptions<PublicDataOptions> options)
{
    private readonly PublicDataOptions _options = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ServiceKey);

    public async Task<IReadOnlyList<RawPlace>> FindNearbyAsync(PlaceType type, double latitude, double longitude, int count, CancellationToken ct)
    {
        string url = $"{_options.BaseUrl.TrimEnd('/')}/{PathFor(type)}" +
                     $"?serviceKey={Uri.EscapeDataString(_options.ServiceKey)}" +
                     $"&WGS84_LON={longitude.ToString("0.000000", CultureInfo.InvariantCulture)}" +
                     $"&WGS84_LAT={latitude.ToString("0.000000", CultureInfo.InvariantCulture)}" +
                     $"&pageNo=1&numOfRows={count}";

        using var response = await httpClient.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new PublicDataException($"HTTP{(int)response.StatusCode}", $"공공 의료기관 API 응답 오류: HTTP {(int)response.StatusCode}");
        }
        return Parse(body);
    }

    internal static string PathFor(PlaceType type) => type switch
    {
        PlaceType.Pharmacy => "B552657/ErmctInsttInfoInqireService/getParmacyLcinfoInqire",
        PlaceType.Hospital => "B552657/HsptlAsembySearchService/getHsptlMdcncLcinfoInqire",
        PlaceType.Emergency => "B552657/ErmctInfoInqireService/getEgytLcinfoInqire",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// 응답 XML 읽기. 정상: &lt;response&gt;&lt;header&gt;&lt;resultCode&gt;00 … &lt;items&gt;&lt;item&gt;…
    /// 키·한도 오류: &lt;OpenAPI_ServiceResponse&gt;&lt;cmmMsgHeader&gt;&lt;returnReasonCode&gt;30 …
    /// </summary>
    internal static IReadOnlyList<RawPlace> Parse(string xml)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            throw new PublicDataException("INVALID_XML", "공공 의료기관 API 응답을 읽지 못했습니다.");
        }

        var root = doc.Root!;
        if (root.Name.LocalName == "OpenAPI_ServiceResponse")
        {
            var header = root.Element("cmmMsgHeader");
            string code = header?.Element("returnReasonCode")?.Value ?? "UNKNOWN";
            string message = header?.Element("returnAuthMsg")?.Value ?? header?.Element("errMsg")?.Value ?? "";
            throw new PublicDataException(code, $"공공 의료기관 API 오류: {code} {message}".Trim());
        }

        string resultCode = root.Element("header")?.Element("resultCode")?.Value ?? "";
        if (resultCode != "00")
        {
            string message = root.Element("header")?.Element("resultMsg")?.Value ?? "";
            throw new PublicDataException(resultCode == "" ? "UNKNOWN" : resultCode, $"공공 의료기관 API 오류: {resultCode} {message}".Trim());
        }

        var items = root.Element("body")?.Element("items")?.Elements("item") ?? [];
        var places = new List<RawPlace>();
        foreach (var item in items)
        {
            string? Text(string name) => item.Element(name)?.Value is { Length: > 0 } v ? v.Trim() : null;
            double? Number(string name) => double.TryParse(Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

            string? id = Text("hpid");
            string? name = Text("dutyName");
            if (id is null || name is null) continue;
            places.Add(new RawPlace(
                id, name, Text("dutyDivName") ?? "", Text("dutyAddr"), Text("dutyTel1"),
                Number("distance"), Number("latitude"), Number("longitude"),
                Text("startTime"), Text("endTime")));
        }
        return places;
    }
}
