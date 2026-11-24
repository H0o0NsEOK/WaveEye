using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using WaveEye.Api.Auth;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Services;

namespace WaveEye.Api.Controllers;

/// <summary>
/// 측정 API. 흐름:
///   1) POST /measurements                       → 측정 생성, 업로드 경로(uploadBucket, videoPath) 발급
///   2) 앱이 Supabase Storage에 직접 업로드          (사용자 본인 토큰 사용, 백엔드를 거치지 않음)
///   3) POST /measurements/{id}/upload-complete  → 서버가 파일·메타데이터 검증 후 UPLOADED
/// 휴대폰 분석 흐름 (메인 화면 측정, 영상 업로드 없음):
///   1) POST /measurements { analysisMode: "DEVICE" } → 측정 생성 (videoStatus = NONE, 업로드 경로 없음)
///   2) POST /measurements/{id}/device-result       → 휴대폰이 계산한 구간 결과 저장, 바로 COMPLETED
/// 오류는 ApiException → { status, title, detail, code } 형태로 응답된다.
/// </summary>
[ApiController]
[Route("measurements")]
public class MeasurementsController(MeasurementService measurementService) : ControllerBase
{
    // POST /measurements → 새로 만들면 201, 같은 clientRequestId로 이미 있으면 200
    [HttpPost]
    [ProducesResponseType<MeasurementResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<MeasurementResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<MeasurementResponse>> Create(CreateMeasurementRequest request, CancellationToken ct)
    {
        var (measurement, created) = await measurementService.CreateAsync(User.GetUserId(), request, ct);
        var response = MeasurementResponse.From(measurement);

        return created
            ? CreatedAtAction(nameof(Get), new { id = measurement.MeasurementId }, response)
            : Ok(response);
    }

    // GET /measurements?limit=20&before=2026-11-06T06:12:39.10183Z → 내 측정 목록(최신순)
    // before: 이전 응답의 nextBefore 값. 첫 페이지는 생략
    // from·to(선택): 기간 필터. from 이상, to 미만 (예: from=2026-11-01T00:00:00%2B09:00)
    [HttpGet]
    [ProducesResponseType<MeasurementListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<MeasurementListResponse>> List(
        [FromQuery] DateTimeOffset? before, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to,
        CancellationToken ct, [FromQuery] int limit = 20)
    {
        return Ok(await measurementService.ListAsync(User.GetUserId(), before, from, to, limit, ct));
    }

    // GET /measurements/daily-summary?from=2026-11-01&to=2026-11-30&timeZone=Asia/Seoul → 날짜별 HR·RR 평균
    // from·to: 날짜(둘 다 포함, 최대 366일). timeZone은 생략하면 Asia/Seoul
    [HttpGet("daily-summary")]
    [ProducesResponseType<DailySummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<DailySummaryResponse>> DailySummary(
        // BindRequired: 값이 없으면 400. (없으면 DateOnly 기본값 0001-01-01로 조용히 채워지는 것을 막는다)
        [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to,
        [FromQuery] string? timeZone, CancellationToken ct)
    {
        return Ok(await measurementService.GetDailySummaryAsync(User.GetUserId(), from, to, timeZone, ct));
    }

    // GET /measurements/{id}/result → 분석 결과 (끝나지 않았으면 status만)
    [HttpGet("{id:guid}/result")]
    [ProducesResponseType<MeasurementResultResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MeasurementResultResponse>> GetResult(Guid id, CancellationToken ct)
    {
        return Ok(await measurementService.GetResultAsync(User.GetUserId(), id, ct));
    }

    // DELETE /measurements/{id} → 204. 이미 삭제됐거나 남의 측정이면 404
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await measurementService.DeleteAsync(User.GetUserId(), id, ct);
        return NoContent();
    }

    // PUT /measurements/{id}/note → 측정 메모(상황 태그·컨디션) 덮어쓰기. 분석이 끝난 본인 측정만(2026-11-24)
    // 400 INVALID_TAG / INVALID_CONDITION, 404 MEASUREMENT_NOT_FOUND, 409 MEASUREMENT_NOT_COMPLETED
    [HttpPut("{id:guid}/note")]
    [ProducesResponseType<MeasurementNoteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MeasurementNoteResponse>> SaveNote(Guid id, SaveNoteRequest request, CancellationToken ct)
    {
        return Ok(await measurementService.SaveNoteAsync(User.GetUserId(), id, request, ct));
    }

    // GET /measurements/{id} → 측정 상태 조회 (본인 것이 아니면 404)
    [HttpGet("{id:guid}")]
    [ProducesResponseType<MeasurementResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MeasurementResponse>> Get(Guid id, CancellationToken ct)
    {
        var measurement = await measurementService.GetAsync(User.GetUserId(), id, ct);
        return Ok(MeasurementResponse.From(measurement));
    }

    // POST /measurements/{id}/upload-complete → 업로드 검증 + 분석 작업 등록
    [HttpPost("{id:guid}/upload-complete")]
    [ProducesResponseType<MeasurementResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<MeasurementResponse>> CompleteUpload(
        Guid id, CompleteUploadRequest request, CancellationToken ct)
    {
        var measurement = await measurementService.CompleteUploadAsync(User.GetUserId(), id, request, ct);
        return Ok(MeasurementResponse.From(measurement));
    }

    // POST /measurements/{id}/device-result → 휴대폰 분석 결과 저장 (analysisMode: DEVICE로 만든 측정만)
    // 응답은 GET /measurements/{id}/result와 같은 모양. 같은 결과를 다시 보내면 저장된 결과를 그대로 준다.
    [HttpPost("{id:guid}/device-result")]
    [ProducesResponseType<MeasurementResultResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<MeasurementResultResponse>> SaveDeviceResult(
        Guid id, DeviceResultRequest request, CancellationToken ct)
    {
        return Ok(await measurementService.SaveDeviceResultAsync(User.GetUserId(), id, request, ct));
    }
}
