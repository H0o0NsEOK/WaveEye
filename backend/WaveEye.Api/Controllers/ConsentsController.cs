using Microsoft.AspNetCore.Mvc;
using WaveEye.Api.Auth;
using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 로그인한 사용자 본인의 동의를 조회·기록·철회한다.
/// 사용자 ID는 항상 토큰에서 꺼낸다(User.GetUserId()). 요청 본문으로 user_id를 받지 않는다.
/// </summary>
[ApiController]
[Route("consents")]
public class ConsentsController(ConsentService consentService) : ControllerBase
{
    // GET /consents → 현재 유효한 동의와 필수 동의 충족 여부
    [HttpGet]
    [ProducesResponseType<ConsentStatusResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ConsentStatusResponse>> Get(CancellationToken ct)
    {
        var active = await consentService.GetActiveAsync(User.GetUserId(), ct);
        return Ok(new ConsentStatusResponse(
            ConsentService.HasRequired(active),
            active.Select(ConsentResponse.From).ToList()));
    }

    // POST /consents → 동의 기록 (새로 만들면 201, 이미 있으면 200)
    [HttpPost]
    [ProducesResponseType<ConsentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ConsentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ConsentResponse>> Create(CreateConsentRequest request, CancellationToken ct)
    {
        var (record, created) = await consentService.GiveAsync(
            User.GetUserId(), request.Purpose, request.TextVersion, ct);

        var response = ConsentResponse.From(record);
        return created
            ? CreatedAtAction(nameof(Get), response) // 201 + Location: /consents
            : Ok(response);
    }

    // POST /consents/{purpose}/withdraw → 동의 철회
    // (기록을 지우는 게 아니라 withdrawn_at을 채우는 것이라 DELETE 대신 별도 동작 주소를 쓴다)
    [HttpPost("{purpose}/withdraw")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Withdraw(string purpose, CancellationToken ct)
    {
        if (!ConsentPurposes.IsValid(purpose))
        {
            throw ApiException.BadRequest("INVALID_PURPOSE",
                "purpose는 VIDEO_UPLOAD, HEALTH_DATA, DEV_RETENTION, AI_SUMMARY 중 하나여야 합니다.");
        }

        var withdrawn = await consentService.WithdrawAsync(User.GetUserId(), purpose, ct);
        return withdrawn
            ? NoContent()
            : throw ApiException.NotFound("CONSENT_NOT_FOUND", "철회할 유효한 동의가 없습니다.");
    }
}
