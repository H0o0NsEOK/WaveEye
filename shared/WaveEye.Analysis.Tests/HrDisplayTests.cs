namespace WaveEye.Analysis.Tests;

/// <summary>
/// 심박 표시값 점프 제한(HrDisplay) — 재홍 ai/engine/test_hr_gate.py와 같은 입력·같은 기대값(PR #38).
/// stream.py 쪽 규칙이 바뀌면 이 테스트도 같이 고친다.
/// </summary>
public class HrDisplayTests
{
    private static int[] Run(params (double bpm, int n)[] parts)
    {
        var h = new HrDisplay(5, 15.0, 5.0, null);
        var raw = parts.SelectMany(p => Enumerable.Repeat(p.bpm, p.n)).ToArray();
        return raw.Select((v, i) => (int)Math.Round(h.Update(10 + i, v, 0.5).Bpm!.Value)).ToArray();
    }

    [Fact]
    public void 순간_튐은_화면에_보이지_않는다()
    {
        Assert.Equal(Enumerable.Repeat(72, 20), Run((72, 8), (131, 4), (72, 8)));
    }

    [Fact]
    public void 진짜로_오르면_5초_늦게_따라간다()
    {
        Assert.Equal(Enumerable.Repeat(72, 15).Concat(Enumerable.Repeat(100, 5)), Run((72, 8), (100, 12)));
    }

    [Fact]
    public void 진짜로_내리면_5초_늦게_따라간다()
    {
        Assert.Equal(Enumerable.Repeat(100, 15).Concat(Enumerable.Repeat(60, 5)), Run((100, 8), (60, 12)));
    }

    [Fact]
    public void 제한을_끄면_중앙값을_그대로_보여_준다()
    {
        var h = new HrDisplay(5, null, 5.0, null);
        double? last = null;
        foreach (var v in new double[] { 72, 72, 72, 130, 130, 130 }) last = h.Update(0, v, 0.5).Bpm;
        Assert.Equal(130, last);
    }

    [Fact]
    public void 뚜렷함이_낮은_값은_중앙값에서_뺀다()
    {
        var h = new HrDisplay(5, 15.0, 5.0, 0.3);
        Assert.Null(h.Update(10, 130, 0.1).Bpm);          // 첫 값부터 빠지면 아직 보여 줄 값 없음
        Assert.True(h.Update(10, 130, 0.1).Excluded);
        Assert.Equal(72, h.Update(11, 72, 0.5).Bpm);
    }

}

/// <summary>심박 봉우리 고르기 — 재홍 ai/engine/test_hr_pick.py와 같은 입력·기대값(PR #45)</summary>
public class HrHighPeakTests
{
    private static double? Pick(Func<double, double> wave)
    {
        const double fs = 30.0;
        var x = Enumerable.Range(0, 300).Select(i => wave(i / fs)).ToArray();   // 10초
        return RateEstimator.HighPeakRate(RateEstimator.Run(x, fs, OnDeviceEngine.Config.Hr), 0.7);
    }

    private static double S(double bpm, double t) => Math.Sin(2 * Math.PI * (bpm / 60) * t);

    [Fact]
    public void 두_번째_봉우리가_70퍼센트_이상이면_더_빠른_쪽()
    {
        Assert.InRange(Pick(t => S(88, t) + 0.9 * S(107, t))!.Value, 104, 110);   // 파워 0.81배 → 107
    }

    [Fact]
    public void 기준에_못_미치면_센_쪽_그대로()
    {
        Assert.InRange(Pick(t => S(88, t) + 0.5 * S(107, t))!.Value, 85, 91);     // 파워 0.25배 → 88
    }

    [Fact]
    public void 봉우리가_하나면_그_값()
    {
        Assert.InRange(Pick(t => S(55, t))!.Value, 52, 58);
    }

    [Fact]
    public void 높은_봉우리_고르기는_기본으로_꺼져_있다()
    {
        // 재홍 PR #73(2026-11-25, stream.py hr_pick = None): 4TU에서 나빠져 끔. 켜면 0.7
        Assert.Null(StreamOptions.Default.HrPickFrac);
    }
}
