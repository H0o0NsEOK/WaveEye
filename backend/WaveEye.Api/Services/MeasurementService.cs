using System.Text.Json;
using Microsoft.Extensions.Options;
using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Services;

/// <summary>
/// 측정 생성 → (앱이 Storage에 직접 업로드) → 업로드 확인 흐름의 업무 규칙.
/// </summary>
public class MeasurementService(
    MeasurementRepository measurementRepository,
    ModelVersionRepository modelVersionRepository,
    AnalysisResultRepository analysisResultRepository,
    ConsentService consentService,
    IOptions<MeasurementOptions> options,
    IOptions<DeviceAnalysisOptions> deviceOptions,
    ILogger<MeasurementService> logger)
{
    private const int MaxCaptureInfoLength = 4000;
    private readonly MeasurementOptions _options = options.Value;
    private readonly DeviceAnalysisOptions _deviceOptions = deviceOptions.Value;

    /// <summary>
    /// 측정을 만든다. 순서: 중복 요청 확인 → 필수 동의 확인 → 한도 확인 → 저장.
    /// 같은 clientRequestId로 이미 만든 측정이 있으면 그것을 돌려준다(Created = false).
    /// analysisMode = DEVICE(휴대폰 분석)면 영상 경로를 만들지 않고(video_status = NONE),
    /// 영상을 올리지 않으므로 동의도 건강정보 처리(HEALTH_DATA)만 확인한다.
    /// </summary>
    public async Task<(Measurement Measurement, bool Created)> CreateAsync(
        Guid userId, CreateMeasurementRequest request, CancellationToken ct)
    {
        var clientRequestId = request.ClientRequestId!.Value;
        if (clientRequestId == Guid.Empty)
        {
            throw ApiException.BadRequest("INVALID_CLIENT_REQUEST_ID", "clientRequestId는 비어 있지 않은 UUID여야 합니다.");
        }
        var isDevice = ParseAnalysisMode(request.AnalysisMode) == AnalysisModes.Device;

        // 1) 재전송된 요청이면 기존 측정을 그대로 돌려준다(동의·한도 재검사 없이).
        var existing = await measurementRepository.GetByClientRequestIdAsync(userId, clientRequestId, ct);
        if (existing is not null)
        {
            return (existing, false);
        }

        var captureInfoJson = SerializeCaptureInfo(request.CaptureInfo);

        // 2) 필수 동의 확인
        //    서버 분석: 영상 업로드(VIDEO_UPLOAD) + 건강정보(HEALTH_DATA)
        //    휴대폰 분석: 영상이 휴대폰 밖으로 나가지 않으므로 건강정보(HEALTH_DATA)만
        var activeConsents = await consentService.GetActiveAsync(userId, ct);
        if (isDevice ? !ConsentService.HasHealthData(activeConsents) : !ConsentService.HasRequired(activeConsents))
        {
            throw ApiException.Forbidden("CONSENT_REQUIRED", isDevice
                ? "건강정보 처리에 동의해야 측정할 수 있습니다."
                : "영상 업로드와 건강정보 처리에 모두 동의해야 측정할 수 있습니다.");
        }

        // 3) 한도 확인
        var (total, inProgress) = await measurementRepository.CountRecentAsync(userId, ct);
        if (inProgress >= _options.MaxInProgress)
        {
            throw ApiException.TooManyRequests("TOO_MANY_IN_PROGRESS",
                $"진행 중인 측정이 {_options.MaxInProgress}개를 넘을 수 없습니다. 이전 측정이 끝난 뒤 다시 시도하세요.");
        }
        if (total >= _options.MaxPerDay)
        {
            throw ApiException.TooManyRequests("DAILY_LIMIT_EXCEEDED",
                $"24시간 동안 측정은 {_options.MaxPerDay}회까지 할 수 있습니다.");
        }

        // 4) 저장. 영상 경로는 설계 규칙대로 {user_id}/{measurement_id}.mp4
        //    (Storage 정책이 경로의 첫 폴더 = 본인 user_id 일 때만 업로드를 허용한다)
        //    휴대폰 분석은 영상이 없으므로 경로 없음(null) → 저장소가 video_status = NONE으로 넣는다.
        var measurementId = Guid.NewGuid();
        var videoPath = isDevice ? null : $"{userId}/{measurementId}.mp4";

        // 개발용 보관(DEV_RETENTION)에 동의했으면 그 동의 ID를 연결 → 분석 후에도 영상을 보관
        // (휴대폰 분석은 보관할 영상이 없으므로 연결하지 않는다)
        var devRetentionConsentId = isDevice ? null : activeConsents
            .FirstOrDefault(c => c.Purpose == ConsentPurposes.DevRetention)?.ConsentId;

        // 측정 시각: 앱이 보낸 시작 시각(범위 안일 때만). 인터넷이 끊겼다가 나중에 저장해도 잰 시각으로 남는다.
        var measuredAt = ResolveMeasuredAt(request.MeasuredAt, DateTimeOffset.UtcNow);
        if (request.MeasuredAt is not null && measuredAt is null)
        {
            logger.LogInformation("앱이 보낸 측정 시각이 허용 범위 밖이라 받은 시각을 씀");
        }

        var inserted = await measurementRepository.InsertAsync(
            measurementId, userId, clientRequestId, captureInfoJson, videoPath, devRetentionConsentId, measuredAt, ct);

        if (inserted is not null)
        {
            return (inserted, true);
        }

        // 같은 요청이 거의 동시에 두 번 들어와 다른 쪽이 먼저 저장한 경우
        var concurrent = await measurementRepository.GetByClientRequestIdAsync(userId, clientRequestId, ct);
        return (concurrent!, false);
    }

    public async Task<Measurement> GetAsync(Guid userId, Guid measurementId, CancellationToken ct) =>
        await measurementRepository.GetAsync(userId, measurementId, ct)
        ?? throw ApiException.NotFound("MEASUREMENT_NOT_FOUND", "측정을 찾을 수 없습니다.");

    public const int MaxListLimit = 50;

    /// <summary>내 측정 목록(최신순). before가 있으면 그보다 오래된 것부터. from·to로 기간을 좁힐 수 있다.</summary>
    public async Task<MeasurementListResponse> ListAsync(
        Guid userId, DateTimeOffset? before, DateTimeOffset? from, DateTimeOffset? to, int limit, CancellationToken ct)
    {
        if (limit < 1 || limit > MaxListLimit)
        {
            throw ApiException.BadRequest("INVALID_LIMIT", $"limit은 1~{MaxListLimit} 사이여야 합니다.");
        }
        if (from is not null && to is not null && from >= to)
        {
            throw ApiException.BadRequest("INVALID_PERIOD", "from은 to보다 앞선 시각이어야 합니다.");
        }

        // DB 컬럼은 timestamptz(UTC). Npgsql은 UTC로 표시된 DateTime만 받으므로 UTC로 바꿔 넘긴다.
        var rows = await measurementRepository.ListAsync(
            userId, before?.UtcDateTime, from?.UtcDateTime, to?.UtcDateTime, limit + 1, ct);

        // limit + 1개를 읽었으니, 넘치는 1개가 있으면 "다음 페이지 있음"
        var hasMore = rows.Count > limit;
        var page = rows.Take(limit).Select(MeasurementListItemResponse.From).ToList();
        var nextBefore = hasMore ? page[^1].MeasuredAt : (DateTime?)null; // [^1] = 마지막 요소

        return new MeasurementListResponse(page, nextBefore);
    }

    public const int MaxSummaryDays = 366;
    public const string DefaultTimeZone = "Asia/Seoul";

    /// <summary>
    /// 날짜별 HR·RR 평균 (추세 그래프·리포트). from·to는 timeZone 기준 날짜이며 둘 다 포함한다.
    /// 시간대 이름은 IANA 형식(예: Asia/Seoul). 잘못된 이름을 DB에 넘기면 SQL 오류(500)가 나므로 여기서 먼저 확인한다.
    /// </summary>
    public async Task<DailySummaryResponse> GetDailySummaryAsync(
        Guid userId, DateOnly from, DateOnly to, string? timeZone, CancellationToken ct)
    {
        var tz = string.IsNullOrWhiteSpace(timeZone) ? DefaultTimeZone : timeZone.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
        {
            throw ApiException.BadRequest("INVALID_TIME_ZONE", "timeZone은 Asia/Seoul 같은 IANA 시간대 이름이어야 합니다.");
        }
        if (from > to)
        {
            throw ApiException.BadRequest("INVALID_PERIOD", "from은 to보다 늦을 수 없습니다.");
        }
        if (to.DayNumber - from.DayNumber + 1 > MaxSummaryDays)
        {
            throw ApiException.BadRequest("INVALID_PERIOD", $"기간은 최대 {MaxSummaryDays}일입니다.");
        }

        var fromText = from.ToString("yyyy-MM-dd");
        var toText = to.ToString("yyyy-MM-dd");
        var rows = await measurementRepository.GetDailySummaryAsync(userId, fromText, toText, tz, ct);

        return new DailySummaryResponse(fromText, toText, tz, rows.Select(DailySummaryItemResponse.From).ToList());
    }

    /// <summary>
    /// 측정 결과. 분석이 끝나지 않았으면 status만 채워 돌려준다(오류가 아님).
    /// 앱에 보여주는 결과는 SERVICE 작업의 결과뿐이다(COMPARISON은 모델 비교용).
    /// </summary>
    public async Task<MeasurementResultResponse> GetResultAsync(Guid userId, Guid measurementId, CancellationToken ct)
    {
        var measurement = await GetAsync(userId, measurementId, ct); // 본인 것이 아니면 404
        var job = await analysisResultRepository.GetServiceJobAsync(userId, measurementId, ct);

        var failureCode = measurement.Status == MeasurementStatuses.Failed ? job?.ErrorCode : null;

        // 결과는 측정이 COMPLETED이고 작업이 SUCCEEDED일 때만 의미가 있다.
        var tags = measurement.ContextTags ?? [];
        int? condition = measurement.ConditionScore;
        if (measurement.Status != MeasurementStatuses.Completed || job is null || job.Status != JobStatuses.Succeeded)
        {
            return new MeasurementResultResponse(measurementId, measurement.Status, failureCode, null, null, null, tags, condition);
        }

        var (summaries, segments) = await analysisResultRepository.GetResultAsync(job.JobId, ct);

        return new MeasurementResultResponse(
            measurementId,
            measurement.Status,
            null,
            job.FinishedAt,
            BuildSignal("HR", summaries, segments),
            BuildSignal("RR", summaries, segments),
            tags,
            condition);
    }

    /// <summary>
    /// 측정 메모 저장(PUT /measurements/{id}/note, 2026-11-24). 보낼 때마다 통째로 덮어쓴다.
    /// 값 검사를 DB보다 먼저 한다(400 INVALID_TAG / INVALID_CONDITION). 분석이 끝난(COMPLETED) 본인 측정에만 남길 수 있다:
    /// 없거나 남의 것·삭제됨 → 404, 아직 결과가 없거나 실패 → 409 MEASUREMENT_NOT_COMPLETED.
    /// </summary>
    public async Task<MeasurementNoteResponse> SaveNoteAsync(Guid userId, Guid measurementId, SaveNoteRequest request, CancellationToken ct)
    {
        var tags = MeasurementNoteRules.NormalizeTags(request.Tags);
        var condition = MeasurementNoteRules.ValidateCondition(request.Condition);

        if (await measurementRepository.UpdateNoteAsync(userId, measurementId, tags, condition, ct) is { } saved)
        {
            return new MeasurementNoteResponse(saved.MeasurementId, saved.ContextTags ?? [], saved.ConditionScore);
        }

        // 저장되지 않은 이유를 가린다: 없으면 404(GetAsync가 던짐), 있으면 아직 메모를 남길 수 없는 상태
        await GetAsync(userId, measurementId, ct);
        throw ApiException.Conflict("MEASUREMENT_NOT_COMPLETED", "분석이 끝난 측정에만 메모를 남길 수 있습니다.");
    }

    /// <summary>측정 삭제 요청. 본인 것이 아니거나 이미 삭제됐으면 404.</summary>
    public async Task DeleteAsync(Guid userId, Guid measurementId, CancellationToken ct)
    {
        if (!await measurementRepository.SoftDeleteAsync(userId, measurementId, ct))
        {
            throw ApiException.NotFound("MEASUREMENT_NOT_FOUND", "측정을 찾을 수 없습니다.");
        }
        logger.LogInformation("측정 삭제 요청. MeasurementId={MeasurementId}", measurementId);
    }

    /// <summary>신호 하나(HR 또는 RR)의 요약과 구간을 응답 형태로 묶는다. 요약이 없으면 null.</summary>
    private static SignalResultResponse? BuildSignal(
        string signalType, IReadOnlyList<MeasurementSummary> summaries, IReadOnlyList<AnalysisSegment> segments)
    {
        var summary = summaries.FirstOrDefault(s => s.SignalType == signalType);
        if (summary is null)
        {
            return null;
        }

        var signalSegments = segments
            .Where(s => s.SignalType == signalType)
            .Select(SegmentResponse.From)
            .ToList();

        return new SignalResultResponse(
            summary.MeanValue, summary.ValidCount, summary.TotalCount, summary.ValidRatio, signalSegments);
    }

    /// <summary>
    /// 앱이 업로드를 마쳤다고 알리면, Storage에 파일이 실제로 있는지와 크기·형식·메타데이터를 검증하고
    /// 상태를 UPLOADED로 바꾸면서 분석 작업(analysis_jobs)을 같은 트랜잭션으로 등록한다.
    /// 이미 확인된 측정이면 그대로 돌려준다(재시도해도 안전).
    /// 영상 디코딩 가능 여부는 분석 작업자가 영상을 열 때 확인한다.
    /// 측정 상태는 UPLOADED로 두고, 작업자가 작업을 가져가 분석을 시작할 때 ANALYZING으로 바꾼다.
    /// </summary>
    public async Task<Measurement> CompleteUploadAsync(
        Guid userId, Guid measurementId, CompleteUploadRequest request, CancellationToken ct)
    {
        var measurement = await GetAsync(userId, measurementId, ct);

        if (measurement.VideoStatus == VideoStatuses.None)
        {
            // 휴대폰 분석 측정은 영상 경로가 없다 → 업로드 확인 대상이 아니다.
            throw ApiException.Conflict("NO_VIDEO_MEASUREMENT",
                "휴대폰 분석 측정은 영상을 올리지 않습니다. 결과는 device-result로 보내세요.");
        }
        if (measurement.Status == MeasurementStatuses.Failed)
        {
            throw ApiException.Conflict("MEASUREMENT_FAILED", "실패한 측정입니다. 새 측정을 시작하세요.");
        }
        if (measurement.Status == MeasurementStatuses.Uploaded)
        {
            // 이미 업로드 확인됨. 혹시 분석 작업이 빠져 있으면 이번 재시도에서 채워 넣는다.
            var (hr, rr) = await GetServiceModelIdsAsync(ct);
            if (await measurementRepository.EnqueueServiceJobIfMissingAsync(userId, measurementId, hr, rr, ct))
            {
                logger.LogInformation("누락된 분석 작업을 등록했습니다. MeasurementId={MeasurementId}", measurementId);
            }
            return measurement;
        }
        if (measurement.Status != MeasurementStatuses.Created)
        {
            return measurement; // 이미 분석 중이거나 끝남
        }

        var durationSec = request.DurationSec!.Value;
        var fps = request.Fps!.Value;
        var width = request.Width!.Value;
        var height = request.Height!.Value;
        ValidateMetadata(durationSec, fps, width, height);

        var stored = await measurementRepository.GetStoredVideoAsync(
            MeasurementOptions.Bucket, measurement.VideoPath!, userId, ct) // NONE이 아니면 경로가 있다(DB 규칙 ck_measurements_3)
            ?? throw ApiException.Conflict("VIDEO_NOT_UPLOADED",
                "영상이 아직 업로드되지 않았습니다. 업로드를 마친 뒤 다시 시도하세요.");

        if (stored.Size <= 0 || stored.Size > _options.MaxFileSizeBytes)
        {
            throw ApiException.BadRequest("INVALID_VIDEO_SIZE",
                $"영상 크기가 허용 범위(최대 {_options.MaxFileSizeBytes / 1024 / 1024}MB)를 벗어났습니다.");
        }
        if (stored.Mimetype is null || !MeasurementOptions.AllowedMimeTypes.Contains(stored.Mimetype))
        {
            throw ApiException.BadRequest("INVALID_VIDEO_TYPE", "mp4 또는 mov 영상만 업로드할 수 있습니다.");
        }

        // 활성 모델이 없으면 분석할 수 없으므로 상태를 바꾸지 않고 멈춘다(CREATED 유지 → 나중에 재시도 가능).
        var (hrModelId, rrModelId) = await GetServiceModelIdsAsync(ct);

        var updated = await measurementRepository.MarkUploadedAndEnqueueAsync(
            userId, measurementId, stored.Size, durationSec, fps, (short)width, (short)height,
            hrModelId, rrModelId, ct);

        if (updated is not null)
        {
            logger.LogInformation("업로드 확인 및 분석 작업 등록. MeasurementId={MeasurementId}", measurementId);
        }

        // null이면 동시에 들어온 다른 요청이 먼저 처리한 것 → 최신 상태를 돌려준다.
        return updated ?? await GetAsync(userId, measurementId, ct);
    }

    /// <summary>
    /// 휴대폰 분석 결과를 받아 저장하고, 저장된 결과를 GET /measurements/{id}/result와 같은 모양으로 돌려준다.
    /// 순서: 형식 검사(DB 전) → 측정 확인 → 휴대폰 모델 확인 → 한 트랜잭션으로 저장.
    /// 같은 결과를 다시 보내면(응답을 못 받고 재전송) 이미 저장된 결과를 그대로 돌려준다(두 번 저장하지 않음).
    /// </summary>
    public async Task<MeasurementResultResponse> SaveDeviceResultAsync(
        Guid userId, Guid measurementId, DeviceResultRequest request, CancellationToken ct)
    {
        // 1) 형식·범위 검사. DB 없이 할 수 있는 검사를 먼저 해서 잘못된 요청은 DB에 가지 않게 한다.
        var result = DeviceResultRules.Validate(request, _options, _deviceOptions);

        // 2) 측정 확인 (본인 것이 아니거나 삭제됐으면 404)
        var measurement = await GetAsync(userId, measurementId, ct);
        if (measurement.VideoStatus != VideoStatuses.None)
        {
            throw ApiException.Conflict("NOT_DEVICE_MEASUREMENT",
                "서버 분석 측정에는 휴대폰 분석 결과를 넣을 수 없습니다. analysisMode: DEVICE로 만든 측정이어야 합니다.");
        }
        if (measurement.Status == MeasurementStatuses.Completed)
        {
            return await GetResultAsync(userId, measurementId, ct); // 재전송 → 이미 저장된 결과
        }
        if (measurement.Status == MeasurementStatuses.Failed)
        {
            // 결과를 보내지 않은 채 24시간이 지나 정리 작업이 실패 처리한 경우
            throw ApiException.Conflict("MEASUREMENT_FAILED", "실패한 측정입니다. 새 측정을 시작하세요.");
        }

        // 3) 어떤 계산으로 낸 결과인지 기록할 휴대폰 모델
        var modelId = await modelVersionRepository.GetIdByNameAsync(_deviceOptions.Algorithm, _deviceOptions.CodeVersion, ct);
        if (modelId is null)
        {
            logger.LogError("휴대폰 분석 모델이 DB에 없습니다. Algorithm={Algorithm}, CodeVersion={CodeVersion}. model_versions 등록 SQL을 확인하세요.",
                _deviceOptions.Algorithm, _deviceOptions.CodeVersion);
            throw ApiException.ServiceUnavailable("ANALYSIS_UNAVAILABLE", "지금은 결과를 저장할 수 없습니다. 잠시 후 다시 시도하세요.");
        }

        // 4) 저장. 프레임 정보는 테이블에 열이 없어 capture_info.deviceAnalysis에 함께 남긴다(운영 현황·문제 분석용).
        var deviceInfoJson = JsonSerializer.Serialize(new
        {
            engineVersion = request.EngineVersion,
            frameCount = request.FrameCount,
            droppedFrames = request.DroppedFrames,
        });
        var saved = await measurementRepository.SaveDeviceResultAsync(
            userId, measurementId, modelId.Value,
            Math.Round((decimal)request.DurationSec!.Value, 2), Math.Round((decimal)request.Fps!.Value, 2),
            deviceInfoJson, request.ProcessingMs, result.Segments, result.Summaries, ct);

        if (saved)
        {
            logger.LogInformation("휴대폰 분석 결과 저장. MeasurementId={MeasurementId}, 구간 {SegmentCount}개", measurementId, result.Segments.Count);
        }

        // 저장하지 못했으면(동시에 들어온 같은 요청이 먼저 저장, 또는 그사이 삭제) 지금 상태를 그대로 돌려준다.
        return await GetResultAsync(userId, measurementId, ct);
    }

    /// <summary>analysisMode 값 확인. 비어 있으면 SERVER(기존 앱과 호환). 대소문자는 가리지 않는다.</summary>
    internal static string ParseAnalysisMode(string? analysisMode)
    {
        if (string.IsNullOrWhiteSpace(analysisMode))
        {
            return AnalysisModes.Server;
        }
        var mode = analysisMode.Trim().ToUpperInvariant();
        if (mode is AnalysisModes.Server or AnalysisModes.Device)
        {
            return mode;
        }
        throw ApiException.BadRequest("INVALID_ANALYSIS_MODE", "analysisMode는 SERVER 또는 DEVICE여야 합니다.");
    }

    /// <summary>
    /// 서비스 분석에 쓸 HR·RR 모델 ID. 활성 모델이 없으면 503(서버 준비 안 됨).
    /// 사용자 잘못이 아니므로 자세한 원인은 로그에만 남긴다.
    /// </summary>
    private async Task<(Guid HrModelId, Guid RrModelId)> GetServiceModelIdsAsync(CancellationToken ct)
    {
        var (hr, rr) = await modelVersionRepository.GetActiveModelIdsAsync(ct);
        if (hr is null || rr is null)
        {
            logger.LogError("활성 모델이 없습니다. HR={HrModelId}, RR={RrModelId}. model_versions의 is_active를 확인하세요.", hr, rr);
            throw ApiException.ServiceUnavailable("ANALYSIS_UNAVAILABLE",
                "지금은 분석을 시작할 수 없습니다. 잠시 후 다시 시도하세요.");
        }
        return (hr.Value, rr.Value);
    }

    // internal: 테스트 프로젝트에서 직접 확인하기 위해 (InternalsVisibleTo)
    internal void ValidateMetadata(decimal durationSec, decimal fps, int width, int height)
    {
        var errors = new List<string>();
        if (durationSec < _options.MinDurationSec || durationSec > _options.MaxDurationSec)
            errors.Add($"영상 길이는 {_options.MinDurationSec}~{_options.MaxDurationSec}초여야 합니다.");
        if (fps < _options.MinFps || fps > _options.MaxFps)
            errors.Add($"FPS는 {_options.MinFps}~{_options.MaxFps}여야 합니다.");
        if (Math.Min(width, height) < _options.MinShortSide)
            errors.Add($"해상도의 짧은 변이 {_options.MinShortSide}px 이상이어야 합니다.");

        if (errors.Count > 0)
        {
            throw ApiException.BadRequest("INVALID_VIDEO_METADATA", string.Join(" ", errors));
        }
    }

    /// <summary>앱이 보낸 측정 시각을 이만큼까지 믿는다(그 밖이면 서버가 받은 시각)</summary>
    internal static readonly TimeSpan MeasuredAtMaxAge = TimeSpan.FromHours(24);
    internal static readonly TimeSpan MeasuredAtMaxAhead = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 저장할 측정 시각(UTC). null이면 DB 시각(now()) = 받은 시각.
    /// 휴대폰 시계가 틀렸거나 이상한 값이면 거절하지 않고 받은 시각을 쓴다 → 측정 저장은 항상 된다.
    /// 범위는 DB의 ck_measurements_4(25시간·10분)보다 좁아서 서버와 DB 시계가 조금 달라도 CHECK에 걸리지 않는다.
    /// </summary>
    internal static DateTime? ResolveMeasuredAt(DateTimeOffset? requested, DateTimeOffset now)
    {
        if (requested is not { } at) return null;
        if (at > now + MeasuredAtMaxAhead || at < now - MeasuredAtMaxAge) return null;
        return at.UtcDateTime;
    }

    private static string? SerializeCaptureInfo(JsonElement? captureInfo)
    {
        if (captureInfo is null || captureInfo.Value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (captureInfo.Value.ValueKind != JsonValueKind.Object)
        {
            throw ApiException.BadRequest("INVALID_CAPTURE_INFO", "captureInfo는 JSON 객체여야 합니다.");
        }

        var json = captureInfo.Value.GetRawText();
        if (json.Length > MaxCaptureInfoLength)
        {
            throw ApiException.BadRequest("INVALID_CAPTURE_INFO", $"captureInfo는 {MaxCaptureInfoLength}자 이하여야 합니다.");
        }
        return json;
    }
}
