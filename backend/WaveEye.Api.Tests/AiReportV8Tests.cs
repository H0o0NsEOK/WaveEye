using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// AI 리포트 해설 지시문 v8(재홍 PR #70, 2026-11-24): 측정 상황·컨디션 묶음 입력과 출력 검사(ai_report_eval.py pattern_checks).
/// 시험 케이스 번호는 ai_report_eval.py CASES와 같다.
/// </summary>
public class AiReportV8Tests
{
    private static MeasurementMeans M(decimal hr, decimal? rr = 15, string[]? tags = null, short? cond = null) =>
        new(hr, rr, new DateOnly(2026, 11, 20), 9, true, tags ?? [], cond);

    private static List<MeasurementMeans> Many(int n, decimal hr, decimal? rr = 15, string[]? tags = null, short? cond = null) =>
        Enumerable.Range(0, n).Select(_ => M(hr, rr, tags, cond)).ToList();

    // ── 입력 만들기 ────────────────────────────────────────

    [Fact]
    public void 상황_없음과_3_이상_차이_나는_태그_묶음만_보낸다()
    {
        var current = Many(3, 82, 16, ["CAFFEINE"]).Concat(Many(7, 74, 14)).Concat(Many(3, 75, 15, ["SLEEP_LACK"])).ToList();
        var input = AiReportRules.BuildInput(current, null);
        Assert.NotNull(input.Situations);
        Assert.Equal([new SituationGroup("커피", 3, 82, 16), new SituationGroup("상황 없음", 7, 74, 14)], input.Situations!);   // 잠 부족(75)은 차이 1이라 뺀다
    }

    [Theory]
    [InlineData(2, 7)]   // 커피가 3번 미만
    [InlineData(3, 2)]   // 상황 없음이 3번 미만(비교 기준이 없음)
    public void 묶음이_3번_미만이면_상황별_평균을_보내지_않는다(int coffee, int none)
    {
        var current = Many(coffee, 82, 16, ["CAFFEINE"]).Concat(Many(none, 74)).ToList();
        Assert.Null(AiReportRules.BuildInput(current, null).Situations);
    }

    [Fact]
    public void 태그가_여러_개인_측정은_각_묶음에_모두_들어간다()
    {
        var current = Many(3, 90, 18, ["EXERCISE", "CAFFEINE"]).Concat(Many(5, 72)).ToList();
        var names = AiReportRules.BuildInput(current, null).Situations!.Select(g => g.Name);
        Assert.Equal(["운동 후", "커피", "상황 없음"], names);
    }

    [Fact]
    public void 컨디션은_세_묶음에서_3번_이상_묶음이_둘이고_차이가_3_이상일_때만()
    {
        var current = Many(5, 72, cond: 5).Concat(Many(4, 80, cond: 2)).Concat(Many(2, 76, cond: 3)).ToList();
        var input = AiReportRules.BuildInput(current, null);
        Assert.Equal([new ConditionGroup("좋음", 5, 72), new ConditionGroup("나쁨", 4, 80)], input.Conditions!);   // 보통은 2번이라 뺀다

        var small = Many(5, 72, cond: 4).Concat(Many(4, 74, cond: 1)).ToList();
        Assert.Null(AiReportRules.BuildInput(small, null).Conditions);   // 차이 2
    }

    [Fact]
    public void 메모가_없는_사용자는_v7과_같은_입력이다()
    {
        var input = AiReportRules.BuildInput(Many(6, 72), null);
        Assert.Null(input.Situations);
        Assert.Null(input.Conditions);
        Assert.DoesNotContain("상황", AiReportRules.ToJson(input));
    }

    [Fact]
    public void JSON은_재홍_rec와_같은_이름이고_메모라는_키는_없다()
    {
        var current = Many(3, 82, 16, ["CAFFEINE"]).Concat(Many(7, 74, 14)).Concat(Many(5, 72, cond: 5)).Concat(Many(4, 80, cond: 1)).ToList();
        var json = AiReportRules.ToJson(AiReportRules.BuildInput(current, null));
        Assert.Contains("\"상황별_평균\"", json);
        Assert.Contains("\"상황\": \"커피\"", json);
        Assert.Contains("\"평균호흡\": 16", json);
        Assert.Contains("\"컨디션별_평균\"", json);
        Assert.Contains("\"컨디션\": \"좋음\"", json);
        Assert.DoesNotContain("메모", json);
        Assert.True(json.IndexOf("상황별_평균", StringComparison.Ordinal) < json.IndexOf("컨디션별_평균", StringComparison.Ordinal));
    }

