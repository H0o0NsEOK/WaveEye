using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Auth;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 로그인한 사용자 확인용 API. 토큰 검증이 잘 되는지 확인할 때 쓴다.
/// [AllowAnonymous]가 없으므로 기본 정책(로그인 필수)이 적용된다 → 토큰이 없으면 401.
/// </summary>
[ApiController]
[Route("me")]
public class MeController(AccountService accountService) : ControllerBase
{
    // GET /me
    [HttpGet]
    [ProducesResponseType<MeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public ActionResult<MeResponse> Get()
    {
        return Ok(new MeResponse(User.GetUserId(), User.GetEmail()));
    }

    // DELETE /me → 회원 탈퇴. 204면 완료(영상·동의·측정·결과 모두 삭제).
    // 앱은 확인 화면을 거친 뒤 호출하고, 성공하면 로그아웃 처리한다(가지고 있던 토큰은 더 이상 쓸 수 없음).
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        await accountService.DeleteAccountAsync(User.GetUserId(), ct);
        return NoContent();
    }
}
