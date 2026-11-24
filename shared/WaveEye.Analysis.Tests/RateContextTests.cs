namespace WaveEye.Analysis.Tests;

/// <summary>결과 뒤 "나의 평소와 비교" + 일반 참고 범위 조언(RateContext, 2026-11-24).</summary>
public class RateContextTests
{
    private static readonly DateTime Now = new(2026, 11, 24, 21, 0, 0);

    private static List<RateHistoryItem> Days(params (double? hr, double? rr)[] values) =>
        values.Select((v, i) => new RateHistoryItem(Now.AddDays(-(i + 1)), v.hr, v.rr)).ToList();

    // 심박 70~74, 호흡 14~16 → 평소 심박 72, 호흡 15
    private static readonly List<RateHistoryItem> Usual = Days((70, 14), (71, 15), (72, 15), (73, 16), (74, 15), (72, 14));

    [Fact]
    public void 평소_범위는_가운데_값과_가운데_절반이고_너무_좁으면_최소_폭을_둔다()
    {
        var c = RateContext.Evaluate(Now, 72, true, 15, true, Usual);
        Assert.Equal((72, 69, 75), (c.Hr.Usual, c.Hr.UsualLow, c.Hr.UsualHigh));   // 가운데 절반 71~73보다 최소 ±3이 넓다
        Assert.Equal((15, 14, 16), (c.Rr.Usual, c.Rr.UsualLow, c.Rr.UsualHigh));
        Assert.Equal(6, c.Hr.HistoryCount);
        Assert.Equal(UsualCompare.Similar, c.Hr.Compare);
        Assert.Null(c.Hr.Comment);
        Assert.Null(c.SafetyNote);
    }

    [Theory]
    [InlineData(81, UsualCompare.Higher)]
    [InlineData(75.4, UsualCompare.Similar)]   // 화면에 75로 보이면 평소 범위 안
    [InlineData(75.5, UsualCompare.Higher)]    // 76으로 보이면 위
    [InlineData(66, UsualCompare.Lower)]
    public void 화면에_보이는_정수로_평소와_비교한다(double hr, UsualCompare expected)
    {
        Assert.Equal(expected, RateContext.Evaluate(Now, hr, true, null, true, Usual).Hr.Compare);
    }

    [Fact]
    public void 평소보다_높으면_흔한_이유를_한_줄_알려_준다()
    {
        var c = RateContext.Evaluate(Now, 85, true, 15, true, Usual);
        Assert.Equal(UsualCompare.Higher, c.Hr.Compare);
        Assert.Equal(TypicalCompare.Within, c.Hr.Typical);
        Assert.StartsWith("평소보다 심박이 높아요", c.Hr.Comment);
        Assert.Null(c.SafetyNote);   // 참고 범위 안이면 상담 문구는 없다
    }

    [Fact]
    public void 기록이_3번_미만이면_평소와_비교하지_않는다()
    {
        var c = RateContext.Evaluate(Now, 72, true, 15, true, Usual.Take(2));
        Assert.Equal(UsualCompare.NotEnough, c.Hr.Compare);
        Assert.Equal(2, c.Hr.HistoryCount);
        Assert.Null(c.Hr.Usual);
        Assert.Equal(72, c.Hr.Value);   // 값과 참고 범위 판단은 그대로

        Assert.Equal(UsualCompare.Similar, RateContext.Evaluate(Now, 72, true, 15, true, Usual.Take(3)).Hr.Compare);   // 3번이면 비교
    }

    [Fact]
    public void 기준은_최근_7일_3번_이상()
    {
        Assert.Equal((7, 3), (RateContext.WindowDays, RateContext.MinHistory));   // 2026-11-24 사용자 결정
    }

    [Fact]
    public void 최근_7일_전_기록과_이번_측정_이후_기록은_쓰지_않는다()
    {
        var history = new List<RateHistoryItem>(Usual)
        {
            new(Now.AddDays(-8), 120, 25),    // 7일보다 오래됨
            new(Now, 120, 25),                // 이번 측정 자신
            new(Now.AddHours(1), 120, 25),    // 기록 상세에서 볼 때 그 뒤의 기록
        };
        var c = RateContext.Evaluate(Now, 72, true, 15, true, history);
        Assert.Equal(6, c.Hr.HistoryCount);
        Assert.Equal(72, c.Hr.Usual);
    }

