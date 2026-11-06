using Dapper;
using Npgsql;
using WaveEye.Api.Models.Entities;

namespace WaveEye.Api.Repositories;

/// <summary>
/// 분석 결과 조회(analysis_jobs, measurement_summaries, analysis_segments).
/// 결과 저장은 작업자 쪽 일이라 여기에는 조회만 있다.
/// </summary>
public class AnalysisResultRepository(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// 본인 측정의 서비스(SERVICE) 작업. 측정당 하나뿐이다(부분 UNIQUE 인덱스 uq_analysis_jobs_1).
    /// measurements와 JOIN해서 user_id를 확인한다 → 남의 측정 ID를 넣어도 null.
    /// </summary>
    public async Task<AnalysisJob?> GetServiceJobAsync(Guid userId, Guid measurementId, CancellationToken ct)
    {
        const string sql = """
            SELECT j.job_id, j.status, j.error_code, j.finished_at
              FROM public.analysis_jobs j
              JOIN public.measurements m ON m.measurement_id = j.measurement_id
             WHERE m.user_id = @UserId
               AND m.measurement_id = @MeasurementId
               AND m.deleted_at IS NULL
               AND j.purpose = 'SERVICE'
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<AnalysisJob>(new CommandDefinition(sql,
            new { UserId = userId, MeasurementId = measurementId }, cancellationToken: ct));
    }

    /// <summary>
    /// 작업 하나의 요약과 구간 결과를 함께 읽는다.
    /// jobId는 반드시 GetServiceJobAsync로 소유권을 확인한 뒤의 값을 넘긴다.
    /// QueryMultiple: SQL 두 개를 한 번에 보내고 결과를 차례로 읽는다(DB 왕복 1번).
    /// </summary>
    public async Task<(IReadOnlyList<MeasurementSummary> Summaries, IReadOnlyList<AnalysisSegment> Segments)>
        GetResultAsync(Guid jobId, CancellationToken ct)
    {
        const string sql = """
            SELECT signal_type, mean_value, valid_count, total_count, valid_ratio
              FROM public.measurement_summaries
             WHERE job_id = @JobId;

            SELECT signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason
              FROM public.analysis_segments
             WHERE job_id = @JobId
             ORDER BY signal_type, start_ms;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var multi = await connection.QueryMultipleAsync(new CommandDefinition(sql,
            new { JobId = jobId }, cancellationToken: ct));

        var summaries = (await multi.ReadAsync<MeasurementSummary>()).AsList();
        var segments = (await multi.ReadAsync<AnalysisSegment>()).AsList();
        return (summaries, segments);
    }
}
