using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WaveEye.Api.Clients;
using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Options;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// AI 리포트 해설: 입력 만들기, 출력 검사(재홍 전달서 7번), 재호출·기본 문구 흐름, 설정 값.
/// Claude는 가짜 모델로 바꿔 끼워 실제 API를 부르지 않는다(비용 없음).
/// </summary>
public class AiReportTests
{
    private static MeasurementMeans M(decimal? hr, decimal? rr = null) => new(hr, rr);

    // 전달서 6번 예시와 같은 입력: 6번, 평균 72, 최고 84, 최저 64, 호흡 15, 지난주보다 심박 -2, 호흡 0
    private static readonly AiReportInput Sample = new(6, 72, 84, 64, 15, -2, 0);

    private const string GoodAnswer =
        "이번 주에 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 평균 호흡수는 15회로 지난주와 같고, 심박수는 지난주보다 2 적어요. 앉아서 1분 쉰 뒤 같은 시간에 재 보세요.";

    // ── 입력 만들기 ─────────────────────────────────────

    [Fact]
    public void 평균은_반올림하고_심박이_없는_측정은_세지_않는다()
    {
        var input = AiReportRules.BuildInput([M(70.4m, 14.6m), M(73.6m, 15.4m), M(null, 16m), M(64.5m), M(84.49m, null)], null);
        Assert.Equal(4, input.Count);                // 심박 없는 측정 1개 제외
        Assert.Equal(73, input.HrAvg);               // (70.4+73.6+64.5+84.49)/4 = 73.2 → 73
        Assert.Equal(84, input.HrMax);
        Assert.Equal(65, input.HrMin);               // 64.5 → 65 (0.5는 올림)
        Assert.Equal(15, input.RrAvg);               // (14.6+15.4+16)/3 = 15.3 → 15
        Assert.Null(input.HrDiff);                   // 비교 기간을 주지 않음
    }

    [Fact]
    public void 지난주_대비는_반올림한_평균끼리_뺀다()
    {
        var input = AiReportRules.BuildInput([M(72m, 15m), M(72m, 15m)], [M(74.2m, 15.2m)]);
        Assert.Equal(-2, input.HrDiff);   // 72 - 74
        Assert.Equal(0, input.RrDiff);    // 15 - 15
    }

    [Fact]
    public void 지난주에_기록이_없으면_차이를_넣지_않는다()
    {
        var input = AiReportRules.BuildInput([M(72m, 15m)], []);
        Assert.Null(input.HrDiff);
        Assert.Null(input.RrDiff);
    }

    [Fact]
    public void 입력_JSON은_전달서_형식의_한글_키이고_없는_값은_뺀다()
    {
        var json = AiReportRules.ToJson(new AiReportInput(4, 70, 80, 60, null, null, null));
        Assert.Contains("\"유효측정횟수\": 4", json);
        Assert.Contains("\"평균심박\": 70", json);
        Assert.DoesNotContain("평균호흡", json);
        Assert.DoesNotContain("지난주대비", json);
        Assert.DoesNotContain("\\u", json);   // 한글을 \uXXXX로 바꾸지 않음
        Assert.StartsWith("[기록]\n{", AiReportRules.UserMessage(Sample));
    }

