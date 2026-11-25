using System.Data;
using Dapper;
using Npgsql;
using WaveEye.Api.Models;
using WaveEye.Api.Options;

namespace WaveEye.Api.Repositories;

/// <summary>
/// 운영 현황 집계(읽기 전용). 관리자 화면용이라 user_id 조건 없이 전체 사용자를 센다.
/// 누가 측정했는지 알 수 있는 정보(이메일, 사용자 ID)와 AI 해설 글은 읽지 않는다. 개별 측정값은 "최근 측정" 목록에만 쓴다.
/// 1)~7)을 SQL Editor에서 보는 버전이 sql/ops_overview.sql이다.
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
        public int ResultNotSaved { get; set; }
        public int RemovedEarly { get; set; }
        public int? AvgProcessingSec { get; set; }
        public int Users { get; set; }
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

    /// <summary>분석 방식별(휴대폰 분석 / 서버 분석) 집계. 기간 안에 그 방식의 측정이 없으면 행이 없다.</summary>
    public class ModeRow
    {
        public bool OnDevice { get; set; }
        public int Total { get; set; }
        public int Completed { get; set; }
        public int Failed { get; set; }
        public int HrValid { get; set; }
        public int HrTotal { get; set; }
        public int RrValid { get; set; }
        public int RrTotal { get; set; }
        public double? AvgProcessingMs { get; set; }
    }

    /// <summary>AI 리포트 해설 개수(해설 내용은 읽지 않는다). 기간 안 + 그중 오늘(한국 시간)</summary>
    public class AiRow
    {
        public int TodayCreated { get; set; }
        public int Total { get; set; }
        public int Ai { get; set; }
        public int Fallback { get; set; }
        public int Users { get; set; }
        public DateTime? LastCreatedAt { get; set; }
    }

    public class AiVersionRow
    {
        public string Version { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    /// <summary>
    /// 최근 측정 1건. 누가 측정했는지(사용자 ID·이메일)는 읽지 않는다.
    /// 사용자가 지운 측정은 DB에서 값을 읽을 때부터 비운다(HrValue·RrValue = null).
    /// </summary>
    public class RecentRow
    {
        public DateTime MeasuredAt { get; set; }
        public bool OnDevice { get; set; }
        public string Device { get; set; } = string.Empty;
        public string? AppVersion { get; set; }
        public string Status { get; set; } = string.Empty;
        public bool Deleted { get; set; }
        public string? FailureCode { get; set; }
        public double? HrValue { get; set; }
        public double? RrValue { get; set; }
        public int HrValid { get; set; }
        public int HrTotal { get; set; }
        public int RrValid { get; set; }
        public int RrTotal { get; set; }
        public double? Fps { get; set; }
        public int? ProcessingMs { get; set; }
        public string[] ContextTags { get; set; } = [];   // 측정 메모(지운 측정은 비움)
        public short? ConditionScore { get; set; }
    }

    /// <summary>측정 메모 사용량(기간 안 분석이 끝난 측정, 지운 측정 제외)</summary>
    public class NoteRow
    {
        public int Completed { get; set; }
        public int WithNote { get; set; }
    }

    /// <summary>태그 코드 또는 컨디션 값별 개수</summary>
    public class NoteCountRow
    {
        public string Key { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public record Snapshot(
        SummaryRow Summary, ServerRow Server,
        IReadOnlyList<FailureRow> Failures, IReadOnlyList<HoldRow> Holds,
        IReadOnlyList<DeviceRow> Devices, VideoRow Videos,
        IReadOnlyList<ModeRow> Modes,
        AiRow Ai, IReadOnlyList<AiVersionRow> AiVersions,
        IReadOnlyList<RecentRow> Recent,
        NoteRow Note, IReadOnlyList<NoteCountRow> NoteTags, IReadOnlyList<NoteCountRow> NoteConditions);

    /// <summary>
    /// "실제 앱에서 온 측정"을 가리는 규칙(PostgreSQL 정규식). 앱은 capture_info.appVersion에 버전 번호(예: 0.3.1)를
    /// 보내고, 시험 측정은 글자 이름(smoke-test, http-test, jobs-test, demo-seed)을 쓴다 → 숫자.숫자로 시작하는 것만 센다.
    /// 이름을 하나씩 나열하지 않으므로 시험할 때 새 이름을 써도 저절로 빠진다. sql/ops_overview.sql에도 같은 규칙이 있다.
    /// </summary>
    internal const string AppVersionPattern = @"^[0-9]+\.[0-9]";

    /// <summary>화면에 보여 줄 기기 수 상한(측정이 많은 순)</summary>
    private const int MaxDevices = 30;

    /// <summary>최근 측정 목록에 보여 줄 건수(최신순)</summary>
    internal const int MaxRecent = 10;

    // period : 한국 시간으로 (일수 - 1)일 전 자정. 1이면 오늘 0시, 7이면 6일 전 0시
    private const string Period = """
        period AS (
          SELECT (date_trunc('day', now() AT TIME ZONE 'Asia/Seoul') - make_interval(days => @Days - 1))
                   AT TIME ZONE 'Asia/Seoul' AS since
        )
        """;

    // 아래 조회들이 함께 쓰는 "기간 안의 측정" 정의. WITH로 이름을 붙여 두고 뒤에서 표처럼 쓴다.
    //  m      : 기간 안의 측정(실제 앱에서 온 것만, 데모 데이터 제외) + 앱에 보여 주는 분석 작업(SERVICE) 1개
    //           on_device = 휴대폰 분석 측정(영상 없음, video_status NONE). 그 밖은 영상을 올리는 서버 분석
    //           user_id는 "측정한 사람 수"를 세는 데만 쓴다(화면에 내보내지 않음)
    //  s      : 분석이 끝난 측정별 심박·호흡 요약(유효 구간 수 / 전체 구간 수)
    private const string Scope = $"""
        WITH {Period},
        m AS (
          SELECT ms.measurement_id, ms.user_id, ms.status, ms.fps, ms.created_at, ms.measured_at,
                 ms.context_tags, ms.condition_score,
                 (ms.deleted_at IS NOT NULL) AS deleted,
                 nullif(ms.capture_info->>'appVersion', '') AS app_version,
                 (ms.video_status = '{VideoStatuses.None}') AS on_device,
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
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Created}'   AND NOT removed_early AND NOT on_device))::int AS not_uploaded,
                       (count(*) FILTER (WHERE status = '{MeasurementStatuses.Created}'   AND NOT removed_early AND on_device))::int     AS result_not_saved,
                       (count(*) FILTER (WHERE removed_early))::int                    AS removed_early,
                       -- 서버 분석만(휴대폰 계산 0.04초와 섞이면 Colab 분석 시간을 알 수 없다). 휴대폰 쪽은 7) 방식별에 따로 있다
                       round(avg(processing_ms) FILTER (WHERE job_status = '{JobStatuses.Succeeded}' AND NOT on_device) / 1000.0)::int AS avg_processing_sec,
                       count(DISTINCT user_id)::int                                    AS users
                  FROM m) a
         CROSS JOIN
               (SELECT (count(*) FILTER (WHERE hr_value IS NOT NULL))::int AS hr_measured,
                       (count(*) FILTER (WHERE rr_value IS NOT NULL))::int AS rr_measured,
                       coalesce(sum(hr_valid), 0)::int AS hr_valid, coalesce(sum(hr_total), 0)::int AS hr_total,
                       coalesce(sum(rr_valid), 0)::int AS rr_valid, coalesce(sum(rr_total), 0)::int AS rr_total
                  FROM s) b;

        -- 2) 분석 서버의 지금 상태 (기간과 무관, 삭제된 측정의 작업은 제외)
        --    stuck: RUNNING인데 lease(맡은 시간)가 지남 = 분석 서버가 도중에 꺼졌다는 뜻
        --    휴대폰 분석 측정은 저장될 때 이미 완료(SUCCEEDED)라서 대기·분석 중에는 끼지 않는다.
        --    마지막 완료 시각만 휴대폰 분석을 빼야 한다(안 빼면 Colab이 방금 일한 것처럼 보인다).
        SELECT (count(*) FILTER (WHERE j.status = '{JobStatuses.Queued}'))::int                                   AS waiting,
               extract(epoch FROM now() - min(j.created_at) FILTER (WHERE j.status = '{JobStatuses.Queued}'))::int AS oldest_waiting_seconds,
               (count(*) FILTER (WHERE j.status = '{JobStatuses.Running}' AND j.lease_expires_at >= now()))::int  AS running,
               (count(*) FILTER (WHERE j.status = '{JobStatuses.Running}' AND j.lease_expires_at <  now()))::int  AS stuck,
               (SELECT max(dj.finished_at)
                  FROM public.analysis_jobs dj
                  JOIN public.measurements dm ON dm.measurement_id = dj.measurement_id
                 WHERE dj.status = '{JobStatuses.Succeeded}' AND dm.video_status <> '{VideoStatuses.None}')     AS last_finished_at
          FROM public.analysis_jobs j
          JOIN public.measurements ms ON ms.measurement_id = j.measurement_id
         WHERE j.status IN ('{JobStatuses.Queued}', '{JobStatuses.Running}') AND ms.deleted_at IS NULL;

        -- 3) 분석 실패 이유 (1의 failed와 합계가 같다). 분석 작업이 없는 실패 = 24시간 동안 영상(서버 분석)·결과(휴대폰 분석)가 오지 않음
        {Scope}
        SELECT CASE WHEN job_id IS NULL AND on_device THEN '{OpsLabels.NoDeviceResult}'
                    WHEN job_id IS NULL THEN '{OpsLabels.NoUpload}'
                    ELSE coalesce(error_code, '{OpsLabels.Unknown}') END AS code,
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

        -- 7) 분석 방식별 (휴대폰 분석 / 서버 분석). 처리 시간: 휴대폰 = 휴대폰이 계산한 시간, 서버 = Colab 분석 시간
        {Scope}
        SELECT m.on_device,
               count(*)::int AS total,
               (count(*) FILTER (WHERE m.status = '{MeasurementStatuses.Completed}'))::int AS completed,
               (count(*) FILTER (WHERE m.status = '{MeasurementStatuses.Failed}'))::int    AS failed,
               coalesce(sum(s.hr_valid), 0)::int AS hr_valid, coalesce(sum(s.hr_total), 0)::int AS hr_total,
               coalesce(sum(s.rr_valid), 0)::int AS rr_valid, coalesce(sum(s.rr_total), 0)::int AS rr_total,
               (avg(m.processing_ms) FILTER (WHERE m.job_status = '{JobStatuses.Succeeded}'))::float8 AS avg_processing_ms
          FROM m
          LEFT JOIN s ON s.measurement_id = m.measurement_id
         GROUP BY m.on_device;

        -- 8) AI 리포트 해설 개수(기간 안, 그중 오늘). 해설 글은 읽지 않는다.
        --    하루 한도도 같은 테이블을 세므로(AiReportRepository.CountTodayAsync) today_created가 한도와 비교할 숫자다
        WITH {Period},
        today AS (SELECT date_trunc('day', now() AT TIME ZONE 'Asia/Seoul') AT TIME ZONE 'Asia/Seoul' AS since)
        SELECT (count(*) FILTER (WHERE a.created_at >= (SELECT since FROM today)))::int AS today_created,
               count(*)::int                                          AS total,
               (count(*) FILTER (WHERE a.source = 'AI'))::int         AS ai,
               (count(*) FILTER (WHERE a.source = 'FALLBACK'))::int   AS fallback,
               count(DISTINCT a.user_id)::int                         AS users,
               max(a.created_at)                                      AS last_created_at
          FROM public.ai_report_summaries a
         WHERE a.created_at >= (SELECT since FROM period);

        -- 9) AI 리포트 해설: 지시문 버전별 개수(최근에 쓴 버전부터)
        WITH {Period}
        SELECT a.prompt_version AS version, count(*)::int AS count
          FROM public.ai_report_summaries a
         WHERE a.created_at >= (SELECT since FROM period)
         GROUP BY a.prompt_version
         ORDER BY max(a.created_at) DESC;

        -- 10) 최근 측정 (기간 안, 서버가 받은 순서로 최신 {MaxRecent}건). 사용자 ID·이메일은 읽지 않는다.
        --     사용자가 지운 측정은 값을 비운다(지운 기록의 숫자는 관리자에게도 보이지 않게)
        {Scope}
        SELECT m.measured_at, m.on_device, m.device, m.app_version, m.status, m.deleted,
               CASE WHEN m.status <> '{MeasurementStatuses.Failed}' THEN NULL
                    WHEN m.job_id IS NULL AND m.on_device THEN '{OpsLabels.NoDeviceResult}'
                    WHEN m.job_id IS NULL THEN '{OpsLabels.NoUpload}'
                    ELSE coalesce(m.error_code, '{OpsLabels.Unknown}') END AS failure_code,
               CASE WHEN m.deleted THEN NULL ELSE s.hr_value::float8 END AS hr_value,
               CASE WHEN m.deleted THEN NULL ELSE s.rr_value::float8 END AS rr_value,
               coalesce(s.hr_valid, 0)::int AS hr_valid, coalesce(s.hr_total, 0)::int AS hr_total,
               coalesce(s.rr_valid, 0)::int AS rr_valid, coalesce(s.rr_total, 0)::int AS rr_total,
               m.fps::float8 AS fps,
               CASE WHEN m.job_status = '{JobStatuses.Succeeded}' THEN m.processing_ms::int END AS processing_ms,
               CASE WHEN m.deleted THEN ARRAY[]::varchar[] ELSE m.context_tags END AS context_tags,
               CASE WHEN m.deleted THEN NULL ELSE m.condition_score END AS condition_score
          FROM m
          LEFT JOIN s ON s.measurement_id = m.measurement_id
         ORDER BY m.created_at DESC
         LIMIT {MaxRecent};

        -- 11) 측정 메모 사용량(2026-11-25): 기간 안 분석이 끝난 측정 중 태그나 컨디션을 남긴 측정(지운 측정 제외)
        {Scope}
        SELECT (count(*))::int AS completed,
               (count(*) FILTER (WHERE cardinality(context_tags) > 0 OR condition_score IS NOT NULL))::int AS with_note
          FROM m
         WHERE status = '{MeasurementStatuses.Completed}' AND NOT deleted;

        -- 12) 측정 메모: 태그별 개수
        {Scope}
        SELECT t.tag::text AS key, count(*)::int AS count
          FROM m, unnest(m.context_tags) AS t(tag)
         WHERE m.status = '{MeasurementStatuses.Completed}' AND NOT m.deleted
         GROUP BY t.tag;

        -- 13) 측정 메모: 컨디션별 개수
        {Scope}
        SELECT condition_score::text AS key, count(*)::int AS count
          FROM m
         WHERE status = '{MeasurementStatuses.Completed}' AND NOT deleted AND condition_score IS NOT NULL
         GROUP BY condition_score;
        """;

    /// <summary>
    /// 최근 days일(오늘 포함, 한국 시간)의 운영 현황을 읽는다.
    /// 조회 13개를 한 번에 보내고(QueryMultiple), 트랜잭션으로 묶어 "같은 순간"의 숫자를 읽는다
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
        var modes = (await multi.ReadAsync<ModeRow>()).AsList();
        var ai = await multi.ReadSingleAsync<AiRow>();
        var aiVersions = (await multi.ReadAsync<AiVersionRow>()).AsList();
        var recent = (await multi.ReadAsync<RecentRow>()).AsList();
        var note = await multi.ReadSingleAsync<NoteRow>();
        var noteTags = (await multi.ReadAsync<NoteCountRow>()).AsList();
        var noteConditions = (await multi.ReadAsync<NoteCountRow>()).AsList();

        return new Snapshot(summary, server, failures, holds, devices, videos, modes, ai, aiVersions, recent, note, noteTags, noteConditions);
    }
}
