using Dapper;
using Npgsql;
using WaveEye.Api.Services;

namespace WaveEye.Api.Repositories;

/// <summary>저장된 해설 한 건(Dapper가 snake_case 열을 속성에 채운다)</summary>
public class AiSummaryRow
{
    public string Summary { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// AI 리포트 해설용 DB 접근. 표 ai_report_summaries는 backend/sql/2026-11-20_ai_report.sql로 만든다.
/// </summary>
public class AiReportRepository(NpgsqlDataSource dataSource)
{
    // 측정마다: 심박·호흡 평균, 측정 시각(사용자 시간대)의 날짜·시, 품질 양호(심박·호흡 구간이 모두 유효)
    private const string MeansColumns = """
        SELECT hr.mean_value AS hr_mean, rr.mean_value AS rr_mean,
               (m.measured_at AT TIME ZONE @TimeZone)::date::timestamp AS local_day,
               extract(hour FROM m.measured_at AT TIME ZONE @TimeZone)::int AS local_hour,
               COALESCE(hr.total_count > 0 AND hr.valid_count = hr.total_count
                        AND rr.total_count > 0 AND rr.valid_count = rr.total_count, false) AS good,
               m.context_tags, m.condition_score
        """;

    /// <summary>
    /// 기간 안 측정마다 심박·호흡 평균(분석이 끝난 측정만: COMPLETED + SERVICE 작업 SUCCEEDED, 삭제 제외).
    /// 날짜 경계는 GetDailySummaryAsync와 같이 사용자 시간대 기준이며 from·to 둘 다 포함한다.
    /// </summary>
    public async Task<IReadOnlyList<MeasurementMeans>> GetMeansAsync(
        Guid userId, DateOnly from, DateOnly to, string timeZone, CancellationToken ct)
    {
        const string sql = MeansColumns + """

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
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<MeansRow>(new CommandDefinition(sql,
            new { UserId = userId, FromDate = from.ToString("yyyy-MM-dd"), ToDate = to.ToString("yyyy-MM-dd"), TimeZone = timeZone },
            cancellationToken: ct));
        return rows.Select(r => r.ToMeans()).ToList();
    }

    /// <summary>고른 날짜(사용자 시간대 기준)의 측정만. 띄엄띄엄 고른 날짜용</summary>
    public async Task<IReadOnlyList<MeasurementMeans>> GetMeansForDatesAsync(
        Guid userId, IReadOnlyList<DateOnly> dates, string timeZone, CancellationToken ct)
    {
        const string sql = MeansColumns + """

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
               AND (m.measured_at AT TIME ZONE @TimeZone)::date = ANY(CAST(@Dates AS date[]))
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<MeansRow>(new CommandDefinition(sql,
            new { UserId = userId, Dates = dates.Select(d => d.ToString("yyyy-MM-dd")).ToArray(), TimeZone = timeZone },
            cancellationToken: ct));
        return rows.Select(r => r.ToMeans()).ToList();
    }

    private sealed class MeansRow
    {
        public decimal? HrMean { get; set; }
        public decimal? RrMean { get; set; }
        public DateTime LocalDay { get; set; }
        public int LocalHour { get; set; }
        public bool Good { get; set; }
        public string[] ContextTags { get; set; } = [];   // 측정 메모(지시문 v8 상황별 평균용)
        public short? ConditionScore { get; set; }

        public MeasurementMeans ToMeans() => new(HrMean, RrMean, DateOnly.FromDateTime(LocalDay), LocalHour, Good, ContextTags ?? [], ConditionScore);
    }

    /// <summary>같은 기록(입력 해시)·같은 지시문 버전으로 만든 해설이 있으면 돌려준다</summary>
    public async Task<AiSummaryRow?> FindAsync(Guid userId, string inputHash, string promptVersion, CancellationToken ct)
    {
        const string sql = """
            SELECT summary, source, created_at
              FROM public.ai_report_summaries
             WHERE user_id = @UserId AND input_hash = @InputHash AND prompt_version = @PromptVersion
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<AiSummaryRow>(new CommandDefinition(sql,
            new { UserId = userId, InputHash = inputHash, PromptVersion = promptVersion }, cancellationToken: ct));
    }

    /// <summary>오늘(한국 시간) 새로 만든 해설 수: 사용자 본인 것과 서비스 전체(하루 한도 검사용)</summary>
    public async Task<(int User, int Total)> CountTodayAsync(Guid userId, CancellationToken ct)
    {
        const string sql = """
            SELECT count(*) FILTER (WHERE user_id = @UserId)::int AS user_count,
                   count(*)::int                                  AS total_count
              FROM public.ai_report_summaries
             WHERE created_at >= date_trunc('day', now() AT TIME ZONE 'Asia/Seoul') AT TIME ZONE 'Asia/Seoul'
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleAsync<(int UserCount, int TotalCount)>(new CommandDefinition(sql,
            new { UserId = userId }, cancellationToken: ct));
        return (row.UserCount, row.TotalCount);
    }

    /// <summary>
    /// 해설 저장. 같은 사용자가 같은 기록으로 동시에 두 번 요청했으면(UNIQUE 충돌) 먼저 저장된 것을 돌려준다.
    /// input은 Claude에 보낸 숫자 JSON 그대로다.
    /// </summary>
    public async Task<AiSummaryRow> InsertAsync(
        Guid userId, DateOnly from, DateOnly to, string inputHash, string inputJson,
        string summary, string source, string model, string promptVersion, CancellationToken ct)
    {
        const string sql = """
            WITH ins AS (
                INSERT INTO public.ai_report_summaries
                       (user_id, period_from, period_to, input_hash, input, summary, source, model, prompt_version)
                VALUES (@UserId, CAST(@From AS date), CAST(@To AS date), @InputHash, CAST(@Input AS jsonb), @Summary, @Source, @Model, @PromptVersion)
                ON CONFLICT (user_id, input_hash, prompt_version) DO NOTHING
                RETURNING summary, source, created_at
            )
            SELECT summary, source, created_at FROM ins
            UNION ALL
            SELECT summary, source, created_at FROM public.ai_report_summaries
             WHERE user_id = @UserId AND input_hash = @InputHash AND prompt_version = @PromptVersion
               AND NOT EXISTS (SELECT 1 FROM ins)
            """;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleAsync<AiSummaryRow>(new CommandDefinition(sql, new
        {
            UserId = userId, From = from.ToString("yyyy-MM-dd"), To = to.ToString("yyyy-MM-dd"),
            InputHash = inputHash, Input = inputJson, Summary = summary, Source = source, Model = model, PromptVersion = promptVersion,
        }, cancellationToken: ct));
    }
}
