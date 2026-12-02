namespace WaveEye.Analysis.Tests;

/// <summary>
/// 밝기 조건부 심박 봉우리 고르기(재홍 PR #101, stream.py hr_pick_bright). 입력·기대값은 ai/engine/test_hr_pick_bright.py와 같다:
/// 30fps 25초, 88bpm(센 것) + 107bpm(진폭 0.9배)이 섞인 얼굴 신호, 평균 밝기 = level.
/// 밝으면 센 봉우리(70% 이상) 중 빠른 쪽(107), 어두우면 가장 센 쪽(88), 끄면 항상 88, HrPickFrac을 직접 켜면 어두워도 107.
/// 다른 점: stream.py 테스트는 R=G=B 회색 신호를 쓰는데, 앱의 POS(rPPG-Toolbox POS_WANG과 같음)는 회색이면 0÷0이 되어 계산되지 않는다
/// (stream.py 테스트는 보호값이 있는 예비 POS로 돈다). 그래서 맥박을 초록에 크게 실은 피부색 신호로 바꿨다. 기대값은 같다.
/// </summary>
public class HrPickBrightTests
{
    private const double Fps = 30;

    private static (double? Bpm, double? Brightness) Run(double level, StreamOptions? options = null, double secs = 25)
    {
        int n = (int)(secs * Fps);
        var t = new long[n]; var rgb = new Rgb[n]; var present = new bool[n]; var motion = new double[n - 1];
        for (int i = 0; i < n; i++)
        {
            double s = i / Fps;
            double k = 0.03 * (Math.Sin(2 * Math.PI * (88 / 60.0) * s) + 0.9 * Math.Sin(2 * Math.PI * (107 / 60.0) * s));
            // 피부색(R 1.2 · G 1.0 · B 0.8배, 세 값의 평균 = level)에 맥박을 초록에 크게, 빨강·파랑에 작게 싣는다
            t[i] = (long)Math.Round(i * 1e9 / Fps);
            rgb[i] = new Rgb((float)(1.2 * level * (1 + 0.3 * k)), (float)(level * (1 + k)), (float)(0.8 * level * (1 + 0.2 * k)));
            present[i] = true;
        }
        var monitor = new StreamRateMonitor(options);
        double? last = null, bright = null;
        for (int sec = 1; sec <= (int)secs - 1; sec++)
        {
            int count = (int)(sec * Fps) + 1;
            var data = new OnDeviceCaptureData(DateTime.Now, t[..count], rgb[..count], motion[..(count - 1)], present[..count], 30);
            var r = monitor.Update(data, sec);
            if (r.Hr.Bpm is { } v) last = v;
            bright = r.Brightness;
        }
        return (last, bright);
    }

    [Fact]
    public void 기본으로_켜져_있고_기준은_밝기_110_비율_0_7이다()
    {
        Assert.Equal(0.7, StreamOptions.Default.HrPickBrightFrac);
        Assert.Equal(110.0, StreamOptions.Default.HrPickBrightMin);
        Assert.Null(StreamOptions.Default.HrPickFrac);
    }

    [Fact]
    public void 밝으면_센_봉우리_중_빠른_쪽을_쓴다()
    {
        var (bpm, bright) = Run(150);
        Assert.InRange(bright!.Value, 149, 151);
        Assert.InRange(bpm!.Value, 103, 111);
    }

    [Fact]
    public void 어두우면_가장_센_봉우리를_쓴다()
    {
        var (bpm, bright) = Run(80);
        Assert.InRange(bright!.Value, 79, 81);
        Assert.InRange(bpm!.Value, 84, 92);
    }

    [Fact]
    public void 끄면_밝아도_가장_센_봉우리를_쓴다()
    {
        var (bpm, _) = Run(150, StreamOptions.Default with { HrPickBrightFrac = null });
        Assert.InRange(bpm!.Value, 84, 92);
    }

    [Fact]
    public void HrPickFrac을_직접_켜면_어두워도_빠른_쪽을_쓴다()
    {
        var (bpm, _) = Run(80, StreamOptions.Default with { HrPickFrac = 0.7 });
        Assert.InRange(bpm!.Value, 103, 111);
    }

    [Fact]
    public void 밝기는_60초_이동평균으로_천천히_따라간다()
    {
        // 처음 10초 100, 다음 10초 200(30fps): 10초 동안 60초 시간 상수로 따라가면 100 + 100 × (1 - e^(-10/60)) ≈ 115
        int n = 600;
        var times = new double[n]; var rgb = new Rgb[n];
        for (int i = 0; i < n; i++) { times[i] = i / Fps; float c = i < 300 ? 100 : 200; rgb[i] = new Rgb(c, c, c); }
        Assert.InRange(StreamRateMonitor.FaceBrightness(times, rgb), 113, 117);
    }
}
