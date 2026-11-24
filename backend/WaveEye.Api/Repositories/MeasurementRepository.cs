using Dapper;
using Npgsql;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Services;

namespace WaveEye.Api.Repositories;

/// <summary>
/// public.measurements 테이블(과 업로드 확인용 storage.objects)의 SQL을 담당한다.
/// 사용자 데이터 쿼리에는 항상 user_id 조건을 넣는다(백엔드는 RLS를 우회하므로).
/// </summary>
public class MeasurementRepository(NpgsqlDataSource dataSource)
{
    private const string Columns = """
        measurement_id, user_id, client_request_id, status, video_path, video_status,
        file_size_bytes, duration_sec, fps, width, height, consent_id, deleted_at, created_at, measured_at,
        context_tags, condition_score
        """;

    /// <summary>
    /// 측정 메모 덮어쓰기(2026-11-24). 본인 것이고 삭제되지 않았고 분석이 끝난(COMPLETED) 측정만 바꾼다.
    /// 조건에 맞지 않으면 아무것도 바꾸지 않고 null(서비스가 404/409를 가린다).
    /// tags는 MeasurementNoteRules로 검사한 코드만 온다. DB 제약 ck_measurements_5·6이 한 번 더 막는다.
    /// </summary>
    public async Task<Measurement?> UpdateNoteAsync(
        Guid userId, Guid measurementId, string[] tags, short? condition, CancellationToken ct)
    {
        const string sql = $"""
            UPDATE public.measurements
               SET context_tags = CAST(@Tags AS varchar(20)[]),
                   condition_score = @Condition
             WHERE user_id = @UserId
               AND measurement_id = @MeasurementId
               AND deleted_at IS NULL
               AND status = '{MeasurementStatuses.Completed}'
            RETURNING {Columns}
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Measurement>(new CommandDefinition(sql,
            new { UserId = userId, MeasurementId = measurementId, Tags = tags, Condition = condition }, cancellationToken: ct));
    }

    /// <summary>
    /// 측정을 추가한다. 같은 (user_id, client_request_id)가 이미 있으면 아무것도 하지 않고 null을 돌려준다.
    /// ON CONFLICT ... DO NOTHING: UNIQUE 제약에 걸리면 오류 대신 "추가 안 함"으로 처리하는 PostgreSQL 문법.
    /// videoPath가 null이면 휴대폰 분석 측정 → video_status = NONE(영상 없음).
    /// DB 규칙 ck_measurements_3이 "NONE ⇔ 경로 없음"을 강제하므로 둘을 항상 같이 정한다.
    /// </summary>
    public async Task<Measurement?> InsertAsync(
        Guid measurementId, Guid userId, Guid clientRequestId, string? captureInfoJson,
        string? videoPath, Guid? consentId, DateTime? measuredAt, CancellationToken ct)
    {
        // measuredAt이 null이면 DB 시각(now())으로 → created_at과 같은 값
        const string sql = $"""
            INSERT INTO public.measurements
                   (measurement_id, user_id, client_request_id, capture_info, video_path, video_status, consent_id, measured_at)
            VALUES (@MeasurementId, @UserId, @ClientRequestId, CAST(@CaptureInfo AS jsonb), @VideoPath, @VideoStatus, @ConsentId,
                    COALESCE(CAST(@MeasuredAt AS timestamptz), now()))
            ON CONFLICT (user_id, client_request_id) DO NOTHING
            RETURNING {Columns}
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Measurement>(new CommandDefinition(sql, new
        {
            MeasurementId = measurementId,
            UserId = userId,
            ClientRequestId = clientRequestId,
            CaptureInfo = captureInfoJson,
            VideoPath = videoPath,
            VideoStatus = videoPath is null ? VideoStatuses.None : VideoStatuses.Pending,
            ConsentId = consentId,
            MeasuredAt = measuredAt,
        }, cancellationToken: ct));
    }

