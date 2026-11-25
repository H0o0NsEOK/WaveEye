using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Services;

/// <summary>
/// 운영 현황(관리자 전용)의 업무 규칙: 관리자인지 확인 → 기간 검사 → 집계를 화면용 응답으로 정리.
/// </summary>
public class AdminService(
    OpsOverviewRepository repository,
    IOptions<AdminOptions> adminOptions,
    IOptions<SupabaseOptions> supabaseOptions,
    IOptions<AiReportOptions> aiReportOptions,
    ILogger<AdminService> logger)
{
    public const int MinDays = 1;
    public const int MaxDays = 31;

    /// <summary>분석 대기가 이 시간을 넘으면 "분석 서버가 꺼져 있는 것 같음"으로 본다(분석 서버는 몇 초마다 대기 작업을 확인한다)</summary>
    internal const int LikelyOffAfterSeconds = 180;

    /// <summary>이보다 낮은 촬영 속도(초당 장 수)는 60장을 지원하지 않는 기기로 본다</summary>
    internal const double LowFpsBelow = 40;

    // 설정은 서버가 켜질 때 한 번 읽는다(바꾸려면 환경 변수를 고치고 재시작 → Render는 저장하면 자동 재시작)
    private readonly IReadOnlySet<Guid> _adminIds = adminOptions.Value.GetUserIdSet();
    private readonly SupabaseOptions _supabase = supabaseOptions.Value;
    private readonly AiReportOptions _aiReport = aiReportOptions.Value;

    /// <summary>
    /// 지금 돌고 있는 서버 프로그램의 커밋. 서버가 켜져 있는 동안 바뀌지 않으므로 한 번만 구한다.
    /// Render는 배포한 커밋을 환경 변수 RENDER_GIT_COMMIT으로 넣어 준다. 내 PC에서는 .NET이 빌드할 때
    /// 버전 정보 끝에 "+커밋"을 붙여 두므로 그것을 쓴다(Docker 빌드에는 .git이 없어 붙지 않는다).
    /// </summary>
    private static readonly string? RunningCommit = FindCommit(
        Environment.GetEnvironmentVariable("RENDER_GIT_COMMIT"),
        typeof(AdminService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>서버 프로그램이 시작한 시각(배포하거나 재시작하면 바뀐다)</summary>
    private static readonly DateTime StartedAt = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    /// <summary>
    /// 관리자 목록에 없는 사용자면 403. 목록이 비어 있으면 모두 막힌다.
    /// 로그인(401)과는 다른 단계다: 401 = 누구인지 모름, 403 = 누구인지는 알지만 권한 없음.
    /// </summary>
    public void EnsureAdmin(Guid userId)
    {
        if (_adminIds.Contains(userId))
        {
            return;
        }
        logger.LogWarning("관리자가 아닌 사용자의 운영 현황 요청: {UserId}", userId);
        throw ApiException.Forbidden("ADMIN_ONLY", "관리자만 볼 수 있습니다.");
    }

    /// <summary>
    /// 운영 현황 화면이 Supabase 로그인에 쓰는 공개 정보(주소 + 공개용 키).
    /// 실수로 비밀 키(sb_secret_)가 설정돼 있으면 절대 내보내지 않는다.
    /// </summary>
    public AdminConfigResponse GetLoginConfig()
    {
        var key = _supabase.PublishableKey;
        if (!IsPublishableKey(key))
        {
            logger.LogError("Supabase:PublishableKey가 비어 있거나 공개용 키가 아닙니다. 운영 현황 로그인을 할 수 없습니다.");
            throw ApiException.ServiceUnavailable("ADMIN_PAGE_NOT_CONFIGURED", "운영 현황 화면 설정이 준비되지 않았습니다.");
        }
        return new AdminConfigResponse(_supabase.Url.TrimEnd('/'), key);
    }

    /// <summary>브라우저에 내보내도 되는 키인지. 새 형식(sb_publishable_)만 허용한다.</summary>
    internal static bool IsPublishableKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.StartsWith("sb_publishable_", StringComparison.Ordinal);

    public async Task<OpsOverviewResponse> GetOverviewAsync(Guid userId, int days, CancellationToken ct)
    {
        EnsureAdmin(userId);

        if (days is < MinDays or > MaxDays)
        {
            throw ApiException.BadRequest("INVALID_DAYS", $"days는 {MinDays}~{MaxDays} 사이여야 합니다.");
        }

        var snapshot = await repository.GetAsync(days, ct);
        var server = new OpsServerInfo(RunningCommit, StartedAt, _aiReport.PromptVersion);
        return ToResponse(days, snapshot, server, _aiReport.DailyLimitTotal);
    }

    /// <summary>
    /// 커밋 번호 찾기: Render 환경 변수가 있으면 그것, 없으면 버전 정보의 "+" 뒤(예: 1.0.0+3f2a...).
    /// 16진수 7~40자리가 아니면 커밋이 아닌 것으로 보고 버린다(화면에 엉뚱한 글자가 나가지 않게).
    /// </summary>
    internal static string? FindCommit(string? renderCommit, string? informationalVersion)
    {
        var candidate = renderCommit?.Trim();
        if (string.IsNullOrEmpty(candidate) && informationalVersion is not null)
        {
            var plus = informationalVersion.IndexOf('+');
            candidate = plus >= 0 ? informationalVersion[(plus + 1)..].Trim() : null;
        }
        return candidate is not null && Regex.IsMatch(candidate, "^[0-9a-f]{7,40}$") ? candidate : null;
    }

    /// <summary>DB에서 읽은 숫자를 화면용 응답으로 바꾼다(쉬운 말 붙이기, 비율 계산). DB 없이 테스트할 수 있다.</summary>
    internal static OpsOverviewResponse ToResponse(
        int days, OpsOverviewRepository.Snapshot snapshot, OpsServerInfo server, int aiDailyLimitTotal)
    {
        var s = snapshot.Summary;

        var failures = snapshot.Failures
            .Select(f =>
            {
                var label = OpsLabels.ForFailure(f.Code);
                return new OpsFailureReason(f.Code, label.Name, label.Note, f.Count);
            })
            .ToList();

        var holds = snapshot.Holds
            .Select(h =>
            {
                var label = OpsLabels.ForHold(h.Code);
                return new OpsHoldReason(h.Code, label.Name, label.Note, h.Hr, h.Rr);
            })
            .ToList();

        var devices = snapshot.Devices
            .Select(d => new OpsDevice(
                d.Device, d.Total, d.Completed, d.Failed,
                Percent(d.HrValid, d.HrTotal), Percent(d.RrValid, d.RrTotal),
                d.AvgFps is { } fps ? (int)Math.Round(fps) : null,
                LowFps: d.AvgFps < LowFpsBelow))
            .ToList();

        var ai = snapshot.Ai;
        var aiReport = new OpsAiReport(
            ai.TodayCreated, aiDailyLimitTotal, ai.Total, ai.Ai, ai.Fallback, Percent(ai.Ai, ai.Total), ai.Users, ai.LastCreatedAt,
            snapshot.AiVersions.Select(v => new OpsPromptVersionCount(v.Version, v.Count)).ToList());

        return new OpsOverviewResponse(
            days, s.Since, s.GeneratedAt,
            server,
            new OpsSummary(s.Total, s.Completed, s.Failed, s.Analyzing, s.Waiting, s.NotUploaded, s.ResultNotSaved, s.RemovedEarly,
                s.HrMeasured, s.RrMeasured, s.AvgProcessingSec, s.Users),
            DescribeServer(snapshot.Server),
            failures,
            new OpsSegments(
                s.HrValid, s.HrTotal, Percent(s.HrValid, s.HrTotal),
                s.RrValid, s.RrTotal, Percent(s.RrValid, s.RrTotal),
                holds),
            devices,
            new OpsVideos(snapshot.Videos.Stored, snapshot.Videos.DeleteFailed),
            [DescribeMode(snapshot.Modes, onDevice: true), DescribeMode(snapshot.Modes, onDevice: false)],
            aiReport,
            snapshot.Recent.Select(DescribeRecent).ToList(),
            DescribeNotes(snapshot.Note, snapshot.NoteTags, snapshot.NoteConditions));
    }

    /// <summary>측정 메모 사용량: 태그 6개·컨디션 5단계를 항상 다 보여 준다(DB에 없으면 0건)</summary>
    internal static OpsNoteUsage DescribeNotes(
        OpsOverviewRepository.NoteRow note, IReadOnlyList<OpsOverviewRepository.NoteCountRow> tags, IReadOnlyList<OpsOverviewRepository.NoteCountRow> conditions)
    {
        int Count(IReadOnlyList<OpsOverviewRepository.NoteCountRow> rows, string key) => rows.FirstOrDefault(r => r.Key == key)?.Count ?? 0;
        return new OpsNoteUsage(note.Completed, note.WithNote, Percent(note.WithNote, note.Completed),
            MeasurementNoteRules.Tags.Select(code => new OpsNoteCount(code, MeasurementNoteRules.Label(code), Count(tags, code))).ToList(),
            Enumerable.Range(MeasurementNoteRules.ConditionMin, MeasurementNoteRules.ConditionMax - MeasurementNoteRules.ConditionMin + 1)
                .Select(v => new OpsNoteCount(v.ToString(System.Globalization.CultureInfo.InvariantCulture), MeasurementNoteRules.ConditionLabel(v),
                    Count(conditions, v.ToString(System.Globalization.CultureInfo.InvariantCulture))))
                .ToList());
    }

    /// <summary>최근 측정 1건을 화면용으로: 상태를 쉬운 말로, 실패 이유는 대응표로, 값은 소수 첫째 자리로.</summary>
    internal static OpsRecentMeasurement DescribeRecent(OpsOverviewRepository.RecentRow row)
    {
        var (state, level, label) = DescribeState(row);
        return new OpsRecentMeasurement(
            row.MeasuredAt,
            row.OnDevice ? AnalysisModes.Device : AnalysisModes.Server,
            row.OnDevice ? "휴대폰 분석" : "서버 분석",
            row.Device, row.AppVersion,
            state, level, label,
            row.FailureCode is { } code && !row.Deleted ? OpsLabels.ForFailure(code).Name : null,
            Round1(row.HrValue), Round1(row.RrValue),
            row.HrValid, row.HrTotal, row.RrValid, row.RrTotal,
            row.Fps is { } fps ? (int)Math.Round(fps) : null,
            row.ProcessingMs,
            row.Deleted ? [] : MeasurementNoteRules.Tags.Where(c => row.ContextTags?.Contains(c) == true).Select(MeasurementNoteRules.Label).ToList(),
            !row.Deleted && row.ConditionScore is { } cond ? MeasurementNoteRules.ConditionLabel(cond) : null);
    }

    /// <summary>
    /// 측정 상태 → (코드, 화면 색, 쉬운 말). 사용자가 지운 측정은 분석 상태와 상관없이 "사용자가 삭제"로 보여 준다.
    /// 결과를 기다리는 상태(CREATED)는 분석 방식에 따라 기다리는 것이 다르다: 휴대폰 = 결과, 서버 = 영상.
    /// </summary>
    internal static (string State, string Level, string Label) DescribeState(OpsOverviewRepository.RecentRow row) => row switch
    {
        { Deleted: true } => ("DELETED", "neutral", "사용자가 삭제"),
        { Status: MeasurementStatuses.Completed } => ("COMPLETED", "good", "완료"),
        { Status: MeasurementStatuses.Failed } => ("FAILED", "warning", "실패"),
        { Status: MeasurementStatuses.Analyzing } => ("ANALYZING", "neutral", "분석 중"),
        { Status: MeasurementStatuses.Uploaded } => ("WAITING", "neutral", "분석 대기"),
        { Status: MeasurementStatuses.Created, OnDevice: true } => ("RESULT_NOT_SAVED", "neutral", "결과 저장 전"),
        { Status: MeasurementStatuses.Created } => ("NOT_UPLOADED", "neutral", "영상 올리기 전"),
        _ => (row.Status, "neutral", row.Status),
    };

    private static double? Round1(double? value) =>
        value is { } v ? Math.Round(v, 1, MidpointRounding.AwayFromZero) : null;

    /// <summary>
    /// 분석 방식 한 줄. 그 방식의 측정이 기간 안에 없으면 DB가 행을 주지 않으므로 0건으로 채운다
    /// (화면에 늘 두 줄이 보여야 "휴대폰 분석 0건"인지 "표시 안 됨"인지 헷갈리지 않는다).
    /// </summary>
    internal static OpsAnalysisMode DescribeMode(IReadOnlyList<OpsOverviewRepository.ModeRow> rows, bool onDevice)
    {
        var row = rows.FirstOrDefault(r => r.OnDevice == onDevice) ?? new OpsOverviewRepository.ModeRow { OnDevice = onDevice };
        return new OpsAnalysisMode(
            onDevice ? AnalysisModes.Device : AnalysisModes.Server,
            onDevice ? "휴대폰 분석" : "서버 분석",
            row.Total, row.Completed, row.Failed,
            Percent(row.HrValid, row.HrTotal), Percent(row.RrValid, row.RrTotal),
            row.AvgProcessingMs is { } ms ? (int)Math.Round(ms) : null);
    }

    /// <summary>
    /// 분석 서버가 지금 어떤 상태인지 판단한다. 분석 서버는 "살아 있다"는 신호를 따로 보내지 않으므로
    /// 분석 작업의 상태로 미루어 짐작한다. 그래서 기다리는 측정이 없으면 켜져 있는지 알 수 없다(IDLE).
    /// </summary>
    internal static OpsAnalysisServer DescribeServer(OpsOverviewRepository.ServerRow row)
    {
        int? waitingMinutes = row.OldestWaitingSeconds is { } sec ? (int)Math.Ceiling(sec / 60.0) : null;

        var (state, level, label, message) = row switch
        {
            { Running: > 0 } =>
                ("RUNNING", "good", "분석하는 중", "분석 서버가 정상으로 일하고 있습니다."),
            { Waiting: > 0, OldestWaitingSeconds: > LikelyOffAfterSeconds } =>
                ("LIKELY_OFF", "warning", "꺼져 있는 것 같음",
                 "3분 넘게 아무도 가져가지 않았습니다. Colab에서 \"영상 분석 서버\" 노트북을 실행하세요."),
            { Waiting: > 0 } =>
                ("STARTING_SOON", "good", "곧 분석을 시작할 예정", "대기 3분 이내입니다."),
            { Stuck: > 0 } =>
                ("STUCK", "warning", "분석 도중 멈춤",
                 "분석 서버가 도중에 꺼졌습니다. 다시 실행하면 자동으로 다시 시도합니다."),
            _ =>
                ("IDLE", "neutral", "기다리는 측정 없음",
                 "기다리는 측정이 없을 때는 분석 서버가 켜져 있는지 알 수 없습니다."),
        };

        return new OpsAnalysisServer(state, level, label, message,
            row.Waiting, waitingMinutes, row.Running, row.Stuck, row.LastFinishedAt);
    }

    /// <summary>비율(%)을 정수로. 전체가 0이면 계산할 수 없으므로 null(화면에서는 "-")</summary>
    internal static int? Percent(int part, int total) =>
        total <= 0 ? null : (int)Math.Round(100.0 * part / total, MidpointRounding.AwayFromZero);
}
