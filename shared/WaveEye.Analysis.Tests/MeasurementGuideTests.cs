namespace WaveEye.Analysis.Tests;

/// <summary>
/// 측정 문제 코드(재홍 test_issue_codes.py와 같은 확인, PR #44)와 결과 안내 규칙(MeasurementGuide).
/// 안내 규칙의 예는 2026-11-20 실측 구간 값 그대로다.
/// </summary>
public class MeasurementGuideTests
{
    private static readonly BandConfig Rr = OnDeviceEngine.Config.Rr;   // 8~28
    private static readonly BandConfig Hr = OnDeviceEngine.Config.Hr;   // 40~180

    [Fact]
    public void 문제_코드는_stream_py와_같은_순서로_정한다()
    {
        Assert.Equal(MeasurementIssue.AnalysisError, MeasurementIssue.Of(null, null, null, Rr));
        Assert.Equal(MeasurementIssue.AnalysisError, MeasurementIssue.Of(double.NaN, null, null, Rr));
        Assert.Equal(MeasurementIssue.OutOfRange, MeasurementIssue.Of(35, null, null, Rr));
        Assert.Equal(MeasurementIssue.OutOfRange, MeasurementIssue.Of(35, HoldReason.LowPeriodicity, null, Rr));   // 범위 밖이 먼저
        Assert.Equal(MeasurementIssue.LowPeriodicity, MeasurementIssue.Of(15, HoldReason.LowPeriodicity, true, Rr));
        Assert.Equal(MeasurementIssue.Unstable, MeasurementIssue.Of(15, null, false, Rr));
        Assert.Null(MeasurementIssue.Of(15, null, true, Rr));
        Assert.Null(MeasurementIssue.Of(15, null, null, Rr));                                                      // 흔들림 판단 전이면 문제 아님
        Assert.Null(MeasurementIssue.Of(72, null, true, Hr));
        Assert.Equal(MeasurementIssue.NoFace, MeasurementIssue.Order[0]);
    }

    [Fact]
    public void 더_심각한_문제를_고른다()
    {
        Assert.Equal(MeasurementIssue.OutOfRange, MeasurementIssue.Worse(MeasurementIssue.Unstable, MeasurementIssue.OutOfRange));
        Assert.Equal(MeasurementIssue.NoChest, MeasurementIssue.Worse(MeasurementIssue.NoChest, MeasurementIssue.AnalysisError));
        Assert.Equal(MeasurementIssue.Unstable, MeasurementIssue.Worse(null, MeasurementIssue.Unstable));
        Assert.Null(MeasurementIssue.Worse(null, null));
    }

    private static GuideSegment V(double v) => new(SegmentStatus.Valid, v, null);
    private static GuideSegment H(string reason) => new(SegmentStatus.Hold, null, reason);
    private static readonly GuideSegment[] GoodHr = [V(74), V(75), V(76)];

    [Fact]
    public void 구간이_고르면_안내하지_않는다()
    {
        var g = MeasurementGuide.Evaluate(GoodHr, [V(12.8), V(14.1), V(14.8)]);   // 11-20 17:19 분당 14회
        Assert.Equal(GuideLevel.Ok, g.Level);
        Assert.Null(g.Title);
    }

    [Fact]
    public void 세_구간_중_하나만_보류면_안내하지_않는다()
    {
        // 11-20 16:55 분당 15회 → 15.6(정확), 16:55:55 분당 20회 → 18.6
        Assert.Equal(GuideLevel.Ok, MeasurementGuide.Evaluate(GoodHr, [V(15.0), V(16.3), H(HoldReason.OutOfRange)]).Level);
        Assert.Equal(GuideLevel.Ok, MeasurementGuide.Evaluate(GoodHr, [H(HoldReason.OutOfRange), V(18.4), V(18.8)]).Level);
    }

    [Fact]
    public void 보류가_더_많으면_그_이유로_주의_안내()
    {
        // 11-20 폴드7 분당 34회: 범위 밖 2 + 9.5 → 값은 보이지만 "범위 밖" 안내
        var g = MeasurementGuide.Evaluate(GoodHr, [V(9.5), H(HoldReason.OutOfRange), H(HoldReason.OutOfRange)]);
        Assert.Equal(GuideLevel.Caution, g.Level);
        Assert.Equal(MeasurementIssue.OutOfRange, g.Issue);
        Assert.Equal("RR", g.Signal);
        Assert.Contains("8~28", g.Tip);
    }

