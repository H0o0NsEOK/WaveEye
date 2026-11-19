using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 주변 병원·약국·응급실 찾기(앱 '지도' 탭). 로그인한 사용자만 쓸 수 있다(기본 정책).
/// 공공데이터 인증키는 서버에만 있고, 앱은 이 API만 부른다.
/// </summary>
[ApiController]
[Route("places")]
public class PlacesController(PlaceService placeService) : ControllerBase
{
    // GET /places/config → 앱 지도 화면이 카카오 지도를 그릴 JavaScript 키. 설정이 없으면 503 PLACES_NOT_CONFIGURED
    [HttpGet("config")]
    [ProducesResponseType<PlacesConfigResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult<PlacesConfigResponse> Config() => Ok(placeService.GetConfig());

    // GET /places/nearby?type=hospital&lat=37.5665&lng=126.9780 → 가까운 순 목록(최대 30곳, 5km 안)
    // type: hospital(병·의원) / pharmacy(약국) / emergency(응급실)
    // 400 INVALID_PLACE_TYPE·INVALID_LOCATION / 503 PLACES_NOT_CONFIGURED·PLACES_UNAVAILABLE
    [HttpGet("nearby")]
    [ProducesResponseType<PlacesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<PlacesResponse>> Nearby(
        [FromQuery] string? type, [FromQuery] double? lat, [FromQuery] double? lng, CancellationToken ct)
    {
        // 위치마다 다른 결과이고 사용자 위치가 담긴 요청이므로 중간 서버가 저장하지 않게 한다
        Response.Headers.CacheControl = "no-store";
        return Ok(await placeService.NearbyAsync(type, lat, lng, ct));
    }
}
