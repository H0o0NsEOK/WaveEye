using System.Diagnostics;
using Xunit.Abstractions;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 정답지 없이 확인하는 것: 정답을 아는 가짜 신호, 판정 규칙, 반올림, 속도.
/// </summary>
public class AnalyzerTests(ITestOutputHelper output)
{
    /// <summary>
    /// 가짜 얼굴 색 신호: 분당 hr회로 초록이 가장 크게 오르내리고, 약한 잡음과 느린 밝기 변화가 섞인 신호.
    /// (실제 맥박처럼 초록 > 빨강 > 파랑 순으로 변화가 크다)
    /// </summary>
    internal static Rgb[] FakeFace(double fps, double seconds, double hr, int seed = 1, double pulse = 0.4)
    {
        var rng = new Random(seed);
        int n = (int)Math.Round(fps * seconds);
        var frames = new Rgb[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / fps;
            double beat = Math.Sin(2 * Math.PI * hr / 60 * t);
            double drift = 2.0 * Math.Sin(2 * Math.PI * 0.05 * t);   // 20초 주기의 느린 조명 변화
            double Noise() => (rng.NextDouble() - 0.5) * 0.3;
            frames[i] = new Rgb(
                (float)(150 + drift + 0.5 * pulse * beat + Noise()),
                (float)(110 + drift + 1.0 * pulse * beat + Noise()),
                (float)(95 + drift + 0.25 * pulse * beat + Noise()));
        }
        return frames;
    }

