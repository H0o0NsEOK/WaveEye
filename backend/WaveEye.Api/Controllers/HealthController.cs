using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Controllers;

/// <summary>서버와 DB가 정상인지 확인하는 API. 로그인 없이 호출할 수 있다.</summary>
[ApiController]
[Route("health")]
[AllowAnonymous] // 기본 정책이 "로그인 필수"이므로 명시적으로 열어 둔다.
public class HealthController(HealthRepository healthRepository, ILogger<HealthController> logger)
    : ControllerBase
{
    // GET /health
    [HttpGet]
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