    /// <summary>
    /// 휴대폰 분석 결과를 저장한다. 아래 4가지를 한 트랜잭션으로 묶는다(전부 되거나 전부 취소).
    ///   1) 측정: CREATED → COMPLETED, 길이·fps 기록, capture_info에 프레임 정보 추가
    ///   2) 분석 작업 1줄: 처음부터 완료(SUCCEEDED) 상태로 추가 (대기 QUEUED를 거치지 않으므로 분석 서버가 가져가지 않음)
    ///   3) 구간 결과
    ///   4) 신호별 요약
    /// 서버 분석의 작업자 함수 worker_save_result와 같은 테이블·같은 모양으로 저장하므로
    /// 목록·결과 조회·날짜별 평균·운영 현황이 서버 분석 결과와 똑같이 읽는다.
    ///
    /// 1번 UPDATE의 WHERE 조건(본인 것, 삭제 안 됨, 영상 없음 측정, 아직 CREATED)이 맞지 않으면
    /// 아무것도 저장하지 않고 false. 같은 결과가 동시에 두 번 오면 UPDATE가 행을 잠가서
    /// 두 번째 요청은 첫 번째가 끝날 때까지 기다린 뒤 "이미 COMPLETED"라 false가 된다 → 결과가 두 벌 생기지 않는다.
    /// </summary>
    // internal: 검사 결과 형식(DeviceResultRules)이 API 프로젝트 안에서만 쓰는 형식이라
    internal async Task<bool> SaveDeviceResultAsync(
        Guid userId, Guid measurementId, Guid modelId,
        decimal durationSec, decimal fps, string deviceInfoJson, int? processingMs,
        IReadOnlyList<DeviceResultRules.CheckedSegment> segments,
        IReadOnlyList<DeviceResultRules.CheckedSummary> summaries, CancellationToken ct)
    {
        // jsonb || jsonb : 두 JSON 객체를 합친다(같은 키는 오른쪽 값). capture_info가 비어 있으면 빈 객체로 시작.
        const string updateSql = $"""
            UPDATE public.measurements
               SET status = '{MeasurementStatuses.Completed}',
                   duration_sec = @DurationSec,
                   fps = @Fps,
                   capture_info = COALESCE(capture_info, jsonb_build_object()) || jsonb_build_object('deviceAnalysis', CAST(@DeviceInfo AS jsonb))
             WHERE user_id = @UserId
               AND measurement_id = @MeasurementId
               AND status = '{MeasurementStatuses.Created}'
               AND video_status = '{VideoStatuses.None}'
               AND deleted_at IS NULL
            """;

        // 휴대폰 모델 하나가 심박·호흡을 모두 계산하므로 hr_model_id = rr_model_id
        const string insertJobSql = $"""
            INSERT INTO public.analysis_jobs
                   (measurement_id, hr_model_id, rr_model_id, purpose, status, processing_ms, finished_at)
            VALUES (@MeasurementId, @ModelId, @ModelId, 'SERVICE', '{JobStatuses.Succeeded}', @ProcessingMs, now())
            RETURNING job_id
            """;

        const string insertSegmentSql = """
            INSERT INTO public.analysis_segments
                   (job_id, signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason)
            VALUES (@JobId, @SignalType, @StartMs, @EndMs, @Value, @Status, @SignalQuality, @HoldReason)
            """;

        // valid_ratio는 DB가 자동 계산하는 열(GENERATED)이라 넣지 않는다.
        const string insertSummarySql = """
            INSERT INTO public.measurement_summaries (job_id, signal_type, mean_value, valid_count, total_count)
            VALUES (@JobId, @SignalType, @MeanValue, @ValidCount, @TotalCount)
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // 1) 측정 상태 변경 (조건이 맞지 않으면 바뀐 행 0 → 저장하지 않음)
        var changed = await connection.ExecuteAsync(new CommandDefinition(updateSql, new
        {
            UserId = userId,
            MeasurementId = measurementId,
            DurationSec = durationSec,
            Fps = fps,
            DeviceInfo = deviceInfoJson,
        }, transaction, cancellationToken: ct));

        if (changed == 0)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        // 2) 완료된 분석 작업 1줄
        var jobId = await connection.ExecuteScalarAsync<Guid>(new CommandDefinition(insertJobSql, new
        {
            MeasurementId = measurementId,
            ModelId = modelId,
            ProcessingMs = processingMs,
        }, transaction, cancellationToken: ct));

        // 3) 4) 구간·요약. Dapper는 목록을 넘기면 같은 SQL을 항목마다 실행한다(측정당 10줄 안팎이라 충분히 빠름).
        await connection.ExecuteAsync(new CommandDefinition(insertSegmentSql,
            segments.Select(s => new { JobId = jobId, s.SignalType, s.StartMs, s.EndMs, s.Value, s.Status, s.SignalQuality, s.HoldReason }).ToList(),
            transaction, cancellationToken: ct));
        await connection.ExecuteAsync(new CommandDefinition(insertSummarySql,
            summaries.Select(s => new { JobId = jobId, s.SignalType, s.MeanValue, s.ValidCount, s.TotalCount }).ToList(),
            transaction, cancellationToken: ct));

        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<Measurement?> GetByClientRequestIdAsync(Guid userId, Guid clientRequestId, CancellationToken ct)
    {
        const string sql = $"""
            SELECT {Columns} FROM public.measurements
             WHERE user_id = @UserId AND client_request_id = @ClientRequestId
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Measurement>(new CommandDefinition(sql,
            new { UserId = userId, ClientRequestId = clientRequestId }, cancellationToken: ct));
    }