    [Fact]
    public void 값이_구간마다_크게_다르면_흔들림_안내()
    {
        // 11-20 S948N 분당 20회: 9.3 / 보류 / 22.8 → 보류는 1개뿐이지만 차이 13.5
        var g = MeasurementGuide.Evaluate(GoodHr, [V(9.3), H(HoldReason.LowPeriodicity), V(22.8)]);
        Assert.Equal(GuideLevel.Caution, g.Level);
        Assert.Equal(MeasurementIssue.Unstable, g.Issue);
        // 심박 차이 10 이하는 괜찮음, 넘으면 흔들림
        Assert.Equal(GuideLevel.Ok, MeasurementGuide.Evaluate([V(70), V(75), V(80)], [V(15), V(15), V(15)]).Level);
        Assert.Equal(MeasurementIssue.Unstable, MeasurementGuide.Evaluate([V(70), V(75), V(81)], [V(15), V(15), V(15)]).Issue);
    }

    [Fact]
    public void 긴_측정은_한_번_튄_구간만으로_흔들림_안내를_하지_않는다()
    {
        // 1분 측정(구간 9개): 한 구간만 95로 튐 → 위아래 1개씩 빼고 보면 차이 4 → 안내 없음
        var oneMinute = new[] { 72.0, 73, 74, 72, 95, 73, 75, 74, 73 }.Select(v => V(v)).ToArray();
        Assert.Equal(GuideLevel.Ok, MeasurementGuide.Evaluate(oneMinute, [V(15), V(15), V(15)]).Level);

        // 값이 계속 크게 오가면(70대와 90대가 여러 번) 긴 측정도 흔들림 안내
        var shaky = new[] { 70.0, 92, 71, 93, 70, 94, 72, 91, 70 }.Select(v => V(v)).ToArray();
        Assert.Equal(MeasurementIssue.Unstable, MeasurementGuide.Evaluate(shaky, [V(15), V(15), V(15)]).Issue);

        // 30초 측정(3개)은 예전과 같이 최대 - 최소
        Assert.Equal(11, MeasurementGuide.Spread([70, 75, 81]));
        // 5분 측정(57개)은 위아래 5개씩 뺀다
        var fiveMinutes = Enumerable.Range(0, 57).Select(i => 70.0 + (i % 5)).Concat([40.0, 180.0]).ToList();
        Assert.Equal(4, MeasurementGuide.Spread(fiveMinutes));
    }

    [Fact]
    public void 전부_보류면_재지_못했다고_안내하고_ROI는_신호에_따라_얼굴과_가슴으로_나눈다()
    {
        var chest = MeasurementGuide.Evaluate(GoodHr, [H(HoldReason.RoiLost), H(HoldReason.RoiLost), H(HoldReason.LowPeriodicity)]);
        Assert.Equal(GuideLevel.Hold, chest.Level);
        Assert.Equal(MeasurementIssue.NoChest, chest.Issue);
        Assert.StartsWith("이번에는 호흡수를 재지 못했어요", chest.Title);

        var face = MeasurementGuide.Evaluate([H(HoldReason.RoiLost), H(HoldReason.RoiLost), H(HoldReason.RoiLost)], [V(15), V(15), V(15)]);
        Assert.Equal(MeasurementIssue.NoFace, face.Issue);
        Assert.Equal("HR", face.Signal);
    }

    [Fact]
    public void 높은_단계가_먼저고_같은_단계면_더_심각한_이유()
    {
        // 심박은 주의(흔들림), 호흡은 값 없음 → 호흡
        var g = MeasurementGuide.Evaluate([V(60), V(75), V(90)], [H(HoldReason.LowPeriodicity), H(HoldReason.LowPeriodicity), H(HoldReason.LowPeriodicity)]);
        Assert.Equal(("RR", GuideLevel.Hold), (g.Signal, g.Level));
        // 둘 다 주의: 심박 얼굴 인식 부족이 호흡 흔들림보다 심각
        var g2 = MeasurementGuide.Evaluate([V(74), H(HoldReason.RoiLost), H(HoldReason.RoiLost)], [V(9), V(15), V(22)]);
        Assert.Equal(MeasurementIssue.NoFace, g2.Issue);
    }

    [Fact]
    public void 구간_정보가_없으면_안내하지_않는다()
    {
        Assert.Equal(GuideLevel.Ok, MeasurementGuide.Evaluate(null, []).Level);
    }

    [Fact]
    public void 안내_문구는_짧고_진단처럼_들리지_않는다()
    {
        string[] forbidden = ["위험", "질환", "질병", "진단", "치료", "정상", "이상이", "병원", "부정맥"];
        foreach (var issue in MeasurementIssue.Order.Append("SOMETHING_ELSE"))
        foreach (var signal in new[] { "HR", "RR" })
        foreach (var level in new[] { GuideLevel.Caution, GuideLevel.Hold })
        {
            var (title, tip) = MeasurementGuide.Text(issue, signal, level);
            Assert.InRange(title.Length, 5, 30);
            Assert.InRange(tip.Length, 10, 70);
            Assert.EndsWith(".", tip);
            foreach (var w in forbidden) Assert.DoesNotContain(w, title + tip);
        }
    }
}
