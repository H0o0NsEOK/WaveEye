using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;

namespace WaveEye.Api.Services;

/// <summary>
/// 주변 병원·약국·응급실 찾기(앱 지도 탭: GET /places/config, POST /places/nearby).
///   ① 종류·좌표 검사 → ② 좌표를 약 100m 단위(소수점 3자리)로 반올림 → ③ 같은 동네·종류 결과가 메모리에 있으면 그대로(5분)
///   → ④ 없으면 공공 API 호출 → ⑤ 요청 위치에서 거리 다시 계산·정렬, 지금(한국 시간) 영업 중인지 계산.
///
/// 위치 보호: 위치는 DB와 로그에 남기지 않는다. 공공 API와 캐시 키에는 반올림한 좌표만 쓰고,
/// 정확한 좌표는 이 요청 처리 중 거리 계산에만 쓰고 버린다.
///
/// 2026-11-19 가을의 지도 탭 서버 구현(GET /places/nearby)과 합침: 응답 모양(items·distanceKm·todayHours 문자열),
/// /places/config(카카오 지도 키), 키 없음 = PLACES_NOT_CONFIGURED는 가을 쪽을, 위치를 본문으로 받기·로그 끄기·
/// 정확한 위치로 거리 계산·자정 넘김 처리는 이쪽을 따른다. 거리 제한(5km)은 두지 않는다(응급실은 더 멀 수 있음).
/// </summary>
public class PlacesService(
    MedicalPlacesClient client,
    IMemoryCache cache,
    IOptions<PublicDataOptions> options,
    IOptions<KakaoOptions> kakaoOptions,
    TimeProvider time,
    ILogger<PlacesService> logger)
{
    public const string Source = "국립중앙의료원 (공공데이터포털)";

    private static readonly TimeZoneInfo Korea = TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul");
    private readonly PublicDataOptions _options = options.Value;

    /// <summary>앱 지도 탭이 카카오 지도를 그릴 JavaScript 키. 설정이 없으면 503 PLACES_NOT_CONFIGURED</summary>
    public PlacesConfigResponse GetConfig()
    {
        string key = kakaoOptions.Value.JavaScriptKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            logger.LogWarning("Kakao:JavaScriptKey가 비어 있어 지도 탭이 지도를 그릴 수 없습니다.");
            throw NotConfigured();
        }
        return new PlacesConfigResponse(key.Trim());
    }

    public async Task<NearbyPlacesResponse> FindNearbyAsync(NearbyPlacesRequest request, CancellationToken ct)
    {
        var type = ParseType(request.Type);
        var (lat, lon) = ValidateLocation(request.Latitude, request.Longitude);

        if (!client.IsConfigured)
        {
            logger.LogWarning("PublicData:ServiceKey가 비어 있어 주변 병원·약국 찾기를 할 수 없습니다.");
            throw NotConfigured();
        }

        double roundLat = Math.Round(lat, 3), roundLon = Math.Round(lon, 3);
        string cacheKey = $"places:{type}:{roundLat:F3}:{roundLon:F3}";
        IReadOnlyList<RawPlace> raw;
        try
        {
            // 실패(예외)는 캐시에 남지 않는다 → 다음 요청이 다시 시도한다
            raw = (await cache.GetOrCreateAsync(cacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(Math.Max(1, _options.CacheMinutes));
                return client.FindNearbyAsync(type, roundLat, roundLon, _options.MaxResults, ct);
            }))!;
        }
        catch (PublicDataException ex)
        {
            logger.LogWarning("공공 의료기관 API 오류({Type}): {ReasonCode}", type, ex.ReasonCode);
            throw Unavailable();
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // 메시지에 주소(인증키·좌표)가 없는 예외 종류만 남긴다
            logger.LogWarning("공공 의료기관 API 호출 실패({Type}): {Error}", type, ex.GetType().Name);
            throw Unavailable();
        }

        var nowKorea = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Korea);
        int nowMinutes = nowKorea.Hour * 60 + nowKorea.Minute;
        var places = raw
            .Where(p => p.Latitude is not null && p.Longitude is not null)   // 좌표가 없으면 지도 마커·길찾기를 할 수 없다
            .Select(p => ToResponse(type, p, lat, lon, nowMinutes))
            .Where(p => !request.OpenNow || p.OpenStatus is "OPEN" or "ALWAYS")
            .OrderBy(p => p.DistanceKm)
            .ToList();

        return new NearbyPlacesResponse(ToCode(type), nowKorea, Source, places);
    }

    internal static PlaceType ParseType(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "PHARMACY" => PlaceType.Pharmacy,
        "HOSPITAL" => PlaceType.Hospital,
        "EMERGENCY" => PlaceType.Emergency,
        _ => throw ApiException.BadRequest("INVALID_PLACE_TYPE", "type은 hospital, pharmacy, emergency 중 하나여야 합니다."),
    };

    internal static string ToCode(PlaceType type) => type switch
    {
        PlaceType.Pharmacy => "pharmacy",
        PlaceType.Hospital => "hospital",
        _ => "emergency",
    };

    /// <summary>한국 범위(위도 33~39, 경도 124~132)의 좌표만 받는다. 공공 API가 국내 기관만 다루기 때문</summary>
    internal static (double Lat, double Lon) ValidateLocation(double? latitude, double? longitude)
    {
        if (latitude is not { } lat || longitude is not { } lon
            || !double.IsFinite(lat) || !double.IsFinite(lon)
            || lat < 33 || lat > 39 || lon < 124 || lon > 132)
        {
            throw ApiException.BadRequest("INVALID_LOCATION", "latitude는 33~39, longitude는 124~132 사이의 한국 좌표여야 합니다.");
        }
        return (lat, lon);
    }

    /// <summary>좌표가 있는 곳만 넘어온다(위에서 걸렀음)</summary>
    private static PlaceResponse ToResponse(PlaceType type, RawPlace p, double lat, double lon, int nowMinutes)
    {
        double plat = p.Latitude!.Value, plon = p.Longitude!.Value;
        double distanceKm = Math.Round(DistanceMeters(lat, lon, plat, plon) / 1000, 2);

        string? hours = null;
        string status;
        if (type == PlaceType.Emergency)
        {
            // 응급의료기관 응답의 시간(예: 08:30~17:00)은 외래 진료 시간이라 응급실에는 보여 주지 않는다
            status = "ALWAYS";
        }
        else
        {
            var start = ParseHhmm(p.StartTime);
            var end = ParseHhmm(p.EndTime);
            if (start is { } s && end is { } e)
            {
                hours = $"{FormatMinutes(s)}~{FormatMinutes(e)}";
            }
            status = OpenStatus(start, end, nowMinutes);
        }
        return new PlaceResponse(p.Id, p.Name, p.Kind, p.Address, p.Phone, plat, plon, distanceKm, status, hours);
    }

    /// <summary>
    /// 지금 영업 중인지. start·end는 0시부터 분(예: 09:00 = 540). end가 24시를 넘거나(예: 2600 = 다음 날 02:00)
    /// start보다 작으면(예: 18:00~02:00) 자정을 넘기는 영업으로 본다. 시간 정보가 없거나 시작=끝이면 UNKNOWN
    /// </summary>
    internal static string OpenStatus(int? start, int? end, int nowMinutes)
    {
        if (start is not { } s || end is not { } e || s == e) return "UNKNOWN";
        bool open;
        if (e > s && e <= 1440) open = s <= nowMinutes && nowMinutes < e;
        else if (e > 1440) open = nowMinutes >= s || nowMinutes < e - 1440;
        else open = nowMinutes >= s || nowMinutes < e;   // e < s: 자정을 넘김
        return open ? "OPEN" : "CLOSED";
    }

    /// <summary>"0930" → 570분. 4자리 숫자가 아니거나 분이 60 이상이면 null</summary>
    internal static int? ParseHhmm(string? value)
    {
        if (value is not { Length: 4 } || !value.All(char.IsAsciiDigit)) return null;
        int h = (value[0] - '0') * 10 + (value[1] - '0');
        int m = (value[2] - '0') * 10 + (value[3] - '0');
        if (m >= 60 || h > 47) return null;
        return h * 60 + m;
    }

    /// <summary>570 → "09:30". 정확히 24시는 "24:00", 24시를 넘으면 다음 날 시각(26:00 → "02:00")</summary>
    internal static string FormatMinutes(int minutes)
    {
        int m = minutes == 1440 ? 1440 : minutes % 1440;
        return $"{m / 60:00}:{m % 60:00}";
    }

    /// <summary>두 좌표 사이 직선거리(m, 하버사인 공식)</summary>
    internal static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371000;
        double dLat = (lat2 - lat1) * Math.PI / 180, dLon = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                 + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Sqrt(a));
    }

    private static ApiException NotConfigured() =>
        ApiException.ServiceUnavailable("PLACES_NOT_CONFIGURED", "주변 병원·약국 찾기가 아직 준비되지 않았습니다(서버 설정 필요).");

    private static ApiException Unavailable() =>
        ApiException.ServiceUnavailable("PLACES_UNAVAILABLE", "지금은 주변 병원·약국 정보를 불러올 수 없습니다. 잠시 후 다시 시도해 주세요.");
}
