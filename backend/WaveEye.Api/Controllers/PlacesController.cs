using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 주변 병원·약국·응급실 찾기. 로그인 필수(기본 정책)라 사용자별 요청 횟수 제한(1분 120회)이 그대로 적용된다
/// → 공공 API 하루 호출 한도를 지키는 데도 도움이 된다.
/// </summary>
[ApiController]
[Route("places")]
public class PlacesController(PlacesService placesService) : ControllerBase
{
    // POST /places/nearby → 가까운 순 최대 20곳 (위치는 본문으로 받는다: 주소에 넣으면 요청 기록에 남을 수 있음)
    [HttpPost("nearby")]
    [ProducesResponseType<NearbyPlacesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<NearbyPlacesResponse>> Nearby(NearbyPlacesRequest request, CancellationToken ct)
        => Ok(await placesService.FindNearbyAsync(request, ct));
}
