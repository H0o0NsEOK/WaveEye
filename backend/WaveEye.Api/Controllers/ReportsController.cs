using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Auth;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 리포트 화면의 AI 해설. 로그인 필수(기본 정책). 본인 측정만 쓴다(사용자 ID는 토큰에서).
/// GET이 아니라 POST인 이유: 처음 부르면 Claude를 호출하고(비용) 해설을 저장한다(서버 상태가 바뀜).
/// </summary>
[ApiController]
[Route("reports")]
public class ReportsController(AiReportService aiReportService) : ControllerBase
{
    // POST /reports/ai-summary { from, to } 또는 { dates: [...] } → 200 { summary, source, cached, generatedAt, measurementCount }
    // 400 INVALID_PERIOD·INVALID_TIME_ZONE / 403 AI_CONSENT_REQUIRED / 429 AI_SUMMARY_LIMIT / 503 AI_SUMMARY_UNAVAILABLE
    [HttpPost("ai-summary")]
    [ProducesResponseType<AiSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AiSummaryResponse>> AiSummary(AiSummaryRequest request, CancellationToken ct)
        => Ok(await aiReportService.GetSummaryAsync(User.GetUserId(), request.From, request.To, request.Dates, request.TimeZone, ct, request.WholeMonth == true));
}
