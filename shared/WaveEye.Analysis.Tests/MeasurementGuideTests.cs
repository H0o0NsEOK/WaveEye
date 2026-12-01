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

    /// <summary>2026-12-01 S948N 5분 측정의 실제 구간 값(보류 구간은 빼고 시간 순서)</summary>
    private static readonly double[] RealHr5Min =
    [
        80.7, 80.2, 80.2, 79.8, 78.7, 79.4, 79.6, 79.2, 78.3, 78.5, 78.7, 79.2, 78.9, 79.2, 79.4, 80.7, 82.0, 82.6, 83.7, 83.3,
        83.1, 83.1, 83.9, 85.0, 86.1, 85.4, 84.1, 84.1, 87.6, 88.7, 87.0, 86.7, 86.7, 86.7, 86.3, 85.4, 86.5, 87.8, 89.1, 89.5,
        90.2, 90.2, 90.0, 88.9, 72.5, 84.4, 83.3, 84.6, 84.8, 86.1, 84.8, 108.6, 86.1, 86.1, 85.7, 86.1,
    ];

    private static readonly double[] RealRr5Min =
    [
        13.8, 9.5, 9.9, 11.2, 10.8, 10.4, 9.9, 9.1, 9.9, 11.9, 9.9, 16.0, 16.0, 8.4, 8.9, 9.7, 11.0, 9.9, 11.5, 9.9, 11.5, 8.4, 11.9,
        15.1, 16.4, 17.5, 14.5, 14.1, 14.9, 17.1, 19.7, 21.8, 22.7, 13.4, 19.0, 11.2, 14.1, 15.1, 13.6, 12.1, 9.5, 13.4, 13.8, 15.6,
        19.9, 19.9, 12.8, 9.7, 9.7, 12.3, 12.8, 11.7,
    ];

    [Fact]
    public void 긴_측정은_서서히_변한_값이_아니라_옆_구간끼리_튄_횟수로_흔들림을_본다()
    {
        // 실제 5분: 심박은 78 → 90으로 서서히 오름(전체 폭 > 10)이지만 튄 곳은 4/55 → 안내 없음
        Assert.True(RealHr5Min.Max() - RealHr5Min.Min() > MeasurementGuide.HrUnstableSpread);
        Assert.Equal(4.0 / 55, MeasurementGuide.JumpRatio(RealHr5Min, MeasurementGuide.HrUnstableSpread), 6);
        // 호흡은 9 → 16 → 8 → 22처럼 오감 20/51 → 흔들림 안내
        Assert.Equal(20.0 / 51, MeasurementGuide.JumpRatio(RealRr5Min, MeasurementGuide.RrUnstableSpread), 6);

        var g = MeasurementGuide.Evaluate(RealHr5Min.Select(v => V(v)).ToArray(), RealRr5Min.Select(v => V(v)).ToArray());
        Assert.Equal(GuideLevel.Ok, g.Hr.Level);
        Assert.Equal(GuideLevel.Caution, g.Rr.Level);
        Assert.Equal(MeasurementIssue.Unstable, g.Issue);
        Assert.Equal("RR", g.Signal);
    }

    [Fact]
    public void 긴_측정은_한_번_튄_구간만으로_흔들림_안내를_하지_않는다()
    {
        // 1분(구간 9개): 한 구간만 95로 튐 → 위·아래 2번(8쌍 중 25%) → 안내 없음
        var oneMinute = new[] { 72.0, 73, 74, 72, 95, 73, 75, 74, 73 }.Select(v => V(v)).ToArray();
        Assert.Equal(GuideLevel.Ok, MeasurementGuide.Evaluate(oneMinute, [V(15), V(15), V(15)]).Level);

        // 값이 계속 크게 오가면 긴 측정도 흔들림 안내
        var shaky = new[] { 70.0, 92, 71, 93, 70, 94, 72, 91, 70 }.Select(v => V(v)).ToArray();
        Assert.Equal(MeasurementIssue.Unstable, MeasurementGuide.Evaluate(shaky, [V(15), V(15), V(15)]).Issue);

        // 1분 실측(2026-12-01, 끝 구간 보류로 유효 8개): 한 구간만 튐 → 7쌍 중 2번(29%)이지만 3번 미만이라 안내 없음
        Assert.False(MeasurementGuide.IsUnstable([9.3, 9.5, 14.7, 10.6, 9.7, 8.7, 8.9, 9.1], MeasurementGuide.RrUnstableSpread));
        Assert.False(MeasurementGuide.IsUnstable([76.7, 78.0, 78.9, 80.2, 81.5, 71.9, 74.5, 68.7], MeasurementGuide.HrUnstableSpread));
        // 3분 실측: 45~115초에 5초마다 크게 튐 → 흔들림
        Assert.True(MeasurementGuide.IsUnstable(
            [84.2, 83.6, 82.3, 82.1, 82.3, 82.3, 81.9, 82.1, 82.7, 91.6, 90.5, 75.8, 89.7, 79.5, 73.8, 98.1, 73.8, 95.3, 86.2, 96.6,
             98.5, 115.9, 116.9, 84.7, 84.7, 85.3, 87.5, 87.1, 79.0, 79.0, 79.0, 84.2], MeasurementGuide.HrUnstableSpread));

        // 30초 측정(3개)은 예전과 같이 최대 - 최소
        Assert.True(MeasurementGuide.IsUnstable([70, 75, 81], MeasurementGuide.HrUnstableSpread));
        Assert.False(MeasurementGuide.IsUnstable([70, 75, 80], MeasurementGuide.HrUnstableSpread));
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