    [Fact]
    public void 같은_기록은_같은_해시_기간이나_숫자가_다르면_다른_해시()
    {
        var a = AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample);
        Assert.Equal(a, AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample));
        Assert.NotEqual(a, AiReportRules.Hash(new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 20), Sample));
        Assert.NotEqual(a, AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample with { HrAvg = 73 }));
        Assert.Equal(64, a.Length);
    }

    [Theory]
    [InlineData(72, 84, 64, 15, false)]
    [InlineData(300, 300, 64, 15, true)]   // 전달서 시험 케이스 "이상값 300"
    [InlineData(72, 84, 64, 2, true)]      // "호흡 2"
    [InlineData(39, 50, 39, 15, true)]
    [InlineData(72, 84, 64, 40, false)]
    public void 범위_밖_값_확인(int avg, int max, int min, int rr, bool expected)
    {
        Assert.Equal(expected, AiReportRules.HasOutOfRange(new AiReportInput(5, avg, max, min, rr, null, null)));
    }

    // ── 출력 검사 ───────────────────────────────────────

    [Fact]
    public void 규칙을_지킨_답변은_통과한다()
    {
        Assert.Null(AiReportRules.Validate(GoodAnswer, Sample));
    }

    [Theory]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 72회로 정상이에요. 최고 84회예요. 같은 시간에 재 보세요.", "FORBIDDEN_WORD")]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 불편하면 병원에 가 보세요.", "FORBIDDEN_WORD")]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 72회로 높은 편이에요. 최고 84회예요. 같은 시간에 재 보세요.", "FORBIDDEN_WORD")]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 75회예요. 최고 84회예요. 같은 시간에 재 보세요.", "UNKNOWN_NUMBER")]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 72회, 평균은 72.5회예요. 최고 84회예요. 같은 시간에 재 보세요.", "UNKNOWN_NUMBER")]
    [InlineData("이번 주에 6번 측정했어요. 최고 84회, 최저 64회예요. 호흡은 15회예요. 같은 시간에 재 보세요.", "NO_AVERAGE")]
    [InlineData("평균 심박수는 72회예요. 같은 시간에 재 보세요.", "SENTENCE_COUNT")]
    [InlineData("6번 쟀어요. 평균 72회예요. 최고 84회예요. 최저 64회예요. 호흡 15회예요.", "SENTENCE_COUNT")]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 같은 시간에 재 보세요", "NO_PERIOD")]
    [InlineData("이번 주에 6번 측정했어요 😊. 평균 심박수는 72회예요. 최고 84회예요. 같은 시간에 재 보세요.", "EMOJI")]
    [InlineData("이번 주에 **6번** 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 같은 시간에 재 보세요.", "MARKDOWN")]
    [InlineData("이번 주 요약이에요.\n- 평균 심박수는 72회예요.\n- 최고 84회예요.\n같은 시간에 재 보세요.", "LIST")]
    [InlineData("  ", "EMPTY")]
    public void 규칙을_어긴_답변은_걸린다(string answer, string reason)
    {
        Assert.Equal(reason, AiReportRules.Validate(answer, Sample));
    }

    [Fact]
    public void 팁의_작은_숫자는_허용하지만_팁이_아닌_작은_숫자는_걸린다()
    {
        Assert.Null(AiReportRules.Validate("이번 주에 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 하루 1번 같은 시간에 재 보세요.", Sample));
        Assert.Equal("UNKNOWN_NUMBER", AiReportRules.Validate("이번 주에 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회, 최저 9회예요. 같은 시간에 재 보세요.", Sample));
    }

    [Theory]
    [InlineData("이번 기간에 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 지난주 비교 기록은 아직 없어요. 같은 시간에 재 보세요.")]   // 2026-11-20 실기기에서 나온 문장
    [InlineData("이번 기간에 6번 측정했어요. 평균 심박수는 72회예요. 지난 주와 비교할 수 없어요. 같은 시간에 재 보세요.")]
    [InlineData("이번 기간에 6번 측정했어요. 평균 심박수는 72회예요. 저번주 기록이 없어요. 같은 시간에 재 보세요.")]
    public void 지난주_차이를_보내지_않았는데_지난주를_말하면_걸린다(string answer)
    {
        var noDiff = Sample with { HrDiff = null, RrDiff = null };
        Assert.Equal("NO_COMPARISON", AiReportRules.Validate(answer, noDiff));
    }

    [Fact]
    public void 지난주_차이를_보냈으면_지난주를_말해도_된다()
    {
        Assert.Null(AiReportRules.Validate(GoodAnswer, Sample));                                     // 둘 다 있음
        Assert.Null(AiReportRules.Validate(
            "이번 주에 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 심박수는 지난주보다 2 적어요. 앉아서 1분 쉰 뒤 재 보세요.",
            Sample with { RrDiff = null }));                                                         // 심박 차이만 있음
        var noDiff = Sample with { HrDiff = null, RrDiff = null };
        Assert.Null(AiReportRules.Validate(
            "이번 기간에 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 평균 호흡수는 15회예요. 같은 시간에 재 보세요.", noDiff));
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(noDiff), noDiff));
    }

    [Fact]
    public void 기본_문구는_검사를_통과하고_판단하는_말이_없다()
    {
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(Sample), Sample));
        var noRr = Sample with { RrAvg = null, RrDiff = null };
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(noRr), noRr));
        Assert.DoesNotContain("평균 호흡", AiReportRules.FallbackText(noRr));
    }

    // ── 재호출·기본 문구 흐름 ──────────────────────────────

    /// <summary>정해진 답변을 차례로 돌려주는 가짜 모델</summary>
    private sealed class FakeModel(params Func<AiModelReply>[] replies) : IAiSummaryModel
    {
        public int Calls { get; private set; }
        public string? LastUser { get; private set; }
        public bool IsConfigured => true;
        public string ModelName => "fake";
        public Task<AiModelReply> GenerateAsync(string system, string user, CancellationToken ct)
        {
            LastUser = user;
            return Task.FromResult(replies[Math.Min(Calls++, replies.Length - 1)]());
        }
    }

    private static Func<AiModelReply> Says(string text, string stop = "end_turn") => () => new AiModelReply(text, stop);

    [Fact]
    public async Task 첫_답변이_통과하면_한_번만_부르고_저장한다()
    {
        var model = new FakeModel(Says(GoodAnswer));
        var r = await AiReportService.GenerateAsync(model, Sample, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(("AI", true, GoodAnswer), (r.Source, r.Store, r.Text));
        Assert.Equal(1, model.Calls);
        Assert.Contains("\"평균심박\": 72", model.LastUser);
    }

    [Fact]
    public async Task 첫_답변이_걸리면_한_번_더_부른다()
    {
        var model = new FakeModel(Says("평균 심박수는 72회로 정상이에요."), Says(GoodAnswer));
        var r = await AiReportService.GenerateAsync(model, Sample, NullLogger.Instance, CancellationToken.None);
        Assert.Equal("AI", r.Source);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task 두_번_모두_걸리면_기본_문구를_저장한다()
    {
        var model = new FakeModel(Says("정상이에요."), Says("이건 거절이에요.", "refusal"));
        var r = await AiReportService.GenerateAsync(model, Sample, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(("FALLBACK", true), (r.Source, r.Store));
        Assert.Equal(AiReportRules.FallbackText(Sample), r.Text);
        Assert.Equal(2, model.Calls);
    }

    [Fact]
    public async Task 호출이_실패하면_기본_문구를_보여_주되_저장하지_않는다()
    {
        var model = new FakeModel(() => throw new HttpRequestException("network"));
        var r = await AiReportService.GenerateAsync(model, Sample, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(("FALLBACK", false), (r.Source, r.Store));
        Assert.Equal(1, model.Calls);
    }

    // ── 기간 검사·설정 ──────────────────────────────────

    [Fact]
    public void 기간_검사()
    {
        Assert.Equal("Asia/Seoul", AiReportService.ValidatePeriod(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), null));
        Assert.Equal("INVALID_PERIOD", Assert.Throws<ApiException>(() => AiReportService.ValidatePeriod(new DateOnly(2026, 11, 21), new DateOnly(2026, 11, 20), null)).Code);
        Assert.Equal("INVALID_PERIOD", Assert.Throws<ApiException>(() => AiReportService.ValidatePeriod(new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 20), null)).Code);
        Assert.Equal("INVALID_TIME_ZONE", Assert.Throws<ApiException>(() => AiReportService.ValidatePeriod(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), "Mars/Base")).Code);
    }

    [Theory]
    [InlineData(4, false, false)]
    [InlineData(5, false, true)]    // 6번째 새 해설부터 막힘
    [InlineData(50, true, false)]   // 관리자(시험용)는 1인 한도 없음
    public void 하루_1인_한도는_관리자에게_적용하지_않는다(int today, bool isAdmin, bool expected)
    {
        Assert.Equal(expected, AiReportService.ExceedsUserLimit(today, 5, isAdmin));
    }

    // ── 고른 날짜(기록 탭 달력에서 하루씩, 2026-11-20) ──────────────

    private static DateOnly D(int day) => new(2026, 11, day);

    [Fact]
    public void 고른_날짜는_정렬하고_중복을_없애며_92개까지()
    {
        Assert.Equal([D(10), D(13), D(17)], AiReportService.ValidateDates([D(17), D(10), D(13), D(10)]));
        var many = Enumerable.Range(0, 93).Select(i => new DateOnly(2026, 1, 1).AddDays(i)).ToList();
        Assert.Equal("INVALID_PERIOD", Assert.Throws<ApiException>(() => AiReportService.ValidateDates(many)).Code);
    }

    [Fact]
    public void 이어진_날짜인지_판별한다()
    {
        Assert.True(AiReportRules.IsContiguous([D(10), D(11), D(12)]));
        Assert.False(AiReportRules.IsContiguous([D(10), D(11), D(13)]));
        Assert.False(AiReportRules.IsContiguous([]));
    }

    [Fact]
    public void 띄엄띄엄_고른_날짜는_같은_숫자여도_기간과_다른_해시()
    {
        var range = AiReportRules.Hash(D(10), D(17), Sample);
        Assert.Equal(range, AiReportRules.Hash(D(10), D(17), Sample, null));   // 이어진 날짜 = 기간과 같은 값(저장된 해설 공유)
        Assert.NotEqual(range, AiReportRules.Hash(D(10), D(17), Sample, "2026-11-10,2026-11-13,2026-11-17"));
    }

    [Fact]
    public void 설정은_전달서와_팀_결정값이고_키는_appsettings에_넣지_않는다()
    {
        var o = TestHelpers.LoadOptions<AiReportOptions>(AiReportOptions.SectionName);
        Assert.Equal(("claude-sonnet-5-5", 400, "v4"), (o.Model, o.MaxTokens, o.PromptVersion));
        Assert.Equal((5, 200, 3), (o.DailyLimitPerUser, o.DailyLimitTotal, o.MinMeasurements));
        Assert.Equal("", TestHelpers.LoadOptions<AnthropicOptions>(AnthropicOptions.SectionName).ApiKey);
    }

    [Fact]
    public void 지시문을_바꾸면_버전도_올려야_한다()
    {
        // 지시문 v4의 지문(SHA-256 앞 16자리). 지시문을 고치면 이 테스트가 실패한다 →
        // appsettings의 AiReport:PromptVersion을 올리고(옛 해설 재사용 방지) 재홍의 시험을 다시 돌린 뒤 이 값을 바꾼다
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AiReportRules.SystemPrompt.ReplaceLineEndings("\n"))))[..16];
        Assert.Equal("v4", TestHelpers.LoadOptions<AiReportOptions>(AiReportOptions.SectionName).PromptVersion);
        Assert.Equal(PromptV4Fingerprint, hash);
    }

    private const string PromptV4Fingerprint = "07E7479042C55281";

    [Fact]
    public void AI_SUMMARY_동의는_선택이고_DB_제약과_같다()
    {
        Assert.True(ConsentPurposes.IsValid("AI_SUMMARY"));
        Assert.DoesNotContain("AI_SUMMARY", ConsentPurposes.Required);
        var sql = TestHelpers.ReadBackendFile("sql/2026-11-20_ai_report.sql");
        foreach (var p in ConsentPurposes.All) Assert.Contains($"'{p}'", sql);
    }
}
