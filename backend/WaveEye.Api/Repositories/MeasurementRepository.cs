using Dapper;
using Npgsql;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Entities;

namespace WaveEye.Api.Repositories;

/// <summary>
/// public.measurements 테이블(과 업로드 확인용 storage.objects)의 SQL을 담당한다.
/// 사용자 데이터 쿼리에는 항상 user_id 조건을 넣는다(백엔드는 RLS를 우회하므로).
/// </summary>
public class MeasurementRepository(NpgsqlDataSource dataSource)
{
    private const string Columns = """
        measurement_id, user_id, client_request_id, status, video_path, video_status,
        file_size_bytes, duration_sec, fps, width, height, consent_id, deleted_at, created_at
        """;

    /// <summary>
    /// 측정을 추가한다. 같은 (user_id, client_request_id)가 이미 있으면 아무것도 하지 않고 null을 돌려준다.
    /// ON CONFLICT ... DO NOTHING: UNIQUE 제약에 걸리면 오류 대신 "추가 안 함"으로 처리하는 PostgreSQL 문법.
    /// </summary>
    public async Task<Measurement?> InsertAsync(
        Guid measurementId, Guid userId, Guid clientRequestId, string? captureInfoJson,
        string videoPath, Guid? consentId, CancellationToken ct)
    {
        const string sql = $"""
            INSERT INTO public.measurements
                   (measurement_id, user_id, client_request_id, capture_info, video_path, consent_id)
            VALUES (@MeasurementId, @UserId, @ClientRequestId, CAST(@CaptureInfo AS jsonb), @VideoPath, @ConsentId)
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
            ConsentId = consentId,
        }, cancellationToken: ct));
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
