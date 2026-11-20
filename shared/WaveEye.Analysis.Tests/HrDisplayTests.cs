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
