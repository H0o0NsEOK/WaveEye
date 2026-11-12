using System.Data;
using Dapper;
using Npgsql;
using WaveEye.Api.Models;
using WaveEye.Api.Options;

namespace WaveEye.Api.Repositories;

/// <summary>
/// 운영 현황 집계(읽기 전용). 관리자 화면용이라 user_id 조건 없이 전체 사용자의 "개수"만 센다.
/// 개인 정보(이메일, 개별 측정값)는 읽지 않는다. 같은 내용을 SQL Editor에서 보는 버전이 sql/ops_overview.sql이다.
/// </summary>
public class OpsOverviewRepository(NpgsqlDataSource dataSource)
{
    // ── DB에서 읽은 행을 담는 그릇(이 저장소 안에서만 쓴다) ─────────────
    public class SummaryRow
    {
        public DateTime Since { get; set; }
        public DateTime GeneratedAt { get; set; }
        public int Total { get; set; }
        public int Completed { get; set; }
        public int Failed { get; set; }
        public int Analyzing { get; set; }
        public int Waiting { get; set; }
        public int NotUploaded { get; set; }
        public int RemovedEarly { get; set; }
        public int? AvgProcessingSec { get; set; }
        public int HrMeasured { get; set; }
        public int RrMeasured { get; set; }
        public int HrValid { get; set; }
        public int HrTotal { get; set; }
        public int RrValid { get; set; }
        public int RrTotal { get; set; }
    }

    public class ServerRow
    {
        public int Waiting { get; set; }
        public int? OldestWaitingSeconds { get; set; }
        public int Running { get; set; }
        public int Stuck { get; set; }
        public DateTime? LastFinishedAt { get; set; }
    }

