using Microsoft.Extensions.Logging.Abstractions;
using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;
using WaveEye.Api.Repositories;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 운영 현황(관리자 전용): 관리자만 통과하는지, 기간 검사, 분석 서버 상태 판단, 쉬운 말 대응표.
/// 저장소는 null이라 DB까지 가면 테스트가 실패한다 → 관리자가 아니면 DB 조회 전에 막힌다는 것도 함께 확인된다.
/// </summary>
public class AdminTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static AdminService CreateService(string adminUserIds, string publishableKey = "sb_publishable_test") => new(
        repository: null!,
        adminOptions: Microsoft.Extensions.Options.Options.Create(new AdminOptions { UserIds = adminUserIds }),
        supabaseOptions: Microsoft.Extensions.Options.Options.Create(new SupabaseOptions
        {
            Url = "https://example.supabase.co/",
            PublishableKey = publishableKey,
        }),
        aiReportOptions: Microsoft.Extensions.Options.Options.Create(new AiReportOptions()),
        logger: NullLogger<AdminService>.Instance);

    private static readonly OpsServerInfo TestServer = new("3f2a9c1", DateTime.UnixEpoch, "v7");

    /// <summary>테스트용 묶음: 앞의 7개만 주면 AI 해설·최근 측정은 비어 있는 것으로 채운다</summary>
    private static OpsOverviewRepository.Snapshot Snap(
        OpsOverviewRepository.SummaryRow summary,
        IReadOnlyList<OpsOverviewRepository.FailureRow>? failures = null,
        IReadOnlyList<OpsOverviewRepository.HoldRow>? holds = null,
        IReadOnlyList<OpsOverviewRepository.DeviceRow>? devices = null,
        OpsOverviewRepository.VideoRow? videos = null,
        IReadOnlyList<OpsOverviewRepository.ModeRow>? modes = null,
        OpsOverviewRepository.AiRow? ai = null,
        IReadOnlyList<OpsOverviewRepository.AiVersionRow>? aiVersions = null,
        IReadOnlyList<OpsOverviewRepository.RecentRow>? recent = null,
        OpsOverviewRepository.NoteRow? note = null,
        IReadOnlyList<OpsOverviewRepository.NoteCountRow>? noteTags = null,
        IReadOnlyList<OpsOverviewRepository.NoteCountRow>? noteConditions = null) => new(
            summary, new(), failures ?? [], holds ?? [], devices ?? [], videos ?? new(), modes ?? [],
            ai ?? new(), aiVersions ?? [], recent ?? [], note ?? new(), noteTags ?? [], noteConditions ?? []);

    // ── 측정 메모 사용량 (2026-11-25) ────────────────────────

    [Fact]
    public void 메모_사용량은_태그_6개와_컨디션_5단계를_0건까지_모두_준다()
    {
        var usage = AdminService.ToResponse(7, Snap(new(),
            note: new() { Completed = 20, WithNote = 5 },
            noteTags: [new() { Key = "CAFFEINE", Count = 3 }, new() { Key = "RESTED", Count = 2 }],
            noteConditions: [new() { Key = "4", Count = 2 }]), TestServer, 200).NoteUsage;

        Assert.Equal((20, 5, 25), (usage.Completed, usage.WithNote, usage.Percent));
        Assert.Equal(["운동 후", "커피", "잠 부족", "긴장", "식사 후", "편히 쉰 뒤"], usage.Tags.Select(t => t.Label));
        Assert.Equal([0, 3, 0, 0, 0, 2], usage.Tags.Select(t => t.Count));
        Assert.Equal(["아주 나쁨", "나쁨", "보통", "좋음", "아주 좋음"], usage.Conditions.Select(c => c.Label));
        Assert.Equal([0, 0, 0, 2, 0], usage.Conditions.Select(c => c.Count));
    }

    [Fact]
    public void 분석_완료가_없으면_메모_비율은_없음()
    {
        Assert.Null(AdminService.ToResponse(1, Snap(new()), TestServer, 200).NoteUsage.Percent);
    }

    [Fact]
    public void 최근_측정에_메모를_화면_이름으로_보여_주고_지운_측정은_숨긴다()
    {
        var row = Recent(MeasurementStatuses.Completed);
        row.ContextTags = ["TENSE", "CAFFEINE"]; row.ConditionScore = 2;
        var item = AdminService.DescribeRecent(row);
        Assert.Equal(["커피", "긴장"], item.NoteTags);   // 화면 순서
        Assert.Equal("나쁨", item.NoteCondition);

        var deleted = Recent(MeasurementStatuses.Completed, deleted: true);
        deleted.ContextTags = ["CAFFEINE"]; deleted.ConditionScore = 4;
        var hidden = AdminService.DescribeRecent(deleted);
        Assert.Empty(hidden.NoteTags);
        Assert.Null(hidden.NoteCondition);
        // DB에서 읽을 때부터 비운다
        Assert.Contains("CASE WHEN m.deleted THEN ARRAY[]::varchar[] ELSE m.context_tags END AS context_tags",
            TestHelpers.ReadBackendFile("WaveEye.Api/Repositories/OpsOverviewRepository.cs"));
    }

    // ── 관리자 목록 ──────────────────────────────────────────

    [Fact]
    public void 관리자_목록은_쉼표로_구분하고_공백과_틀린_값은_무시한다()
    {
        var options = new AdminOptions { UserIds = $" {AdminId} , not-a-guid,,{OtherId.ToString().ToUpperInvariant()} " };
        var set = options.GetUserIdSet();
        Assert.Equal(2, set.Count);
        Assert.Contains(AdminId, set);
        Assert.Contains(OtherId, set);
    }

    [Fact]
    public void 관리자_목록에_있으면_통과한다()
    {
        CreateService(AdminId.ToString()).EnsureAdmin(AdminId);
    }

    [Fact]
    public void 관리자_목록에_없으면_403_ADMIN_ONLY()
    {
        var ex = Assert.Throws<ApiException>(() => CreateService(AdminId.ToString()).EnsureAdmin(OtherId));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("ADMIN_ONLY", ex.Code);
    }

    [Fact]
    public void 관리자_목록이_비어_있으면_아무도_볼_수_없다()
    {
        var ex = Assert.Throws<ApiException>(() => CreateService("").EnsureAdmin(AdminId));
        Assert.Equal("ADMIN_ONLY", ex.Code);
    }

    [Fact]
    public async Task 관리자가_아니면_DB를_조회하기_전에_막힌다()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            CreateService(AdminId.ToString()).GetOverviewAsync(OtherId, 1, CancellationToken.None));
        Assert.Equal("ADMIN_ONLY", ex.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(32)]
    public async Task 기간이_1에서_31일_밖이면_INVALID_DAYS(int days)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            CreateService(AdminId.ToString()).GetOverviewAsync(AdminId, days, CancellationToken.None));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("INVALID_DAYS", ex.Code);
    }

    [Fact]
    public void 서버_설정_파일에는_관리자_ID를_넣지_않는다()
    {
        // 관리자 ID는 환경 변수(Admin__UserIds)·user-secrets로만 넣는다. 파일에 들어가면 Git에 올라간다.
        var options = TestHelpers.LoadOptions<AdminOptions>(AdminOptions.SectionName);
        Assert.Empty(options.GetUserIdSet());
    }

    // ── 화면 로그인용 공개 정보 ───────────────────────────────

    [Fact]
    public void 로그인_설정은_주소와_공개용_키를_준다()
    {
        var config = CreateService("").GetLoginConfig();
        Assert.Equal("https://example.supabase.co", config.SupabaseUrl); // 끝의 / 는 뗀다
        Assert.Equal("sb_publishable_test", config.SupabaseKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sb_secret_abc")]   // 비밀 키가 잘못 들어가 있어도 절대 내보내지 않는다
    [InlineData("eyJhbGciOi.xxx")]  // 예전 JWT 형식 키(service_role일 수 있음)도 내보내지 않는다
    public void 공개용_키가_아니면_503으로_막는다(string key)
    {
        var ex = Assert.Throws<ApiException>(() => CreateService("", key).GetLoginConfig());
        Assert.Equal(503, ex.StatusCode);
        Assert.Equal("ADMIN_PAGE_NOT_CONFIGURED", ex.Code);
    }

    [Fact]
    public void 서버_설정_파일의_키는_공개용_키다()
    {
        var options = TestHelpers.LoadOptions<SupabaseOptions>(SupabaseOptions.SectionName);
        Assert.True(AdminService.IsPublishableKey(options.PublishableKey));
        Assert.Equal(string.Empty, options.ServiceRoleKey); // 비밀 키 자리는 항상 비어 있어야 한다
    }

    // ── 분석 서버 상태 판단 ───────────────────────────────────

    [Fact]
    public void 분석_중인_측정이_있으면_정상()
    {
        var server = AdminService.DescribeServer(new() { Running = 1, Waiting = 2, OldestWaitingSeconds = 600 });
        Assert.Equal("RUNNING", server.State);
        Assert.Equal("good", server.Level);
    }

    [Fact]
    public void 대기가_3분을_넘으면_꺼져_있는_것으로_본다()
    {
        var server = AdminService.DescribeServer(new() { Waiting = 1, OldestWaitingSeconds = 181 });
        Assert.Equal("LIKELY_OFF", server.State);
        Assert.Equal("warning", server.Level);
        Assert.Equal(4, server.OldestWaitingMinutes); // 181초 = 4분째
    }

    [Fact]
    public void 대기가_3분_이내면_곧_시작()
    {
        var server = AdminService.DescribeServer(new() { Waiting = 1, OldestWaitingSeconds = 180 });
        Assert.Equal("STARTING_SOON", server.State);
    }

    [Fact]
    public void 맡은_시간이_지난_작업만_있으면_도중에_멈춘_것()
    {
        var server = AdminService.DescribeServer(new() { Stuck = 1 });
        Assert.Equal("STUCK", server.State);
        Assert.Equal("warning", server.Level);
    }

    [Fact]
    public void 기다리는_측정이_없으면_알_수_없음()
    {
        var server = AdminService.DescribeServer(new());
        Assert.Equal("IDLE", server.State);
        Assert.Equal("neutral", server.Level);
        Assert.Null(server.OldestWaitingMinutes);
    }

    // ── 숫자 정리 ────────────────────────────────────────────

    [Theory]
    [InlineData(26, 39, 67)]
    [InlineData(1, 3, 33)]
    [InlineData(3, 3, 100)]
    [InlineData(0, 3, 0)]
    public void 비율은_정수_퍼센트로_반올림한다(int part, int total, int expected)
    {
        Assert.Equal(expected, AdminService.Percent(part, total));
    }

    [Fact]
    public void 전체가_0이면_비율은_없음()
    {
        Assert.Null(AdminService.Percent(0, 0));
    }

    [Fact]
    public void 응답에_쉬운_말과_비율이_붙는다()
    {
        var snapshot = Snap(
            new() { Total = 4, Completed = 3, Failed = 1, HrMeasured = 3, RrMeasured = 2, HrValid = 7, HrTotal = 9, RrValid = 4, RrTotal = 9, AvgProcessingSec = 95 },
            failures: [new() { Code = "ANALYSIS_ERROR", Count = 1 }],
            holds: [new() { Code = "ROI_LOST", Hr = 2, Rr = 3 }, new() { Code = "NEW_CODE", Hr = 0, Rr = 2 }],
            devices: [new() { Device = "SM-F711N", Total = 2, Completed = 1, Failed = 1, HrValid = 1, HrTotal = 3, RrValid = 0, RrTotal = 0, AvgFps = 30.0 },
             new() { Device = "SM-S948N", Total = 2, Completed = 2, HrValid = 6, HrTotal = 6, RrValid = 4, RrTotal = 6, AvgFps = 59.94 }],
            videos: new() { Stored = 1, DeleteFailed = 0 });

        var response = AdminService.ToResponse(7, snapshot, TestServer, 200);

        Assert.Equal(7, response.Days);
        Assert.Equal("분석 프로그램 오류", response.Failures[0].Label);
        Assert.Equal("얼굴 인식 부족", response.Segments.Holds[0].Label);
        Assert.Equal("NEW_CODE", response.Segments.Holds[1].Label); // 표에 없는 코드는 코드 그대로 보여 준다
        Assert.Equal(78, response.Segments.HrValidPercent);
        Assert.Equal(44, response.Segments.RrValidPercent);

        var lowFps = response.Devices[0];
        Assert.True(lowFps.LowFps);
        Assert.Equal(30, lowFps.AvgFps);
        Assert.Equal(33, lowFps.HrValidPercent);
        Assert.Null(lowFps.RrValidPercent); // 구간이 없으면 비율도 없음

        Assert.False(response.Devices[1].LowFps);
        Assert.Equal(60, response.Devices[1].AvgFps);
    }

    // ── 분석 방식별 (휴대폰 분석 / 서버 분석) ─────────────────

    [Fact]
    public void 분석_방식은_휴대폰_서버_순서로_두_줄이_나온다()
    {
        var modes = new List<OpsOverviewRepository.ModeRow>
        {
            // DB는 순서를 보장하지 않는다(서버 분석 행이 먼저 와도 화면 순서는 같아야 한다)
            new() { OnDevice = false, Total = 2, Completed = 1, Failed = 1, HrValid = 3, HrTotal = 3, RrValid = 1, RrTotal = 3, AvgProcessingMs = 95_432.6 },
            new() { OnDevice = true, Total = 3, Completed = 3, HrValid = 9, HrTotal = 9, RrValid = 6, RrTotal = 9, AvgProcessingMs = 35.4 },
        };

        var device = AdminService.DescribeMode(modes, onDevice: true);
        var server = AdminService.DescribeMode(modes, onDevice: false);

        Assert.Equal(("DEVICE", "휴대폰 분석", 3, 100, 67, 35), (device.Mode, device.Label, device.Total, device.HrValidPercent, device.RrValidPercent, device.AvgProcessingMs));
        Assert.Equal(("SERVER", "서버 분석", 2, 1, 33, 95_433), (server.Mode, server.Label, server.Total, server.Failed, server.RrValidPercent, server.AvgProcessingMs));
    }

    [Fact]
    public void 측정이_없는_방식은_0건으로_채운다()
    {
        var device = AdminService.DescribeMode([], onDevice: true);

        Assert.Equal("DEVICE", device.Mode);
        Assert.Equal(0, device.Total);
        Assert.Null(device.HrValidPercent);   // 구간이 없으면 비율도 없음
        Assert.Null(device.AvgProcessingMs);  // 완료가 없으면 시간도 없음
    }

    [Fact]
    public void 응답에는_방식별_두_줄과_결과_저장_전_건수가_들어간다()
    {
        var snapshot = Snap(
            new() { Total = 3, Completed = 1, NotUploaded = 1, ResultNotSaved = 1 },
            modes: [new() { OnDevice = true, Total = 2, Completed = 1 }]);

        var response = AdminService.ToResponse(1, snapshot, TestServer, 200);

        Assert.Equal(["DEVICE", "SERVER"], response.Modes.Select(m => m.Mode));
        Assert.Equal(0, response.Modes[1].Total);
        Assert.Equal(1, response.Summary.ResultNotSaved);
        Assert.Equal(1, response.Summary.NotUploaded);
    }

    [Fact]
    public void 휴대폰_분석은_영상_없음_상태로_구분한다()
    {
        // 휴대폰 분석 측정 = video_status NONE(서버 분석은 PENDING → STORED → DELETED 등, NONE이 되지 않는다).
        // 화면용 조회와 SQL Editor용 파일이 같은 기준을 써야 숫자가 맞는다.
        // 저장소 코드는 상수 이름을 그대로 쓰고(문자열 보간), SQL 파일은 값('NONE')을 직접 쓴다
        Assert.Contains("(ms.video_status = '{VideoStatuses.None}') AS on_device", TestHelpers.ReadBackendFile("WaveEye.Api/Repositories/OpsOverviewRepository.cs"));
        Assert.Contains($"(ms.video_status = '{VideoStatuses.None}') AS on_device", TestHelpers.ReadBackendFile("sql/ops_overview.sql"));
        Assert.Equal(AnalysisModes.Device, AdminService.DescribeMode([], onDevice: true).Mode);
    }

    // ── 서버 버전 ────────────────────────────────────────────

    private const string Sha = "c2998ac0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";

    [Fact]
    public void 커밋은_Render_환경_변수를_먼저_쓴다()
    {
        Assert.Equal(Sha, AdminService.FindCommit(Sha, "1.0.0+1111111"));
    }

    [Fact]
    public void Render가_아니면_빌드_버전_정보의_더하기_뒤를_쓴다()
    {
        Assert.Equal(Sha, AdminService.FindCommit(null, $"1.0.0+{Sha}"));
        Assert.Equal(Sha, AdminService.FindCommit("  ", $"1.0.0+{Sha}"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "1.0.0")]                  // Docker 빌드: .git이 없어 커밋이 붙지 않음
    [InlineData("<script>", null)]               // 커밋 모양이 아니면 화면에 내보내지 않는다
    [InlineData(null, "1.0.0+abc")]              // 7자리 미만
    [InlineData(null, "1.0.0+C2998AC0D1")]       // git은 소문자 16진수만 쓴다
    public void 커밋을_알_수_없으면_null(string? render, string? info)
    {
        Assert.Null(AdminService.FindCommit(render, info));
    }

    [Fact]
    public void 응답에_서버_버전과_측정한_사람_수가_들어간다()
    {
        var response = AdminService.ToResponse(1, Snap(new() { Total = 5, Users = 2 }), TestServer, 200);
        Assert.Same(TestServer, response.Server);
        Assert.Equal(2, response.Summary.Users);
    }

    // ── AI 리포트 해설 ───────────────────────────────────────

    [Fact]
    public void AI_해설은_하루_한도와_Claude_해설_비율을_함께_준다()
    {
        var response = AdminService.ToResponse(7,
            Snap(new(),
                ai: new() { TodayCreated = 3, Total = 8, Ai = 7, Fallback = 1, Users = 3 },
                aiVersions: [new() { Version = "v7", Count = 5 }, new() { Version = "v6", Count = 3 }]),
            TestServer, 200);

        var ai = response.AiReport;
        Assert.Equal((3, 200, 8, 7, 1, 88, 3), (ai.TodayCreated, ai.DailyLimitTotal, ai.Total, ai.Ai, ai.Fallback, ai.AiPercent, ai.Users));
        Assert.Equal(["v7", "v6"], ai.Versions.Select(v => v.Version));
    }

    [Fact]
    public void AI_해설이_없으면_비율도_없음()
    {
        var ai = AdminService.ToResponse(1, Snap(new()), TestServer, 200).AiReport;
        Assert.Equal(0, ai.Total);
        Assert.Null(ai.AiPercent);
        Assert.Empty(ai.Versions);
    }

    [Fact]
    public void 서버는_설정의_하루_전체_한도를_보여_준다()
    {
        // 화면의 "오늘 N / 200"이 실제 한도 검사(AiReportService)와 같은 설정값이어야 한다
        var options = TestHelpers.LoadOptions<AiReportOptions>(AiReportOptions.SectionName);
        Assert.Equal(200, options.DailyLimitTotal);
        Assert.Contains("_aiReport.DailyLimitTotal", TestHelpers.ReadBackendFile("WaveEye.Api/Services/AdminService.cs"));
    }

    // ── 최근 측정 ────────────────────────────────────────────

    private static OpsOverviewRepository.RecentRow Recent(string status, bool onDevice = true, bool deleted = false) => new()
    {
        MeasuredAt = DateTime.UnixEpoch, OnDevice = onDevice, Device = "SM-S948N", AppVersion = "0.4.0",
        Status = status, Deleted = deleted,
    };

    [Theory]
    [InlineData(MeasurementStatuses.Completed, true, "COMPLETED", "good", "완료")]
    [InlineData(MeasurementStatuses.Failed, true, "FAILED", "warning", "실패")]
    [InlineData(MeasurementStatuses.Analyzing, false, "ANALYZING", "neutral", "분석 중")]
    [InlineData(MeasurementStatuses.Uploaded, false, "WAITING", "neutral", "분석 대기")]
    [InlineData(MeasurementStatuses.Created, true, "RESULT_NOT_SAVED", "neutral", "결과 저장 전")]
    [InlineData(MeasurementStatuses.Created, false, "NOT_UPLOADED", "neutral", "영상 올리기 전")]
    public void 측정_상태를_쉬운_말로_바꾼다(string status, bool onDevice, string state, string level, string label)
    {
        Assert.Equal((state, level, label), AdminService.DescribeState(Recent(status, onDevice)));
    }

    [Theory]
    [InlineData(MeasurementStatuses.Completed)]
    [InlineData(MeasurementStatuses.Created)]
    public void 사용자가_지운_측정은_상태와_상관없이_삭제로_보인다(string status)
    {
        Assert.Equal("DELETED", AdminService.DescribeState(Recent(status, deleted: true)).State);
    }

    [Fact]
    public void 최근_측정은_값을_소수_첫째_자리로_실패_이유는_쉬운_말로()
    {
        var done = Recent(MeasurementStatuses.Completed);
        done.HrValue = 76.45; done.RrValue = 17.25; done.HrValid = 3; done.HrTotal = 3; done.Fps = 59.94; done.ProcessingMs = 38;
        var item = AdminService.DescribeRecent(done);
        Assert.Equal(("DEVICE", "휴대폰 분석", 76.5, 17.3, 60, (string?)null), (item.Mode, item.ModeLabel, item.Hr, item.Rr, item.Fps, item.Note));

        var failed = Recent(MeasurementStatuses.Failed, onDevice: false);
        failed.FailureCode = "NO_FACE";
        var failedItem = AdminService.DescribeRecent(failed);
        Assert.Equal("SERVER", failedItem.Mode);
        Assert.Equal(OpsLabels.ForFailure("NO_FACE").Name, failedItem.Note);
    }

    [Fact]
    public void 지운_측정의_값은_DB에서_읽을_때부터_비운다()
    {
        var sql = TestHelpers.ReadBackendFile("WaveEye.Api/Repositories/OpsOverviewRepository.cs");
        Assert.Contains("CASE WHEN m.deleted THEN NULL ELSE s.hr_value::float8 END AS hr_value", sql);
        Assert.Contains("CASE WHEN m.deleted THEN NULL ELSE s.rr_value::float8 END AS rr_value", sql);
    }

    [Fact]
    public void 최근_측정에는_누구인지_알_수_있는_항목이_없다()
    {
        string[] banned = ["UserId", "Email", "MeasurementId", "Memo"];
        foreach (var type in new[] { typeof(OpsRecentMeasurement), typeof(OpsOverviewRepository.RecentRow) })
        {
            Assert.DoesNotContain(type.GetProperties(), p => banned.Contains(p.Name));
        }
    }

    // ── 시험 측정 제외 ───────────────────────────────────────

    // 운영 현황은 appVersion이 "숫자.숫자"로 시작하는 측정(= 실제 앱)만 센다.
    private static bool CountedAsApp(string appVersion) =>
        System.Text.RegularExpressions.Regex.IsMatch(appVersion, OpsOverviewRepository.AppVersionPattern);

    [Theory]
    [InlineData("0.3.1")]
    [InlineData("0.3.0")]
    [InlineData("1.0")]
    [InlineData("10.2.3")]
    public void 앱_버전_번호가_있는_측정은_센다(string appVersion)
    {
        Assert.True(CountedAsApp(appVersion));
    }

    [Theory]
    [InlineData("smoke-test")]  // scripts/smoke-test.ps1
    [InlineData("http-test")]   // WaveEye.Api.http
    [InlineData("jobs-test")]   // 2026-11-06 개발 시험
    [InlineData("test")]
    [InlineData("demo-seed")]   // sql/dev_demo_data.sql
    [InlineData("")]            // appVersion이 없음
    [InlineData("0")]
    [InlineData("v0.3.1")]
    public void 시험용_이름은_세지_않는다(string appVersion)
    {
        Assert.False(CountedAsApp(appVersion));
    }

    [Theory]
    [InlineData("scripts/smoke-test.ps1", "appVersion = 'smoke-test'")]
    [InlineData("WaveEye.Api/WaveEye.Api.http", "\"appVersion\": \"http-test\"")]
    public void 시험용_파일은_버전_번호가_아닌_이름을_보낸다(string file, string sent)
    {
        // 점검 스크립트나 .http 파일이 버전 번호처럼 생긴 값을 보내면 운영 현황에 섞인다 → 이 테스트가 알려 준다
        Assert.Contains(sent, TestHelpers.ReadBackendFile(file));
        var version = sent.Split(['\'', '"'], StringSplitOptions.RemoveEmptyEntries)[^1];
        Assert.False(CountedAsApp(version));
    }

    [Fact]
    public void 앱은_버전_번호를_appVersion으로_보낸다()
    {
        // 앱이 보내는 값이 바뀌면 실제 측정까지 운영 현황에서 빠진다 → 앱 코드와 버전 설정을 함께 확인한다
        Assert.Contains("appVersion = AppInfo.Current.VersionString", TestHelpers.ReadBackendFile("../app/Services/ApiClient.cs"));
        var csproj = TestHelpers.ReadBackendFile("../app/WaveEye.csproj");
        var version = System.Text.RegularExpressions.Regex.Match(csproj, "<ApplicationDisplayVersion>([^<]+)</ApplicationDisplayVersion>").Groups[1].Value;
        Assert.True(CountedAsApp(version), $"앱 버전 '{version}'이 운영 현황 규칙에 맞지 않습니다.");
    }

    [Fact]
    public void SQL_파일도_같은_규칙으로_센다()
    {
        Assert.Contains($"~ '{OpsOverviewRepository.AppVersionPattern}'", TestHelpers.ReadBackendFile("sql/ops_overview.sql"));
    }

    // ── 쉬운 말 대응표 ───────────────────────────────────────

    [Theory]
    // 분석 프로그램(엔진)이 내는 실패 코드
    [InlineData("NO_FACE")]
    [InlineData("VIDEO_UNREADABLE")]
    [InlineData("VIDEO_TOO_SHORT")]
    [InlineData("ANALYSIS_ERROR")]
    [InlineData("INVALID_RESULT")]
    // 분석 서버(작업자)·DB 함수가 내는 실패 코드
    [InlineData("VIDEO_NOT_FOUND")]
    [InlineData("DOWNLOAD_FAILED")]
    [InlineData("WORKER_ERROR")]
    [InlineData("LEASE_EXPIRED")]
    [InlineData(OpsLabels.NoUpload)]
    [InlineData(OpsLabels.NoDeviceResult)]
    [InlineData(OpsLabels.Unknown)]
    public void 실패_코드마다_쉬운_말이_있다(string code)
    {
        Assert.True(OpsLabels.HasFailureLabel(code));
        Assert.NotEqual(code, OpsLabels.ForFailure(code).Name);
    }

    [Theory]
    [InlineData("ROI_LOST")]
    [InlineData("LOW_PERIODICITY")]
    [InlineData("OUT_OF_RANGE")]
    [InlineData("ANALYSIS_ERROR")]
    public void 값을_내지_못한_이유마다_쉬운_말이_있다(string code)
    {
        Assert.True(OpsLabels.HasHoldLabel(code));
        Assert.NotEqual(code, OpsLabels.ForHold(code).Name);
    }
}
