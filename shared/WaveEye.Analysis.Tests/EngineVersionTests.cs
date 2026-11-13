using System.Text.Json;
using Xunit.Abstractions;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 엔진 버전(engine-0.1 → 0.2, PR #28) 차이 확인.
/// 실제 측정 정답지(engine-0.1로 만듦)의 가슴 움직임 신호를 engine-0.2 설정으로 다시 계산하면,
/// 파이썬 새 엔진과 같은 호흡수가 나와야 한다. 기대값은 2026-11-13 Docker에서 파이썬 새 엔진(_estimate)으로 계산한 값.
/// </summary>
public class EngineVersionTests(ITestOutputHelper output)
{
    private static string RealDir(string video) =>
        Path.Combine(AppContext.BaseDirectory, "Golden", "real_20261112", video);

    [Theory]
    // 영상, 구간, 파이썬 engine-0.1 호흡수, 파이썬 engine-0.2 호흡수(소수 1자리), engine-0.2 판정
    [InlineData("v01", 0, 20.8, 20.7, "VALID")]
    [InlineData("v01", 1, 20.8, 20.7, "VALID")]
    [InlineData("v01", 2, 21.9, 21.8, "VALID")]
    [InlineData("v02", 0, 6.2, 7.3, "OUT_OF_RANGE")]
    [InlineData("v02", 1, 16.0, 15.8, "VALID")]
    [InlineData("v02", 2, 16.9, 16.9, "VALID")]
    [InlineData("v03", 2, 17.8, 17.5, "VALID")]
    public void 실제_영상_호흡수가_파이썬_새_엔진과_같다(string video, int index, double v01Rate, double v02Rate, string v02Judge)
    {
        var dir = RealDir(video);
        double fps = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "meta.json"))).RootElement.GetProperty("fps").GetDouble();
        var input = GoldenVideo.Column(Path.Combine(dir, $"rr_seg{index}.csv"), 1);

        var old = RateEstimator.Run(input, fps, AnalysisConfig.Engine01.Rr);
        var now = RateEstimator.Run(input, fps, AnalysisConfig.Default.Rr);
        var (status, reason) = RppgAnalyzer.Judge(now.Rate, now.PeakRatio, AnalysisConfig.Default.Rr);
        output.WriteLine($"{video} 구간{index}: engine-0.1 {old.Rate:F2} → engine-0.2 {now.Rate:F2} ({status} {reason})");

        Assert.Equal(v01Rate, Math.Round(old.Rate!.Value, 1));
        Assert.Equal(v02Rate, Math.Round(now.Rate!.Value, 1));
        Assert.Equal(v02Judge, status == SegmentStatus.Valid ? "VALID" : reason);
    }

    [Fact]
    public void 기본_설정은_engine_0_2이고_심박은_0_1과_같다()
    {
        Assert.Equal(0.12, AnalysisConfig.Default.Rr.BandLowHz);
        Assert.Equal(1.0, AnalysisConfig.Default.Rr.PeakWeight);
        Assert.Equal(0.10, AnalysisConfig.Engine01.Rr.BandLowHz);
        Assert.Equal(0.0, AnalysisConfig.Engine01.Rr.PeakWeight);
        Assert.Equal(AnalysisConfig.Engine01.Hr, AnalysisConfig.Default.Hr);   // 심박 설정은 바뀌지 않음
    }
}
