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
    /// 업로드 확인 결과를 저장하고 상태를 UPLOADED / STORED로 바꾼다.
    /// WHERE status = 'CREATED' 조건 덕분에 동시에 두 번 호출돼도 한 번만 바뀐다. 바뀌지 않았으면 null.
    /// </summary>
    public async Task<Measurement?> MarkUploadedAsync(
        Guid userId, Guid measurementId, long fileSizeBytes,
        decimal durationSec, decimal fps, short width, short height, CancellationToken ct)
    {
        const string sql = $"""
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
        return await connection.QuerySingleOrDefaultAsync<Measurement>(new CommandDefinition(sql, new
        {
            UserId = userId,
            MeasurementId = measurementId,
            FileSizeBytes = fileSizeBytes,
            DurationSec = durationSec,
            Fps = fps,
            Width = width,
            Height = height,
        }, cancellationToken: ct));
    }
}
