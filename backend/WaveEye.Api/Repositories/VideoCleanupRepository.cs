using Dapper;
using Npgsql;
using WaveEye.Api.Models;

namespace WaveEye.Api.Repositories;

/// <summary>영상 삭제 대상 찾기와 video_status 기록. 사용자 요청이 아니라 서버 작업이라 user_id 조건이 없다.</summary>
public class VideoCleanupRepository(NpgsqlDataSource dataSource)
{
    public class Candidate
    {
        public Guid MeasurementId { get; set; }
        public string VideoPath { get; set; } = string.Empty;
    }

    /// <summary>
    /// 오래 방치된 업로드(만든 지 staleHours가 지났는데 아직 CREATED)를 FAILED로 바꾼다.
    /// 앱이 업로드 도중 꺼졌거나 upload-complete를 안 보낸 경우. 바뀐 개수를 돌려준다.
    /// </summary>
    public async Task<int> ExpireStaleUploadsAsync(int staleHours, CancellationToken ct)
    {
        const string sql = $"""
            UPDATE public.measurements
               SET status = '{MeasurementStatuses.Failed}'
             WHERE status = '{MeasurementStatuses.Created}'
               AND created_at < now() - make_interval(hours => @StaleHours)
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition(sql, new { StaleHours = staleHours }, cancellationToken: ct));
    }

    /// <summary>
    /// 영상을 지워야 하는 측정을 오래된 순으로 찾는다. 규칙(설계 문서 "영상 삭제"):
    ///  (A) 사용자가 삭제한 측정 → 바로 삭제
    ///  (B) 분석이 끝난 측정(COMPLETED/FAILED) → 삭제.
    ///      단, 개발용 보관 동의(consent_id)가 있고 아직 철회되지 않았으면 보관.
    ///      아직 끝나지 않은 작업(QUEUED/RUNNING, 예: 모델 비교용)이 있으면 영상이 필요하니 기다린다.
    ///  (C) 업로드 확인 없이 실패 처리된 측정(PENDING) → 혹시 올라간 파일이 있을 수 있으니 삭제 시도
    /// 한 번 지운 영상은 video_status가 DELETED가 되어 다시 뽑히지 않는다.
    /// </summary>
    public async Task<IReadOnlyList<Candidate>> GetCandidatesAsync(int staleHours, int limit, CancellationToken ct)
    {
        const string sql = $"""
            SELECT m.measurement_id, m.video_path
              FROM public.measurements m
              LEFT JOIN public.consent_records c ON c.consent_id = m.consent_id
             WHERE (
                     m.video_status IN ('{VideoStatuses.Stored}', '{VideoStatuses.DeleteFailed}')
                     AND (
                           m.deleted_at IS NOT NULL                                            -- (A)
                        OR (     m.status IN ('{MeasurementStatuses.Completed}', '{MeasurementStatuses.Failed}')  -- (B)
                             AND (m.consent_id IS NULL OR c.withdrawn_at IS NOT NULL)
                             AND NOT EXISTS (SELECT 1 FROM public.analysis_jobs j
                                              WHERE j.measurement_id = m.measurement_id
                                                AND j.status IN ('{JobStatuses.Queued}', '{JobStatuses.Running}')))
                         )
                   )
                OR (                                                                           -- (C)
                     m.video_status = '{VideoStatuses.Pending}'
                     AND (m.status = '{MeasurementStatuses.Failed}' OR m.deleted_at IS NOT NULL)
                     AND m.created_at < now() - make_interval(hours => @StaleHours)
                   )
             ORDER BY m.created_at
             LIMIT @Limit
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<Candidate>(new CommandDefinition(sql,
            new { StaleHours = staleHours, Limit = limit }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>삭제 결과 기록 (DELETED 또는 DELETE_FAILED). 이미 DELETED인 행은 건드리지 않는다.</summary>
    public async Task<int> SetVideoStatusAsync(IReadOnlyCollection<Guid> measurementIds, string videoStatus, CancellationToken ct)
    {
        const string sql = $"""
            UPDATE public.measurements
               SET video_status = @VideoStatus
             WHERE measurement_id = ANY(@Ids)
               AND video_status <> '{VideoStatuses.Deleted}'
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition(sql,
            new { Ids = measurementIds.ToArray(), VideoStatus = videoStatus }, cancellationToken: ct));
    }
}