    /// <summary>본인의 삭제되지 않은 측정 1건. 남의 측정이거나 삭제됐으면 null.</summary>
    public async Task<Measurement?> GetAsync(Guid userId, Guid measurementId, CancellationToken ct)
    {
        const string sql = $"""
            SELECT {Columns} FROM public.measurements
             WHERE user_id = @UserId AND measurement_id = @MeasurementId AND deleted_at IS NULL
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Measurement>(new CommandDefinition(sql,
            new { UserId = userId, MeasurementId = measurementId }, cancellationToken: ct));
    }

    /// <summary>
    /// 한도 검사용 집계. 최근 24시간 동안
    /// - Total: 만든 측정 수 (삭제한 것도 포함 → 지웠다 다시 만들어 한도를 피하는 것을 막음)
    /// - InProgress: 아직 끝나지 않은 측정 수 (24시간 넘게 방치된 미완료 업로드는 정리 대상이라 세지 않음)
    /// </summary>
    public async Task<(int Total, int InProgress)> CountRecentAsync(Guid userId, CancellationToken ct)
    {
        const string sql = """
            SELECT count(*)::int AS total,
                   (count(*) FILTER (WHERE deleted_at IS NULL AND status = ANY(@InProgress)))::int AS in_progress
              FROM public.measurements
             WHERE user_id = @UserId
               AND created_at > now() - interval '24 hours'
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleAsync<(int Total, int InProgress)>(new CommandDefinition(sql,
            new { UserId = userId, InProgress = MeasurementStatuses.InProgress.ToArray() }, cancellationToken: ct));
        return row;
    }

