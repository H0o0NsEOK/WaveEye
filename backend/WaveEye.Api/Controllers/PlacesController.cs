using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 주변 병원·약국·응급실 찾기(앱 지도 탭). 로그인 필수(기본 정책)라 사용자별 요청 횟수 제한(1분 120회)이 그대로 적용된다
/// → 공공 API 하루 호출 한도를 지키는 데도 도움이 된다. 공공데이터 인증키는 서버에만 있고, 앱은 이 API만 부른다.
/// </summary>
[ApiController]
[Route("places")]
public class PlacesController(PlacesService placesService) : ControllerBase
{
    // GET /places/config → 앱 지도 탭이 카카오 지도를 그릴 JavaScript 키. 설정이 없으면 503 PLACES_NOT_CONFIGURED
    [HttpGet("config")]
    [ProducesResponseType<PlacesConfigResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult<PlacesConfigResponse> Config() => Ok(placesService.GetConfig());

    // POST /places/nearby → 가까운 순 최대 20곳 (위치는 본문으로 받는다: 주소에 넣으면 요청 기록에 남을 수 있음)
    // 400 INVALID_PLACE_TYPE·INVALID_LOCATION / 503 PLACES_NOT_CONFIGURED·PLACES_UNAVAILABLE
    [HttpPost("nearby")]
    [ProducesResponseType<NearbyPlacesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<NearbyPlacesResponse>> Nearby(NearbyPlacesRequest request, CancellationToken ct)
    {
        // 사용자 위치가 담긴 요청의 결과라 중간 서버(프록시)가 저장하지 않게 한다
        Response.Headers.CacheControl = "no-store";
        return Ok(await placesService.FindNearbyAsync(request, ct));
    }
}
