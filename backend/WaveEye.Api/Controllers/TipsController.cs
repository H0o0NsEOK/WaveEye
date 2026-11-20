using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 오늘의 건강 상식(앱 홈 카드). 로그인 필수(기본 정책). DB·외부 API를 쓰지 않고 메모리의 목록에서 고르기만 한다.
/// </summary>
[ApiController]
[Route("tips")]
public class TipsController(HealthTipService tipService) : ControllerBase
{
    // GET /tips/today → 오늘(한국 날짜)의 상식 + OX 퀴즈 + 출처
    [HttpGet("today")]
    [ProducesResponseType<TodayTipResponse>(StatusCodes.Status200OK)]
    public ActionResult<TodayTipResponse> Today() => Ok(tipService.GetToday());
}
