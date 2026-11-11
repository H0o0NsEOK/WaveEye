using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Controllers;

/// <summary>서버와 DB가 정상인지 확인하는 API. 로그인 없이 호출할 수 있다.</summary>
[ApiController]
[Route("health")]
[AllowAnonymous] // 기본 정책이 "로그인 필수"이므로 명시적으로 열어 둔다.
[DisableRateLimiting] // 감시 서비스(UptimeRobot)가 주기적으로 부르므로 요청 횟수 제한에서 뺀다.
public class HealthController(HealthRepository healthRepository, ILogger<HealthController> logger)
    : ControllerBase
{
    // GET /health, HEAD /health
    // HEAD는 본문 없이 상태 코드만 받는 요청이다. UptimeRobot 같은 감시 서비스가 HEAD로 확인하므로 함께 연다.
    // (HEAD를 열지 않으면 맞는 엔드포인트가 없어 기본 정책 "로그인 필수"에 걸려 401이 나간다)
    // 본문은 ASP.NET Core가 HEAD 응답에서 자동으로 빼므로 코드는 GET과 같다.
    [HttpGet]
    [HttpHead]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HealthResponse>> Get(CancellationToken cancellationToken)
    {
        try
        {
            await healthRepository.CheckDatabaseAsync(cancellationToken);
            return Ok(new HealthResponse("Healthy", "Connected"));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // 자세한 원인은 서버 로그에만 남긴다. 응답에 넣으면 접속 정보가 노출될 수 있다.
            logger.LogError(ex, "DB 연결 확인 실패");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new HealthResponse("Unhealthy", "Unavailable"));
        }
    }
}
