using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;

namespace WaveEye.Api.Services;

/// <summary>
/// 주변 병원·약국·응급실 찾기 업무 규칙.
///   입력 검사(종류, 한국 좌표) → 같은 위치 결과는 잠시 저장해 다시 씀(공공데이터 하루 한도 절약)
///   → 가까운 순·거리 제한 → "영업 중"은 매번 지금 한국 시각으로 계산
/// 사용자 위치는 계산에만 쓰고 DB·로그에 남기지 않는다.
/// </summary>
public class PlaceService(PublicMedicalClient client, IMemoryCache cache, IOptions<PlacesOptions> options, ILogger<PlaceService> logger)
{
    public const string SourceText = "국립중앙의료원 공공데이터(공공데이터포털)";
    private static readonly TimeZoneInfo Kst = TimeZoneInfo.FindSystemTimeZoneById(MeasurementService.DefaultTimeZone);
    private readonly PlacesOptions _options = options.Value;

    public PlacesConfigResponse GetConfig()
    {
        EnsureConfigured();
        return new PlacesConfigResponse(_options.KakaoJavaScriptKey);
    }

    public async Task<PlacesResponse> NearbyAsync(string? type, double? lat, double? lng, CancellationToken ct)
    {
        var kind = (type ?? "").Trim().ToLowerInvariant();
        if (!PlaceRules.Types.Contains(kind))
            throw ApiException.BadRequest("INVALID_PLACE_TYPE", "type은 hospital, pharmacy, emergency 중 하나여야 합니다.");
        if (lat is null || lng is null || !PlaceRules.IsInKorea(lat.Value, lng.Value))
            throw ApiException.BadRequest("INVALID_LOCATION", "lat·lng(위도·경도)가 없거나 국내 좌표가 아닙니다.");
        EnsureConfigured();

        // 약 100m 단위로 묶어 저장(소수 셋째 자리). 거리·영업 여부는 아래에서 실제 위치·지금 시각으로 다시 계산한다.
        var key = $"places:{kind}:{Math.Round(lat.Value, 3):0.000}:{Math.Round(lng.Value, 3):0.000}";
        if (!cache.TryGetValue(key, out IReadOnlyList<PlaceRules.RawItem>? raw) || raw is null)
        {
            try
            {
                raw = await client.NearbyAsync(kind, lat.Value, lng.Value, Math.Clamp(_options.MaxResults * 2, 10, 100), ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("주변 {Type} 목록을 받지 못함: {Message}", kind, ex.Message);
                throw ApiException.ServiceUnavailable("PLACES_UNAVAILABLE", "병원·약국 정보를 잠시 불러올 수 없습니다. 잠시 후 다시 시도해 주세요.");
            }
            cache.Set(key, raw, TimeSpan.FromSeconds(Math.Max(0, _options.CacheSeconds)));
        }

        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Kst);
        int nowMinutes = now.Hour * 60 + now.Minute;
        var items = raw
            .Select(r => PlaceRules.ToPlace(r, kind, lat.Value, lng.Value, nowMinutes))
            .OfType<PlaceDto>()
            .Where(p => p.DistanceKm <= _options.MaxDistanceKm)
            .GroupBy(p => p.Id).Select(g => g.First())
            .OrderBy(p => p.DistanceKm)
            .Take(_options.MaxResults)
            .ToList();
        return new PlacesResponse(kind, now, SourceText, items);
    }

    private void EnsureConfigured()
    {
        if (!_options.IsConfigured)
            throw ApiException.ServiceUnavailable("PLACES_NOT_CONFIGURED", "주변 병원 찾기 설정(Places 키)이 서버에 없습니다.");
    }
}