    /// <summary>
    /// 업로드된 파일 정보를 storage.objects(Supabase Storage의 파일 목록 테이블)에서 읽는다.
    /// owner_id(업로드한 사용자)까지 확인해 본인이 올린 파일인지 검증한다. 파일이 없으면 null.
    /// </summary>
    public async Task<StoredVideo?> GetStoredVideoAsync(string bucket, string videoPath, Guid userId, CancellationToken ct)
    {
        const string sql = """
            SELECT (metadata->>'size')::bigint AS size,
                   metadata->>'mimetype'       AS mimetype
              FROM storage.objects
             WHERE bucket_id = @Bucket
               AND name = @VideoPath
               AND owner_id = CAST(@UserId AS text)
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<StoredVideo>(new CommandDefinition(sql,
            new { Bucket = bucket, VideoPath = videoPath, UserId = userId }, cancellationToken: ct));
    }

    /// <summary>
    /// 서비스용(SERVICE) 분석 작업 1건을 등록한다. 본인의 UPLOADED 측정일 때만 들어간다.
    /// ON CONFLICT DO NOTHING: 이미 서비스 작업이 있으면(uq_analysis_jobs_1) 아무것도 하지 않는다
    /// → 재시도해도 작업이 두 개 생기지 않는다.
    /// status·attempt_count 등은 DB 기본값(QUEUED, 0)을 쓴다.
    /// </summary>
    private const string EnqueueServiceJobSql = $"""
        INSERT INTO public.analysis_jobs (measurement_id, hr_model_id, rr_model_id, purpose)
        SELECT m.measurement_id, @HrModelId, @RrModelId, 'SERVICE'
          FROM public.measurements m
         WHERE m.user_id = @UserId
           AND m.measurement_id = @MeasurementId
           AND m.status = '{MeasurementStatuses.Uploaded}'
           AND m.deleted_at IS NULL
        ON CONFLICT DO NOTHING
        """;

    /// <summary>
    /// 업로드 확인 결과를 저장해 상태를 UPLOADED / STORED로 바꾸고, 같은 트랜잭션에서 분석 작업을 등록한다.
    ///
    /// 트랜잭션: 여러 SQL을 "전부 성공(COMMIT)하거나 전부 취소(ROLLBACK)"로 묶는 것.
    /// 묶지 않으면 "상태는 UPLOADED인데 분석 작업이 없는" 어중간한 상태가 생길 수 있고,
    /// 그런 측정은 영원히 분석되지 않는다.
    ///
    /// WHERE status = 'CREATED' 조건 덕분에 동시에 두 번 호출돼도 한 번만 바뀐다. 바뀌지 않았으면 null.
    /// </summary>
    public async Task<Measurement?> MarkUploadedAndEnqueueAsync(
        Guid userId, Guid measurementId, long fileSizeBytes,
        decimal durationSec, decimal fps, short width, short height,
        Guid hrModelId, Guid rrModelId, CancellationToken ct)
    {
        const string updateSql = $"""
            UPDATE public.measurements
               SET status = '{MeasurementStatuses.Uploaded}',
                   video_status = '{VideoStatuses.Stored}',
                   file_size_bytes = @FileSizeBytes,
                   duration_sec = @DurationSec,
                   fps = @Fps,
                   width = @Width,
                   height = @Height
             WHERE user_id = @UserId
               AND measurement_id = @MeasurementId
               AND status = '{MeasurementStatuses.Created}'
               AND deleted_at IS NULL
            RETURNING {Columns}
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);

        // 트랜잭션 시작. 같은 connection + 같은 transaction으로 보낸 SQL만 한 묶음이 된다.
        // `await using`: COMMIT하지 않고 이 메서드를 빠져나가면(예외 포함) 자동으로 ROLLBACK된다.
        await using var transaction = await connection.BeginTransactionAsync(ct);

        // 1) 측정 상태 변경
        var updated = await connection.QuerySingleOrDefaultAsync<Measurement>(new CommandDefinition(updateSql, new
        {
            UserId = userId,
            MeasurementId = measurementId,
            FileSizeBytes = fileSizeBytes,
            DurationSec = durationSec,
            Fps = fps,
            Width = width,
            Height = height,
        }, transaction, cancellationToken: ct));

        if (updated is null)
        {
            // 다른 요청이 먼저 처리했다 → 할 일 없음. 바꾼 것이 없으니 그냥 취소한다.
            await transaction.RollbackAsync(ct);
            return null;
        }