    public class FailureRow
    {
        public string Code { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class HoldRow
    {
        public string Code { get; set; } = string.Empty;
        public int Hr { get; set; }
        public int Rr { get; set; }
    }

    public class DeviceRow
    {
        public string Device { get; set; } = string.Empty;
        public int Total { get; set; }
        public int Completed { get; set; }
        public int Failed { get; set; }
        public int HrValid { get; set; }
        public int HrTotal { get; set; }
        public int RrValid { get; set; }
        public int RrTotal { get; set; }
        public double? AvgFps { get; set; }
    }

    public class VideoRow
    {
        public int Stored { get; set; }
        public int DeleteFailed { get; set; }
    }

    public record Snapshot(
        SummaryRow Summary, ServerRow Server,
        IReadOnlyList<FailureRow> Failures, IReadOnlyList<HoldRow> Holds,
        IReadOnlyList<DeviceRow> Devices, VideoRow Videos);

    /// <summary>
    /// "실제 앱에서 온 측정"을 가리는 규칙(PostgreSQL 정규식). 앱은 capture_info.appVersion에 버전 번호(예: 0.3.1)를
    /// 보내고, 시험 측정은 글자 이름(smoke-test, http-test, jobs-test, demo-seed)을 쓴다 → 숫자.숫자로 시작하는 것만 센다.
    /// 이름을 하나씩 나열하지 않으므로 시험할 때 새 이름을 써도 저절로 빠진다. sql/ops_overview.sql에도 같은 규칙이 있다.
    /// </summary>
    internal const string AppVersionPattern = @"^[0-9]+\.[0-9]";

    /// <summary>화면에 보여 줄 기기 수 상한(측정이 많은 순)</summary>
    private const int MaxDevices = 30;

    // 아래 조회들이 함께 쓰는 "기간 안의 측정" 정의. WITH로 이름을 붙여 두고 뒤에서 표처럼 쓴다.
    //  period : 한국 시간으로 (일수 - 1)일 전 자정. 1이면 오늘 0시, 7이면 6일 전 0시
    //  m      : 기간 안의 측정(실제 앱에서 온 것만, 데모 데이터 제외) + 앱에 보여 주는 분석 작업(SERVICE) 1개
    //  s      : 분석이 끝난 측정별 심박·호흡 요약(유효 구간 수 / 전체 구간 수)
    private const string Scope = $"""
        WITH period AS (
          SELECT (date_trunc('day', now() AT TIME ZONE 'Asia/Seoul') - make_interval(days => @Days - 1))
                   AT TIME ZONE 'Asia/Seoul' AS since
        ),
        m AS (
          SELECT ms.measurement_id, ms.status, ms.fps,
                 (ms.deleted_at IS NOT NULL
                  AND ms.status IN ('{MeasurementStatuses.Created}', '{MeasurementStatuses.Uploaded}', '{MeasurementStatuses.Analyzing}')) AS removed_early,
                 coalesce(nullif(ms.capture_info->>'device', ''), '(기기 정보 없음)') AS device,
                 j.job_id, j.status AS job_status, j.error_code, j.processing_ms
            FROM public.measurements ms
            LEFT JOIN public.analysis_jobs j
                   ON j.measurement_id = ms.measurement_id AND j.purpose = 'SERVICE'
           WHERE ms.created_at >= (SELECT since FROM period)
             AND coalesce(ms.capture_info->>'demo', 'false') <> 'true'
             AND coalesce(ms.capture_info->>'appVersion', '') ~ @AppVersionPattern
        ),
        s AS (
          SELECT m.measurement_id, m.device,
                 max(x.mean_value) FILTER (WHERE x.signal_type = 'HR') AS hr_value,
                 max(x.mean_value) FILTER (WHERE x.signal_type = 'RR') AS rr_value,
                 coalesce(sum(x.valid_count) FILTER (WHERE x.signal_type = 'HR'), 0) AS hr_valid,
                 coalesce(sum(x.total_count) FILTER (WHERE x.signal_type = 'HR'), 0) AS hr_total,
                 coalesce(sum(x.valid_count) FILTER (WHERE x.signal_type = 'RR'), 0) AS rr_valid,
                 coalesce(sum(x.total_count) FILTER (WHERE x.signal_type = 'RR'), 0) AS rr_total
            FROM m
            JOIN public.measurement_summaries x ON x.job_id = m.job_id
           WHERE m.status = '{MeasurementStatuses.Completed}'
           GROUP BY m.measurement_id, m.device
        )
        """;

    // count(*)는 bigint라서 C#의 int에 맞게 ::int로 바꾼다.
    private static readonly string Sql = $"""
        -- 1) 요약 (한 줄)
        {Scope}
        SELECT (SELECT since FROM period) AS since, now() AS generated_at, a.*, b.*
          FROM (SELECT count(*)::int                                                   AS total,
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Completed}'))::int AS completed,
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Failed}'))::int    AS failed,
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Analyzing}' AND NOT removed_early))::int AS analyzing,
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Uploaded}'  AND NOT removed_early))::int AS waiting,
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Created}'   AND NOT removed_early))::int AS not_uploaded,
                       (count(*) FILTER (WHERE removed_early))::int                    AS removed_early,
                       round(avg(processing_ms) FILTER (WHERE job_status = '{JobStatuses.Succeeded}') / 1000.0)::int AS avg_processing_sec
                  FROM m) a
         CROSS JOIN
               (SELECT (count(*) FILTER (WHERE hr_value IS NOT NULL))::int AS hr_measured,
                       (count(*) FILTER (WHERE rr_value IS NOT NULL))::int AS rr_measured,
                       coalesce(sum(hr_valid), 0)::int AS hr_valid, coalesce(sum(hr_total), 0)::int AS hr_total,
                       coalesce(sum(rr_valid), 0)::int AS rr_valid, coalesce(sum(rr_total), 0)::int AS rr_total
                  FROM s) b;

        -- 2) 분석 서버의 지금 상태 (기간과 무관, 삭제된 측정의 작업은 제외)
        --    stuck: RUNNING인데 lease(맡은 시간)가 지남 = 분석 서버가 도중에 꺼졌다는 뜻
        SELECT (count(*) FILTER (WHERE j.status = '{JobStatuses.Queued}'))::int                                   AS waiting,
               extract(epoch FROM now() - min(j.created_at) FILTER (WHERE j.status = '{JobStatuses.Queued}'))::int AS oldest_waiting_seconds,
               (count(*) FILTER (WHERE j.status = '{JobStatuses.Running}' AND j.lease_expires_at >= now()))::int  AS running,
               (count(*) FILTER (WHERE j.status = '{JobStatuses.Running}' AND j.lease_expires_at <  now()))::int  AS stuck,
               (SELECT max(finished_at) FROM public.analysis_jobs WHERE status = '{JobStatuses.Succeeded}')       AS last_finished_at
          FROM public.analysis_jobs j
          JOIN public.measurements ms ON ms.measurement_id = j.measurement_id
         WHERE j.status IN ('{JobStatuses.Queued}', '{JobStatuses.Running}') AND ms.deleted_at IS NULL;

        -- 3) 분석 실패 이유 (1의 failed와 합계가 같다). 분석 작업이 없는 실패 = 영상을 올리지 않음
        {Scope}
        SELECT CASE WHEN job_id IS NULL THEN '{OpsLabels.NoUpload}' ELSE coalesce(error_code, '{OpsLabels.Unknown}') END AS code,
               count(*)::int AS count
          FROM m
         WHERE status = '{MeasurementStatuses.Failed}'
         GROUP BY 1
         ORDER BY 2 DESC, 1;

        -- 4) 값을 내지 못한 구간(HOLD)과 이유
        {Scope}
        SELECT coalesce(g.hold_reason, '{OpsLabels.Unknown}') AS code,
               (count(*) FILTER (WHERE g.signal_type = 'HR'))::int AS hr,
               (count(*) FILTER (WHERE g.signal_type = 'RR'))::int AS rr
          FROM m
          JOIN public.analysis_segments g ON g.job_id = m.job_id
         WHERE g.status = 'HOLD'
         GROUP BY 1
         ORDER BY count(*) DESC, 1;

        -- 5) 기기별
        {Scope}
        SELECT m.device,
               count(*)::int AS total,
               (count(*) FILTER (WHERE m.status = '{MeasurementStatuses.Completed}'))::int AS completed,
               (count(*) FILTER (WHERE m.status = '{MeasurementStatuses.Failed}'))::int    AS failed,
               coalesce(sum(s.hr_valid), 0)::int AS hr_valid, coalesce(sum(s.hr_total), 0)::int AS hr_total,
               coalesce(sum(s.rr_valid), 0)::int AS rr_valid, coalesce(sum(s.rr_total), 0)::int AS rr_total,
               avg(m.fps)::float8 AS avg_fps
          FROM m
          LEFT JOIN s ON s.measurement_id = m.measurement_id
         GROUP BY m.device
         ORDER BY count(*) DESC, m.device
         LIMIT {MaxDevices};

        -- 6) 영상 정리 (지금, 전체)
        SELECT (SELECT count(*) FROM storage.objects WHERE bucket_id = '{MeasurementOptions.Bucket}')::int AS stored,
               (SELECT count(*) FROM public.measurements WHERE video_status = '{VideoStatuses.DeleteFailed}')::int AS delete_failed;
        """;

    /// <summary>
    /// 최근 days일(오늘 포함, 한국 시간)의 운영 현황을 읽는다.
    /// 조회 6개를 한 번에 보내고(QueryMultiple), 트랜잭션으로 묶어 "같은 순간"의 숫자를 읽는다
    /// (RepeatableRead: 조회 도중 새 측정이 들어와도 앞뒤 숫자의 합계가 어긋나지 않는다).
    /// 데이터를 바꾸지 않으므로 끝나면 그냥 닫는다(커밋할 것이 없다).
    /// </summary>
    public async Task<Snapshot> GetAsync(int days, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        await using var multi = await connection.QueryMultipleAsync(new CommandDefinition(
            Sql, new { Days = days, AppVersionPattern }, transaction, cancellationToken: ct));

        var summary = await multi.ReadSingleAsync<SummaryRow>();
        var server = await multi.ReadSingleAsync<ServerRow>();
        var failures = (await multi.ReadAsync<FailureRow>()).AsList();
        var holds = (await multi.ReadAsync<HoldRow>()).AsList();
        var devices = (await multi.ReadAsync<DeviceRow>()).AsList();
        var videos = await multi.ReadSingleAsync<VideoRow>();

        return new Snapshot(summary, server, failures, holds, devices, videos);
    }
}