    [Fact]
    public void 값이_없는_기록은_그_신호_비교에서_뺀다()
    {
        var history = Days((70, null), (71, null), (72, null), (73, null), (74, null));
        var c = RateContext.Evaluate(Now, 72, true, 15, true, history);
        Assert.Equal(5, c.Hr.HistoryCount);
        Assert.Equal(UsualCompare.Similar, c.Hr.Compare);
        Assert.Equal(0, c.Rr.HistoryCount);
        Assert.Equal(UsualCompare.NotEnough, c.Rr.Compare);
    }

    [Theory]
    [InlineData(105, TypicalCompare.Above, "일반적인 안정 시 심박(분당 60~100회)보다 높게")]
    [InlineData(100.4, TypicalCompare.Within, null)]
    [InlineData(55, TypicalCompare.Below, "일반적인 안정 시 심박(분당 60~100회)보다 낮게")]
    public void 심박이_일반_참고_범위_밖이면_조언과_상담_문구를_보여_준다(double hr, TypicalCompare typical, string? comment)
    {
        var c = RateContext.Evaluate(Now, hr, true, 15, true, []);
        Assert.Equal(typical, c.Hr.Typical);
        if (comment is null) { Assert.Null(c.Hr.Comment); Assert.Null(c.SafetyNote); }
        else { Assert.StartsWith(comment, c.Hr.Comment); Assert.Equal(RateContext.SafetyText, c.SafetyNote); }
    }

    [Theory]
    [InlineData(23, TypicalCompare.Above)]
    [InlineData(10, TypicalCompare.Below)]
    [InlineData(12, TypicalCompare.Within)]
    [InlineData(20, TypicalCompare.Within)]
    public void 호흡_참고_범위는_분당_12에서_20회(double rr, TypicalCompare expected)
    {
        Assert.Equal(expected, RateContext.Evaluate(Now, 72, true, rr, true, []).Rr.Typical);
    }

    [Fact]
    public void 참고_범위_밖이면_평소보다_높다는_말보다_범위_설명이_먼저다()
    {
        var c = RateContext.Evaluate(Now, 110, true, 15, true, Usual);
        Assert.Equal(UsualCompare.Higher, c.Hr.Compare);
        Assert.StartsWith("일반적인 안정 시 심박", c.Hr.Comment);
    }

    [Fact]
    public void 믿기_어려운_값은_해석하지_않는다()
    {
        // 결과 안내가 Ok가 아니면(정확하지 않을 수 있음·보류) 평소 비교도 참고 범위 조언도 하지 않는다
        var c = RateContext.Evaluate(Now, 120, false, 25, false, Usual);
        Assert.Null(c.Hr.Value);
        Assert.Null(c.Hr.Comment);
        Assert.Equal(UsualCompare.NotEnough, c.Hr.Compare);
        Assert.Null(c.SafetyNote);
        Assert.False(c.HasAnything);
    }

    [Fact]
    public void 조언에는_상태를_판단하는_말을_쓰지_않는다()
    {
        // 웰니스 앱: 숫자가 어디쯤인지만 말한다(AI 해설 금지어와 같은 취지)
        string[] banned = ["정상", "비정상", "위험", "질환", "진단", "부정맥", "빈맥", "서맥", "스트레스"];
        var texts = new List<string?> { RateContext.SafetyText };
        foreach (var (hr, rr) in new[] { (110.0, 25.0), (50.0, 10.0), (85.0, 18.0) })
        {
            var c = RateContext.Evaluate(Now, hr, true, rr, true, Usual);
            texts.Add(c.Hr.Comment);
            texts.Add(c.Rr.Comment);
        }
        foreach (var t in texts.Where(t => t is not null))
            foreach (var w in banned)
                Assert.DoesNotContain(w, t!);
    }

    [Fact]
    public void 분위수는_선형_보간()
    {
        double[] v = [70, 71, 72, 73];
        Assert.Equal(71.5, RateContext.Quantile(v, 0.5));
        Assert.Equal(70.75, RateContext.Quantile(v, 0.25), 6);
        Assert.Equal(72.25, RateContext.Quantile(v, 0.75), 6);
    }
}
