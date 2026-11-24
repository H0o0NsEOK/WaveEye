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
/// AI 리포트 해설(지시문 v7): 입력 만들기, 출력 검사(재홍 ai_report_eval.py), 재호출·기본 문구 흐름, 설정 값.
/// Claude는 가짜 모델로 바꿔 끼워 실제 API를 부르지 않는다(비용 없음).
/// </summary>
public class AiReportTests
{
    private static MeasurementMeans M(decimal? hr, decimal? rr = null, int day = 0, int? hour = null, bool? good = null) =>
        new(hr, rr, day == 0 ? null : new DateOnly(2026, 11, day), hour, good);

    // 재홍 ai_report_eval.py 케이스 1과 같은 입력: 선택기간 2026.11.10~11.14, 6번(4일), 평균 72, 최고 84, 최저 64, 호흡 15,
    // 직전 같은 기간보다 심박 -2, 호흡 0
    private static readonly AiReportInput Sample = new(6, 72, 84, 64, 15, -2, 0,
        PeriodKinds.Selected, "2026.11.10~11.14", Days: 4, CompareBasis: CompareBases.PreviousSame);

    private const string GoodAnswer =
        "선택하신 기간에는 4일 동안 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 평균 호흡수는 15회예요. 직전 같은 기간보다 심박수는 2 적고, 호흡수는 같아요. 4일 동안 꾸준히 재 주셨어요.";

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
        Assert.Null(input.CompareBasis);
        Assert.Null(input.Days);                     // 날짜 정보가 없으면 키째 뺀다
        Assert.Null(input.GoodCount);
    }

    [Fact]
    public void 비교는_반올림한_평균끼리_빼고_비교_기간에_3번_이상일_때만()
    {
        var prev = new[] { M(74.2m, 15.2m), M(74.2m, 15.2m), M(74.2m, 15.2m) };
        var input = AiReportRules.BuildInput([M(72m, 15m), M(72m, 15m)], prev, compareBasis: CompareBases.PreviousSame);
        Assert.Equal((-2, 0, CompareBases.PreviousSame), (input.HrDiff, input.RrDiff, input.CompareBasis));

        // 비교 기간 측정이 2번뿐이면 비교 세 항목을 모두 뺀다(전달서 10장 권장)
        var few = AiReportRules.BuildInput([M(72m, 15m)], prev[..2], compareBasis: CompareBases.PreviousSame);
        Assert.Equal((null, null, null), (few.HrDiff, few.RrDiff, few.CompareBasis));
        Assert.DoesNotContain("비교", AiReportRules.ToJson(few));
    }

    [Fact]
    public void 측정_일수_품질_양호_횟수_시간대별_평균()
    {
        var input = AiReportRules.BuildInput(
        [
            M(70m, 14m, day: 10, hour: 7, good: true), M(80m, 15m, day: 10, hour: 20, good: true),
            M(72m, 16m, day: 11, hour: 8, good: false), M(84m, 15m, day: 13, hour: 21, good: true),
        ], null);
        Assert.Equal(3, input.Days);                 // 10·11·13일
        Assert.Equal(3, input.GoodCount);
        Assert.Equal(new Dictionary<string, int> { ["아침"] = 71, ["저녁"] = 82 }, input.HourlyHr);

        // 측정이 한 시간대뿐이면 시간대별 평균을 보내지 않는다(평균 심박과 같아 의미 없음)
        Assert.Null(AiReportRules.BuildInput([M(70m, day: 10, hour: 7), M(74m, day: 11, hour: 9)], null).HourlyHr);
    }

    [Theory]
    [InlineData(4, "아침"), InlineData(5, "아침"), InlineData(10, "아침"), InlineData(11, "낮"),
     InlineData(16, "낮"), InlineData(17, "저녁"), InlineData(22, "저녁"), InlineData(23, "밤"), InlineData(0, "밤")]
    public void 시간대_나누기(int hour, string expected)
    {
        if (hour == 4) expected = "밤";   // 4시는 밤(아침은 5시부터)
        Assert.Equal(expected, AiReportRules.TimeOfDay(hour));
    }

    [Fact]
    public void 기간_문자열은_전달서_형식()
    {
        Assert.Equal("2026.11.10~11.14", AiReportRules.FormatPeriod(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 14)));
        Assert.Equal("2026.12.28~2027.01.03", AiReportRules.FormatPeriod(new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 3)));
        Assert.Equal("2026.11.10", AiReportRules.FormatPeriod(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 10)));
    }

    [Fact]
    public void 입력_JSON은_전달서_v6_형식의_한글_키이고_없는_값은_뺀다()
    {
        var json = AiReportRules.ToJson(new AiReportInput(4, 70, 80, 60, null));
        Assert.StartsWith("{\n  \"기간종류\": \"선택기간\",\n  \"유효측정횟수\": 4", json.ReplaceLineEndings("\n"));
        Assert.Contains("\"평균심박\": 70", json);
        Assert.DoesNotContain("평균호흡", json);
        Assert.DoesNotContain("비교", json);
        Assert.DoesNotContain("지난주", json);
        Assert.DoesNotContain("\\u", json);   // 한글을 \uXXXX로 바꾸지 않음

        var full = AiReportRules.ToJson(Sample with { GoodCount = 6, HourlyHr = new Dictionary<string, int> { ["아침"] = 76, ["저녁"] = 84 } });
        string[] order = ["기간종류", "유효측정횟수", "기간", "측정일수", "품질양호횟수", "평균심박", "최고심박", "최저심박", "평균호흡",
                          "비교기준", "비교_심박차이", "비교_호흡차이", "시간대별_평균심박"];   // ai_report_eval.py rec()와 같은 순서
        var positions = order.Select(k => full.IndexOf($"\"{k}\"", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
        Assert.Contains("\"비교기준\": \"직전 같은 기간\"", full);
        Assert.Contains("\"아침\": 76", full);
        Assert.StartsWith("[기록]\n{", AiReportRules.UserMessage(Sample));
    }

    [Fact]
    public void 같은_기록은_같은_해시_기간이나_숫자가_다르면_다른_해시()
    {
        var a = AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample);
        Assert.Equal(a, AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample));
        Assert.NotEqual(a, AiReportRules.Hash(new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 20), Sample));
        Assert.NotEqual(a, AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample with { HrAvg = 73 }));
        Assert.NotEqual(a, AiReportRules.Hash(new DateOnly(2026, 11, 14), new DateOnly(2026, 11, 20), Sample with { Kind = PeriodKinds.WholeMonth }));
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
        Assert.Equal(expected, AiReportRules.HasOutOfRange(new AiReportInput(5, avg, max, min, rr)));
    }

    // ── 이번 달 전체·비교 기간 ─────────────────────────────

    [Fact]
    public void 이번_달_전체는_1일부터_같은_달_안일_때만()
    {
        Assert.True(AiReportService.IsWholeMonth(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 20), true));
        Assert.False(AiReportService.IsWholeMonth(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 20), false));   // 앱이 이번 달 전체로 고르지 않음
        Assert.False(AiReportService.IsWholeMonth(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 20), true));    // 1일부터가 아님
        Assert.False(AiReportService.IsWholeMonth(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 3), true));     // 달이 넘어감
    }

    [Fact]
    public void 비교_기간은_직전_같은_길이_또는_지난달_전체()
    {
        Assert.Equal((new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 9), CompareBases.PreviousSame),
            AiReportService.ComparePeriod(new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 14), PeriodKinds.Selected));   // 5일 → 바로 앞 5일
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), CompareBases.LastMonth),
            AiReportService.ComparePeriod(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 20), PeriodKinds.WholeMonth));
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), CompareBases.LastMonth),
            AiReportService.ComparePeriod(new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 9), PeriodKinds.WholeMonth));
    }

    // ── 출력 검사 (ai_report_eval.py check와 같은 규칙) ────────────────

    [Fact]
    public void 규칙을_지킨_답변은_통과한다()
    {
        Assert.Null(AiReportRules.Validate(GoodAnswer, Sample));
    }

    private const string P = "선택하신 기간에는 6번 측정했어요. ";

    [Theory]
    [InlineData(P + "평균 심박수는 72회로 정상이에요. 최고 84회예요. 꾸준히 재 보세요.", "FORBIDDEN_WORD")]
    [InlineData(P + "평균 심박수는 72회예요. 최고 84회예요. 불편하면 병원에 가 보세요.", "FORBIDDEN_WORD")]
    [InlineData(P + "평균 심박수는 72회로 높은 편이에요. 최고 84회예요. 꾸준히 재 보세요.", "FORBIDDEN_WORD")]
    [InlineData(P + "평균 심박수는 72회예요. 측정이 고르게 이어졌어요. 꾸준히 재 보세요.", "FORBIDDEN_WORD")]             // 입력에 없는 분포 추측
    [InlineData(P + "평균 심박수는 72회예요. 비교 기록은 아직 없어요. 꾸준히 재 보세요.", "FORBIDDEN_WORD")]
    [InlineData(P + "평균 심박수는 72회예요. 최고 84회예요. 같은 시간에 앉아서 재 보세요.", "FORBIDDEN_WORD")]            // 정해진 팁 문장
    [InlineData(P + "평균 심박수는 75회예요. 최고 84회예요. 꾸준히 재 보세요.", "UNKNOWN_NUMBER")]
    [InlineData(P + "평균 심박수는 72회, 평균은 72.5회예요. 최고 84회예요. 꾸준히 재 보세요.", "UNKNOWN_NUMBER")]
    [InlineData(P + "평균 심박수는 72회예요. 최고 84회예요. 하루 1번 재 보세요.", "UNKNOWN_NUMBER")]                        // 팁 숫자도 입력에 있어야 함(v6)
    [InlineData(P + "최고 84회, 최저 64회예요. 호흡은 15회예요. 꾸준히 재 보세요.", "NO_AVERAGE")]
    [InlineData("평균 심박수는 72회예요. 꾸준히 재 보세요.", "SENTENCE_COUNT")]
    [InlineData("6번 쟀어요. 평균 72회예요. 최고 84회예요. 최저 64회예요. 호흡 15회예요. 꾸준히 재 보세요.", "SENTENCE_COUNT")]
    [InlineData(P + "평균 심박수는 72회예요. 최고 84회예요. 꾸준히 재 보세요", "NO_PERIOD")]
    [InlineData(P + "평균 심박수는 72회예요. 최고 84회예요. 최고 84회예요. 꾸준히 재 보세요.", "REPEATED")]
    [InlineData(P + "평균 심박수는 72회예요. 최고 84회, 최저 64회예요. 평균 호흡수는 15회예요.", "NO_TIP")]
    [InlineData("이번 주에 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 꾸준히 재 보세요.", "PERIOD_WORD")]
    [InlineData("이번 달에 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 꾸준히 재 보세요.", "PERIOD_WORD")]         // 선택기간인데 "이번 달"
    [InlineData(P + "평균 심박수는 72회예요. 지난달보다 2 적어요. 꾸준히 재 보세요.", "PERIOD_WORD")]                        // 비교기준은 직전 같은 기간
    [InlineData(P + "평균 심박수는 72회예요 😊. 최고 84회예요. 꾸준히 재 보세요.", "EMOJI")]
    [InlineData(P + "평균 심박수는 **72회**예요. 최고 84회예요. 꾸준히 재 보세요.", "MARKDOWN")]
    [InlineData("요약이에요.\n- 평균 심박수는 72회예요.\n- 최고 84회예요.\n꾸준히 재 보세요.", "LIST")]
    [InlineData("  ", "EMPTY")]
    public void 규칙을_어긴_답변은_걸린다(string answer, string reason)
    {
        Assert.Equal(reason, AiReportRules.Validate(answer, Sample));
    }

    [Theory]
    [InlineData("선택하신 기간에는 6번 측정했어요. 평균 심박수는 72회예요. 이전보다 2 적어요. 꾸준히 재 보세요.")]
    [InlineData("선택하신 기간에는 6번 측정했어요. 평균 심박수는 72회예요. 앞 기간보다 조금 많아요. 꾸준히 재 보세요.")]
    public void 비교_값이_없는데_비교하면_걸린다(string answer)
    {
        Assert.Equal("NO_COMPARISON", AiReportRules.Validate(answer, Sample with { HrDiff = null, RrDiff = null, CompareBasis = null }));
    }

    [Theory]
    // 2026-11-23 실기기(v6)에서 나온 문장: 얼굴·가슴을 찍는 앱인데 손가락 안내
    [InlineData("선택하신 기간에는 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 측정할 때 손가락을 가만히 두면 양호한 기록을 늘릴 수 있어요.")]
    [InlineData("선택하신 기간에는 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 렌즈에 얼굴을 맞추고 재 보세요.")]
    [InlineData("선택하신 기간에는 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 휴대폰을 손으로 들지 말고 재 보세요.")]
    public void v7_손가락_측정_안내는_걸린다(string answer)
    {
        Assert.Equal("FORBIDDEN_WORD", AiReportRules.Validate(answer, Sample));
    }

    [Fact]
    public void 휴대폰_고정_팁은_통과하고_v8부터는_일수보다도_비교로_본다()
    {
        var noCompare = Sample with { HrDiff = null, RrDiff = null, CompareBasis = null };
        Assert.Null(AiReportRules.Validate(
            "선택하신 기간에는 4일 동안 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 휴대폰을 거치대나 바닥에 고정하고 재 보세요.", noCompare));
        // v7에서는 "측정 일수보다 많아요"를 비교로 보지 않았지만, v8(재홍 PR #70)에서 예외를 없앴다
        Assert.Equal("NO_COMPARISON", AiReportRules.Validate(
            "선택하신 기간에는 4일 동안 6번 측정했어요. 측정 횟수가 측정 일수보다 많아요. 평균 심박수는 72회예요. 휴대폰을 바닥에 두고 꾸준히 재 보세요.", noCompare));
    }

    [Fact]
    public void 지난주_비교_기록이_없다는_말은_어떤_경우에도_걸린다()
    {
        // 2026-11-20 실기기(지시문 v4)에서 나온 문장. v6에서는 "지난주"(입력에 없는 기간)와 "비교 기록"(금지 표현) 둘 다로 막힌다
        var answer = "선택하신 기간에는 6번 측정했어요. 평균 심박수는 72회이고, 최고 84회, 최저 64회예요. 지난주 비교 기록은 아직 없어요. 꾸준히 재 보세요.";
        Assert.NotNull(AiReportRules.Validate(answer, Sample with { HrDiff = null, RrDiff = null, CompareBasis = null }));
        Assert.NotNull(AiReportRules.Validate(answer, Sample));
    }

    [Fact]
    public void 이번_달_전체는_이번_달이라고_말하고_지난달과_비교할_수_있다()
    {
        // ai_report_eval.py 케이스 12: 이번달전체, 지난달 비교 + 시간대별 평균
        var month = new AiReportInput(40, 81, 99, 66, 17, 2, 3, PeriodKinds.WholeMonth, "2026.11.01~11.20", Days: 12, GoodCount: 38,
            CompareBasis: CompareBases.LastMonth, HourlyHr: new Dictionary<string, int> { ["아침"] = 76, ["저녁"] = 84 });
        Assert.Null(AiReportRules.Validate(
            "이번 달에는 12일 동안 40번 측정했어요. 평균 심박수는 81회이고, 최고 99회, 최저 66회예요. 평균 호흡수는 17회로 지난달보다 3 많고, 심박수는 2 많아요. 아침 평균은 76회, 저녁 평균은 84회예요. 38번이 품질 양호였으니 저녁에도 재 보세요.",
            month));
        Assert.Equal("PERIOD_WORD", AiReportRules.Validate(
            "선택하신 기간에는 40번 측정했어요. 평균 심박수는 81회예요. 최고 99회예요. 꾸준히 재 보세요.", month));
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(month), month));
        Assert.StartsWith("이번 달에", AiReportRules.FallbackText(month));
    }

    [Fact]
    public void 기간_문자열의_숫자는_인용해도_된다()
    {
        Assert.Null(AiReportRules.Validate(
            "11월 10일부터 14일까지 6번 측정했어요. 평균 심박수는 72회예요. 최고 84회예요. 4일 동안 꾸준히 재 주셨어요.", Sample));
        // 2026-11-23 실제 호출: 기간을 그대로 인용하면 "2026.11"·"11.14"가 소수로 읽힌다
        Assert.Null(AiReportRules.Validate(
            "선택하신 기간(2026.11.10~11.14)에는 4일 동안 6번 측정하셨어요. 평균 심박수는 72회, 평균 호흡수는 15회이고, 심박수는 최고 84회, 최저 64회였어요. 직전 같은 기간보다 평균 심박수는 2회 적고, 평균 호흡수는 같아요. 측정하신 날이 4일이니, 다음에도 하루 한 번 정도 꾸준히 이어 가 보세요.",
            Sample));
    }

    [Fact]
    public void 기본_문구는_검사를_통과하고_판단하는_말이_없다()
    {
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(Sample), Sample));
        var noRr = Sample with { RrAvg = null, RrDiff = null };
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(noRr), noRr));
        Assert.DoesNotContain("평균 호흡", AiReportRules.FallbackText(noRr));
        Assert.StartsWith("선택하신 기간에", AiReportRules.FallbackText(Sample));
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
    public void 빠진_날에_기록이_없으면_이어서_고른_것으로_본다()
    {
        // 2026-11-23 실기기: 기록이 있는 19·20·23일만 고름(19~23일 전체도 22건) → 이어진 기간처럼 14~18일과 비교
        Assert.True(AiReportService.GapsAreEmpty(22, 22));
        // 21일에 기록 3건이 있는데 고르지 않음 → 띄엄띄엄 고른 날짜(그 측정은 빼고 해설, 비교 없음)
        Assert.False(AiReportService.GapsAreEmpty(22, 25));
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
        Assert.Equal(("claude-sonnet-5-5", 1000, "v8"), (o.Model, o.MaxTokens, o.PromptVersion));
        Assert.Equal((5, 200, 3), (o.DailyLimitPerUser, o.DailyLimitTotal, o.MinMeasurements));
        Assert.Equal("", TestHelpers.LoadOptions<AnthropicOptions>(AnthropicOptions.SectionName).ApiKey);
    }

    [Fact]
    public void 지시문을_바꾸면_버전도_올려야_한다()
    {
        // 지시문 v8의 지문(SHA-256 앞 16자리). 지시문을 고치면 이 테스트가 실패한다 →
        // appsettings의 AiReport:PromptVersion을 올리고(옛 해설 재사용 방지) 재홍의 시험을 다시 돌린 뒤 이 값을 바꾼다
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AiReportRules.SystemPrompt.ReplaceLineEndings("\n"))))[..16];
        Assert.Equal("v8", TestHelpers.LoadOptions<AiReportOptions>(AiReportOptions.SectionName).PromptVersion);
        Assert.Equal(PromptV8Fingerprint, hash);
    }

    private const string PromptV8Fingerprint = "7300A693E9AC179F";   // = ai_report_eval.py SYSTEM_PROMPT(v8, PR #70)의 지문(2026-11-24 확인)

    [Fact]
    public void 지시문은_재홍_파이썬_파일과_글자까지_같다()
    {
        // 백엔드는 지시문을 ai_report_eval.py의 SYSTEM_PROMPT에서 그대로 가져다 쓴다(복사본을 따로 고치지 않는다)
        var py = TestHelpers.ReadBackendFile("../ai/report/ai_report_eval.py").ReplaceLineEndings("\n");
        var start = py.IndexOf("SYSTEM_PROMPT = \"\"\"", StringComparison.Ordinal) + "SYSTEM_PROMPT = \"\"\"".Length;
        var end = py.IndexOf("\"\"\"", start, StringComparison.Ordinal);
        Assert.Equal(py[start..end], AiReportRules.SystemPrompt.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AI_SUMMARY_동의는_선택이고_DB_제약과_같다()
    {
        Assert.True(ConsentPurposes.IsValid("AI_SUMMARY"));
        Assert.DoesNotContain("AI_SUMMARY", ConsentPurposes.Required);
        var sql = TestHelpers.ReadBackendFile("sql/2026-11-20_ai_report.sql");
        foreach (var p in ConsentPurposes.All) Assert.Contains($"'{p}'", sql);
    }
}
