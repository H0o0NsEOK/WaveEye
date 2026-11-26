namespace WaveEye.Analysis.Tests;

/// <summary>
/// 실시간 심박 신호 융합(POS + 초록 채널, 재홍 PR #87 stream.py hr_fuse_green). 입력·기대값은 ai/engine/test_hr_fuse.py와 같다:
/// 30fps 10초, 얼굴 색 [150, 110, 90]에 72bpm 맥박(초록 +1.5, 빨강 +0.6)과 작은 잡음.
/// </summary>
public class HrFuseGreenTests
{
    private const double Fps = 30;

    private static Rgb[] Face()
    {
        int n = (int)(10 * Fps);
        var rng = new Random(0);
        double Noise() => 0.2 * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        var face = new Rgb[n];
        for (int i = 0; i < n; i++)
        {
            double pulse = Math.Sin(2 * Math.PI * 1.2 * i / Fps);   // 72 bpm
            face[i] = new Rgb((float)(150 + 0.6 * pulse + Noise()), (float)(110 + 1.5 * pulse + Noise()), (float)(90 + Noise()));
        }
        return face;
    }

    [Fact]
    public void 기본으로_켜져_있다()
    {
        Assert.True(StreamOptions.Default.HrFuseGreen);
    }

    [Fact]
    public void 융합해도_길이는_같고_값은_바뀐다()
    {
        var face = Face();
        var bvp = Pos.Compute(face, Fps);
        var hr = OnDeviceEngine.Config.Hr;
        var fused = StreamRateMonitor.FuseGreen(bvp, face, Fps, hr.BandLowHz, hr.BandHighHz);
        Assert.Equal(bvp.Length, fused.Length);
        Assert.All(fused, v => Assert.True(double.IsFinite(v)));
        Assert.False(bvp.Zip(fused).All(p => Math.Abs(p.First - p.Second) < 1e-6));
    }

    [Fact]
    public void 깨끗한_맥박은_융합해도_POS만_써도_72에_맞는다()
    {
        var face = Face();
        var bvp = Pos.Compute(face, Fps);
        var hr = OnDeviceEngine.Config.Hr;
        var fused = StreamRateMonitor.FuseGreen(bvp, face, Fps, hr.BandLowHz, hr.BandHighHz);
        Assert.InRange(RateEstimator.Run(fused, Fps, hr).Rate!.Value, 69, 75);
        Assert.InRange(RateEstimator.Run(bvp, Fps, hr).Rate!.Value, 69, 75);
    }
}