    /// <summary>가짜 가슴 움직임: 분당 rr회로 위아래로 움직이는 신호(길이 = 프레임 수 - 1)</summary>
    internal static double[] FakeChest(double fps, double seconds, double rr, int seed = 2)
    {
        var rng = new Random(seed);
        int n = (int)Math.Round(fps * seconds) - 1;
        var motion = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / fps;
            motion[i] = 0.05 * Math.Cos(2 * Math.PI * rr / 60 * t) + (rng.NextDouble() - 0.5) * 0.01;
        }
        return motion;
    }

    [Theory]
    [InlineData(60, 72, 15)]
    [InlineData(30, 72, 15)]
    [InlineData(60, 55, 12)]
    [InlineData(30, 110, 20)]
    public void 정답을_아는_가짜_신호에서_심박수와_호흡수를_찾는다(double fps, double hr, double rr)
    {
        var input = new AnalysisInput(fps, (int)Math.Round(fps * 30), FakeFace(fps, 30, hr), ChestMotion: FakeChest(fps, 30, rr));
        var result = RppgAnalyzer.Analyze(input);

        var hrSummary = result.Summary.Single(s => s.SignalType == "HR");
        var rrSummary = result.Summary.Single(s => s.SignalType == "RR");
        output.WriteLine($"{fps}fps 정답 HR {hr} RR {rr} → HR {hrSummary.MeanValue} ({hrSummary.ValidCount}/3) · RR {rrSummary.MeanValue} ({rrSummary.ValidCount}/3)");

        Assert.Equal(3, hrSummary.ValidCount);
        Assert.Equal(3, rrSummary.ValidCount);
        // 주파수 분석 간격: 30초 구간 20초 → 해상도 약 0.2회/분, 필터·창 영향까지 넉넉히 1회/분
        Assert.InRange(hrSummary.MeanValue!.Value, hr - 1, hr + 1);
        Assert.InRange(rrSummary.MeanValue!.Value, rr - 1, rr + 1);
    }

    [Fact]
    public void 구간은_20초_창을_5초씩_옮겨_3개다()
    {
        var result = RppgAnalyzer.Analyze(new AnalysisInput(60, 1800, FakeFace(60, 30, 72)));
        var hr = result.Segments.Where(s => s.SignalType == "HR").Select(s => (s.StartMs, s.EndMs)).ToArray();
        Assert.Equal([(0, 20000), (5000, 25000), (10000, 30000)], hr);
    }

    [Fact]
    public void 가슴_신호가_없으면_호흡은_얼굴_인식_부족()
    {
        var result = RppgAnalyzer.Analyze(new AnalysisInput(60, 1800, FakeFace(60, 30, 72)));
        Assert.All(result.Segments.Where(s => s.SignalType == "RR"), s => Assert.Equal(HoldReason.RoiLost, s.HoldReason));
    }

    [Fact]
    public void 얼굴을_절반_넘게_못_찾은_구간은_얼굴_인식_부족()
    {
        // 30프레임마다 검출, 앞 15초는 못 찾음 → 0~20초 구간 인식률 0.25, 10~30초 구간 0.75
        var checks = Enumerable.Range(0, 60).Select(k => (k * 30, k * 30 >= 900)).ToList();
        var result = RppgAnalyzer.Analyze(new AnalysisInput(60, 1800, FakeFace(60, 30, 72), checks));
        var hr = result.Segments.Where(s => s.SignalType == "HR").ToArray();
        Assert.Equal(HoldReason.RoiLost, hr[0].HoldReason);
        Assert.Equal(SegmentStatus.Valid, hr[2].Status);
    }

    [Fact]
    public void 잡음뿐이면_신호가_약함()
    {
        var result = RppgAnalyzer.Analyze(new AnalysisInput(60, 1800, FakeFace(60, 30, 72, pulse: 0)));
        var hr = result.Segments.Where(s => s.SignalType == "HR").ToArray();
        output.WriteLine(string.Join(" / ", hr.Select(s => $"{s.Status} {s.HoldReason} ratio {s.PeakRatio:F3}")));
        Assert.Contains(hr, s => s.HoldReason == HoldReason.LowPeriodicity);
    }

    [Fact]
    public void 영상이_20초보다_짧으면_분석하지_않는다()
    {
        var result = RppgAnalyzer.Analyze(new AnalysisInput(60, 60 * 19, FakeFace(60, 19, 72)));
        Assert.Equal("FAILED", result.Status);
        Assert.Equal("VIDEO_TOO_SHORT", result.ErrorCode);
    }

    [Theory]
    [InlineData(null, 0.9, "HOLD", "ANALYSIS_ERROR")]
    [InlineData(72.0, 0.2, "HOLD", "LOW_PERIODICITY")]
    [InlineData(39.9, 0.9, "HOLD", "OUT_OF_RANGE")]
    [InlineData(180.1, 0.9, "HOLD", "OUT_OF_RANGE")]
    [InlineData(40.0, 0.25, "VALID", null)]
    [InlineData(180.0, 0.9, "VALID", null)]
    public void 심박_판정_규칙은_엔진과_같다(double? rate, double ratio, string status, string? reason)
    {
        Assert.Equal((status, reason), RppgAnalyzer.Judge(rate, ratio, AnalysisConfig.Default.Hr));
    }

    [Theory]
    [InlineData(2.675, 2, 2.67)]     // 2진수로는 2.67499...라 내림 (파이썬과 같음)
    [InlineData(0.125, 2, 0.12)]     // 정확히 절반 → 짝수 쪽
    [InlineData(0.375, 2, 0.38)]
    [InlineData(2.5, 0, 2.0)]
    [InlineData(3.5, 0, 4.0)]
    [InlineData(72.0703125, 1, 72.1)]
    [InlineData(-14.85, 1, -14.8)]   // -14.849999...
    public void 반올림은_파이썬_round와_같다(double x, int digits, double expected)
    {
        Assert.Equal(expected, NumPyMath.PyRound(x, digits));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(30)]
    public void 분석_시간이_짧다(double fps)
    {
        var input = new AnalysisInput(fps, (int)(fps * 30), FakeFace(fps, 30, 72), ChestMotion: FakeChest(fps, 30, 15));
        RppgAnalyzer.Analyze(input);                       // 처음 한 번은 준비 시간이 섞이므로 빼고 잰다

        var sw = Stopwatch.StartNew();
        const int runs = 5;
        for (int i = 0; i < runs; i++) RppgAnalyzer.Analyze(input);
        double ms = sw.Elapsed.TotalMilliseconds / runs;
        output.WriteLine($"30초 · {fps}fps 분석 1회: {ms:F1}ms (이 PC 기준)");
        Assert.True(ms < 1000, $"분석이 {ms:F0}ms 걸림");
    }
}
