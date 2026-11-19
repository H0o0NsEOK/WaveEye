using System.Globalization;
using Microsoft.Extensions.Options;
using WaveEye.Api.Options;
using WaveEye.Api.Services;

namespace WaveEye.Api.Clients;

/// <summary>
/// 공공데이터포털(data.go.kr) 국립중앙의료원 API 호출: 위치 기준 가까운 병·의원 / 약국 / 응급의료기관 목록.
/// 인증키(Places:PublicDataServiceKey)는 이 서버만 알고, 주소에 붙여 보내므로 주소 전체를 로그에 남기지 않는다.
/// </summary>
public class PublicMedicalClient(HttpClient httpClient, IOptions<PlacesOptions> options, ILogger<PublicMedicalClient> logger)
{
    private readonly PlacesOptions _options = options.Value;

    /// <summary>
    /// 가까운 순 목록(XML) 한 페이지를 받아 항목으로 바꾼다.
    /// 공공데이터 쪽 오류(키 미등록·한도 초과 등)는 HttpRequestException으로 던지고, 서비스가 503으로 바꾼다.
    /// </summary>
    public async Task<IReadOnlyList<PlaceRules.RawItem>> NearbyAsync(string type, double lat, double lng, int rows, CancellationToken ct)
    {
        // 인증키는 "Decoding"(원래 글자) 키를 받아 여기서 한 번만 주소용으로 바꾼다(이미 바뀐 Encoding 키를 넣으면 두 번 바뀌어 SERVICE_KEY_IS_NOT_REGISTERED 오류).
        var url = $"{_options.BaseUrl.TrimEnd('/')}/{PlaceRules.OperationPath(type)}" +
                  $"?serviceKey={Uri.EscapeDataString(_options.PublicDataServiceKey)}" +
                  $"&WGS84_LON={lng.ToString("0.######", CultureInfo.InvariantCulture)}" +
                  $"&WGS84_LAT={lat.ToString("0.######", CultureInfo.InvariantCulture)}" +
                  $"&pageNo=1&numOfRows={rows}";

        using var response = await httpClient.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("공공데이터 {Type} 호출 실패: HTTP {Status}", type, (int)response.StatusCode);
            throw new HttpRequestException($"공공데이터 응답 {(int)response.StatusCode}");
        }

        var (items, errorCode, errorMessage) = PlaceRules.ParseResponse(body);
        if (errorCode is not null)
        {
            // 예: 30 SERVICE_KEY_IS_NOT_REGISTERED(키 오류·아직 승인 전), 22 LIMITED_NUMBER_OF_SERVICE_REQUESTS_EXCEEDS(하루 한도 초과)
            logger.LogWarning("공공데이터 {Type} 오류 코드 {Code}: {Message}", type, errorCode, errorMessage);
            throw new HttpRequestException($"공공데이터 오류 {errorCode}");
        }
        if (items.Count == 0)
        {
            logger.LogInformation("공공데이터 {Type} 결과 0건", type);
        }
        return items;
    }
}