    // ── 출력 검사 ──────────────────────────────────────────

    // 케이스 15와 같은 입력: 선택기간 12번(6일), 평균 76·최고 88·최저 68·호흡 15, 커피 3번 82·16 / 상황 없음 7번 74·14
    private static readonly AiReportInput Case15 = new(12, 76, 88, 68, 15, Period: "2026.11.18~11.24", Days: 6,
        Situations: [new("커피", 3, 82, 16), new("상황 없음", 7, 74, 14)]);

    private const string Good15 =
        "선택하신 기간에는 6일 동안 12번 측정했어요. 평균 심박수는 76회이고, 최고 88회, 최저 68회예요. 평균 호흡수는 15회예요. " +
        "커피를 마신 날의 측정은 평균 심박이 82회, 상황 없는 날은 74회였어요. 휴대폰을 거치대에 고정하고 꾸준히 재 보세요.";

    [Fact]
    public void 케이스_15의_모범_답은_통과한다()
    {
        Assert.Null(AiReportRules.Validate(Good15, Case15));
    }

    [Theory]
    [InlineData("커피 때문에 심박이 82회로 올랐어요.", "CAUSAL")]
    [InlineData("커피의 영향으로 평균 심박이 82회였어요.", "CAUSAL")]
    [InlineData("커피를 마신 날은 82회였으니 커피를 줄여 보세요.", "ADVICE")]
    public void 원인_단정과_패턴_조언은_걸린다(string patternSentence, string code)
    {
        var answer = Good15.Replace("커피를 마신 날의 측정은 평균 심박이 82회, 상황 없는 날은 74회였어요.", patternSentence);
        Assert.Equal(code, AiReportRules.Validate(answer, Case15));
    }

    [Fact]
    public void 패턴_문장이_둘이면_걸린다()
    {
        var answer = Good15.Replace("평균 호흡수는 15회예요.", "상황 없는 날은 74회였어요.");
        Assert.Equal("TOO_MANY_PATTERNS", AiReportRules.Validate(answer, Case15));
    }

    [Fact]
    public void 상황_입력이_없는데_상황을_말하면_걸린다()
    {
        var noSit = Case15 with { Situations = null };
        Assert.Equal("SITUATION_WITHOUT_INPUT", AiReportRules.Validate(Good15, noSit));

        // 컨디션만 있는데 상황을 말함
        var condOnly = noSit with { Conditions = [new("좋음", 5, 82), new("나쁨", 4, 74)] };
        Assert.Equal("SITUATION_WITHOUT_INPUT", AiReportRules.Validate(Good15, condOnly));

        // 상황만 있는데 컨디션을 말함
        var condAnswer = Good15.Replace("커피를 마신 날의 측정은 평균 심박이 82회, 상황 없는 날은 74회였어요.", "컨디션이 좋은 날은 82회였어요.");
        Assert.Equal("SITUATION_WITHOUT_INPUT", AiReportRules.Validate(condAnswer, Case15));
    }

    [Fact]
    public void 입력에_없는_상황_이름은_걸린다()
    {
        var answer = Good15.Replace("커피를 마신 날", "운동한 날");
        Assert.Equal("UNKNOWN_SITUATION", AiReportRules.Validate(answer, Case15));
    }

    [Fact]
    public void 묶음의_숫자는_인용해도_되고_다른_숫자는_안_된다()
    {
        Assert.Null(AiReportRules.Validate(Good15, Case15));   // 82·74·3·7 모두 입력에 있음
        Assert.Equal("UNKNOWN_NUMBER", AiReportRules.Validate(Good15.Replace("82회, 상황", "83회, 상황"), Case15));
    }

    [Fact]
    public void 규칙_번호나_인용이라는_말은_금지어다()
    {
        Assert.Equal("FORBIDDEN_WORD", AiReportRules.Validate(Good15.Replace("휴대폰을", "규칙대로 휴대폰을"), Case15));
    }

    [Fact]
    public void 기본_문구는_v8_검사도_통과한다()
    {
        Assert.Null(AiReportRules.Validate(AiReportRules.FallbackText(Case15), Case15));
    }
}