        // 2) 분석 작업 등록 (1번과 같은 트랜잭션)
        await connection.ExecuteAsync(new CommandDefinition(EnqueueServiceJobSql, new
        {
            UserId = userId,
            MeasurementId = measurementId,
            HrModelId = hrModelId,
            RrModelId = rrModelId,
        }, transaction, cancellationToken: ct));

        // 3) 둘 다 성공했을 때만 확정
        await transaction.CommitAsync(ct);
        return updated;
    }

    /// <summary>
    /// 본인 측정 목록(최신순). before가 있으면 그 시각보다 오래된 것만.
    /// 다음 페이지가 있는지 알기 위해 limit + 1개를 읽는다(서비스에서 잘라냄).
    ///
    /// 커서(before) 방식: "몇 번째 페이지"가 아니라 "마지막으로 본 시각 이전"을 묻는다.
    /// 스크롤 중에 새 측정이 추가돼도 목록이 밀리거나 중복되지 않고,
    /// 인덱스 ix_measurements_3 (user_id, measured_at DESC)을 그대로 타서 빠르다.
    /// 기준은 측정 시각(measured_at, 2026-11-23): 나중에 저장한 측정도 실제로 잰 자리에 놓인다.
    /// HR·RR 평균은 서비스 작업(SERVICE)이 성공했을 때만 붙는다(LEFT JOIN → 없으면 NULL).
    /// </summary>
    /// from(이상)·to(미만)가 있으면 그 기간만. before(커서)와 to가 둘 다 있으면 둘 다 적용된다.
    public async Task<IReadOnlyList<MeasurementListRow>> ListAsync(
        Guid userId, DateTime? before, DateTime? from, DateTime? to, int take, CancellationToken ct)
    {
        const string sql = """
            SELECT m.measurement_id, m.status, m.duration_sec, m.created_at, m.measured_at,
                   m.context_tags, m.condition_score,
                   hr.mean_value AS hr_mean,
                   rr.mean_value AS rr_mean
              FROM public.measurements m
              LEFT JOIN public.analysis_jobs j
                     ON j.measurement_id = m.measurement_id
                    AND j.purpose = 'SERVICE'
                    AND j.status = 'SUCCEEDED'
              LEFT JOIN public.measurement_summaries hr ON hr.job_id = j.job_id AND hr.signal_type = 'HR'
              LEFT JOIN public.measurement_summaries rr ON rr.job_id = j.job_id AND rr.signal_type = 'RR'
             WHERE m.user_id = @UserId
               AND m.deleted_at IS NULL
               AND (CAST(@Before AS timestamptz) IS NULL OR m.measured_at < @Before)
               AND (CAST(@From   AS timestamptz) IS NULL OR m.measured_at >= @From)
               AND (CAST(@To     AS timestamptz) IS NULL OR m.measured_at < @To)
             ORDER BY m.measured_at DESC
             LIMIT @Take
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<MeasurementListRow>(new CommandDefinition(sql,
            new { UserId = userId, Before = before, From = from, To = to, Take = take }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// 날짜별 HR·RR 평균 (추세 그래프·리포트용). 분석이 끝난(COMPLETED + SERVICE 작업 SUCCEEDED) 측정만 센다.
    ///
    /// 날짜 경계는 사용자의 시간대 기준이다. DB 시각은 UTC라서, 한국 시간 11월 7일 오전 8시 측정이
    /// UTC로는 11월 6일 23시다. 그래서 "AT TIME ZONE 'Asia/Seoul'"로 한국 시각으로 바꾼 뒤 날짜를 자른다.
    /// fromDate·toDate는 그 시간대의 날짜(yyyy-MM-dd)이며 둘 다 포함한다.
    /// </summary>
    public async Task<IReadOnlyList<DailySummaryRow>> GetDailySummaryAsync(
        Guid userId, string fromDate, string toDate, string timeZone, CancellationToken ct)
    {
        // CAST(@FromDate AS date)::timestamp AT TIME ZONE tz : "그 시간대의 그날 0시"를 UTC 시각으로 바꾼다.
        const string sql = """
            SELECT to_char((m.measured_at AT TIME ZONE @TimeZone)::date, 'YYYY-MM-DD') AS date,
                   count(*)::int                   AS measurement_count,
                   round(avg(hr.mean_value), 2)    AS hr_mean,
                   round(avg(rr.mean_value), 2)    AS rr_mean
              FROM public.measurements m
              JOIN public.analysis_jobs j
                ON j.measurement_id = m.measurement_id
               AND j.purpose = 'SERVICE'
               AND j.status = 'SUCCEEDED'
              LEFT JOIN public.measurement_summaries hr ON hr.job_id = j.job_id AND hr.signal_type = 'HR'
              LEFT JOIN public.measurement_summaries rr ON rr.job_id = j.job_id AND rr.signal_type = 'RR'
             WHERE m.user_id = @UserId
               AND m.deleted_at IS NULL
               AND m.status = 'COMPLETED'
               AND m.measured_at >= (CAST(@FromDate AS date))::timestamp AT TIME ZONE @TimeZone
               AND m.measured_at <  (CAST(@ToDate AS date) + 1)::timestamp AT TIME ZONE @TimeZone
             GROUP BY 1
             ORDER BY 1
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<DailySummaryRow>(new CommandDefinition(sql,
            new { UserId = userId, FromDate = fromDate, ToDate = toDate, TimeZone = timeZone }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// 측정을 삭제 요청 상태로 만든다(deleted_at 기록 = 소프트 삭제). 본인 것이 아니거나 이미 삭제됐으면 false.
    /// 같은 트랜잭션에서, 아직 시작 안 한(QUEUED) 분석 작업은 FAILED(MEASUREMENT_DELETED)로 바꿔 작업자가 가져가지 않게 한다.
    /// 이미 실행 중(RUNNING)인 작업은 작업자가 결과 저장 전에 deleted_at을 확인해 저장하지 않는다(설계 규칙).
    /// 영상 파일 삭제는 별도 정리 작업이 deleted_at이 있는 측정을 찾아 처리한다(다음 단계).
    /// </summary>
    public async Task<bool> SoftDeleteAsync(Guid userId, Guid measurementId, CancellationToken ct)
    {
        const string deleteSql = """
            UPDATE public.measurements
               SET deleted_at = now()
             WHERE user_id = @UserId
               AND measurement_id = @MeasurementId
               AND deleted_at IS NULL
            """;
        const string cancelJobsSql = """
            UPDATE public.analysis_jobs
               SET status = 'FAILED',
                   error_code = 'MEASUREMENT_DELETED',
                   finished_at = now()
             WHERE measurement_id = @MeasurementId
               AND status = 'QUEUED'
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);

        var parameters = new { UserId = userId, MeasurementId = measurementId };
        var deleted = await connection.ExecuteAsync(new CommandDefinition(deleteSql, parameters, transaction, cancellationToken: ct));
        if (deleted == 0)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition(cancelJobsSql, parameters, transaction, cancellationToken: ct));
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// 이미 UPLOADED인 측정에 서비스 작업이 없으면 등록한다(있으면 아무것도 안 함).
    /// 이 기능을 넣기 전에 업로드 확인된 측정이나, 작업 등록이 실패했던 측정을 재시도로 복구하기 위한 용도.
    /// 새로 등록했으면 true.
    /// </summary>
    public async Task<bool> EnqueueServiceJobIfMissingAsync(
        Guid userId, Guid measurementId, Guid hrModelId, Guid rrModelId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var inserted = await connection.ExecuteAsync(new CommandDefinition(EnqueueServiceJobSql, new
        {
            UserId = userId,
            MeasurementId = measurementId,
            HrModelId = hrModelId,
            RrModelId = rrModelId,
        }, cancellationToken: ct));
        return inserted > 0;
    }
}
