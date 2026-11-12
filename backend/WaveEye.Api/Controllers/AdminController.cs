using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Auth;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 운영 현황(개발팀 전용). 화면은 wwwroot/admin/ 의 정적 파일이고, 이 컨트롤러는 그 화면이 부르는 API다.
/// 화면 주소: /admin/  (로그인 화면 자체는 누구나 열 수 있지만, 숫자는 관리자 토큰이 있어야 나온다)
/// </summary>
[ApiController]
[Route("admin")]
public class AdminController(AdminService adminService) : ControllerBase
{
    // GET /admin/config → 화면이 Supabase 로그인에 쓰는 공개 정보(주소, 공개용 키).
    // 로그인 전에 필요하므로 [AllowAnonymous]. 둘 다 앱에도 들어 있는 공개 값이다.
    [HttpGet("config")]
    [AllowAnonymous]
    [ProducesResponseType<AdminConfigResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public ActionResult<AdminConfigResponse> Config()
    {
        return Ok(adminService.GetLoginConfig());
    }

    // GET /admin/overview?days=1 → 최근 days일(오늘 포함, 한국 시간)의 운영 현황 숫자.
    // 토큰 없음 401 / 관리자 아님 403 ADMIN_ONLY / days가 1~31 밖이면 400 INVALID_DAYS
    [HttpGet("overview")]
    [ProducesResponseType<OpsOverviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<OpsOverviewResponse>> Overview([FromQuery] int days = 1, CancellationToken ct = default)
    {
        // 숫자는 계속 바뀌므로 브라우저·중간 서버가 저장해 두지 않게 한다
        Response.Headers.CacheControl = "no-store";
        return Ok(await adminService.GetOverviewAsync(User.GetUserId(), days, ct));
    }
}
