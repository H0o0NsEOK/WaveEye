using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Auth;
using WaveEye.Api.Models.Dtos;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 로그인한 사용자 확인용 API. 토큰 검증이 잘 되는지 확인할 때 쓴다.
/// [AllowAnonymous]가 없으므로 기본 정책(로그인 필수)이 적용된다 → 토큰이 없으면 401.
/// </summary>
[ApiController]
[Route("me")]
public class MeController : ControllerBase
{
    // GET /me
    [HttpGet]
    [ProducesResponseType<MeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<MeResponse> Get()
    {
        return Ok(new MeResponse(User.GetUserId(), User.GetEmail()));
    }
}
