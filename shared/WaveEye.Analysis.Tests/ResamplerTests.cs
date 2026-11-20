using Xunit.Abstractions;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 프레임 간격 보정: 간격이 일정하면 아무것도 바뀌지 않고, 프레임이 빠지면 심박수가 높게 나오는 문제를 바로잡는지.
/// </summary>
public class ResamplerTests(ITestOutputHelper output)
{
    [Fact]
    public void 간격이_일정하면_값이_그대로다()
    {
        const double fps = 60;
        var frames = AnalyzerTests.FakeFace(fps, 30, 72);
        var times = Enumerable.Range(0, frames.Length).Select(i => i / fps).ToArray();
        var uniform = Resampler.ToUniform(times, frames, fps);
        Assert.Equal(frames, uniform);
    }

    [Fact]
    public void 간격이_일정하면_분석_결과도_같다()
    {
        const double fps = 60;
        var frames = AnalyzerTests.FakeFace(fps, 30, 72);
        var times = Enumerable.Range(0, frames.Length).Select(i => i / fps).ToArray();
        var plain = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames.Length, frames));
        var withTimes = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames.Length, frames, TimestampsSec: times));
        Assert.Equal(plain.Segments.Select(s => (s.Status, s.Value)), withTimes.Segments.Select(s => (s.Status, s.Value)));
    }

    [Fact]
    public void 두_프레임_사이는_직선으로_채운다()
    {
        // 0초 = 10, 0.1초 = 20 → 1/40초 간격으로 10, 12.5, 15, 17.5, 20
        var rgb = new[] { new Rgb(10, 10, 10), new Rgb(20, 20, 20) };
        var uniform = Resampler.ToUniform([0.0, 0.1], rgb, 40);
        Assert.Equal([10f, 12.5f, 15f, 17.5f, 20f], uniform.Select(x => x.G).ToArray());
    }

    [Fact]
    public void 시각이_거꾸로_가는_프레임은_버린다()
    {
        var rgb = new[] { new Rgb(1, 1, 1), new Rgb(2, 2, 2), new Rgb(99, 99, 99), new Rgb(3, 3, 3) };
        var uniform = Resampler.ToUniform([0.0, 0.5, 0.4, 1.0], rgb, 2);   // 세 번째 프레임 시각이 앞보다 이름
        Assert.Equal([1f, 2f, 3f], uniform.Select(x => x.R).ToArray());
    }

    [Fact]
    public void 프레임이_빠져도_실제_시각을_주면_심박수가_맞다()
    {
        // 60fps로 30초 찍는 동안 6군데에서 10장씩(60장, 3.3%) 빠진 상황 (시험에서 본 끊김보다 일부러 크게)
        const double fps = 60, hr = 72;
        var all = AnalyzerTests.FakeFace(fps, 31.2, hr);
        var drop = new HashSet<int>();
        foreach (int start in new[] { 200, 500, 800, 1100, 1400, 1700 })
            for (int i = 0; i < 10; i++) drop.Add(start + i);
        var kept = Enumerable.Range(0, all.Length).Where(i => !drop.Contains(i)).Take(1800).ToArray();
        var frames = kept.Select(i => all[i]).ToArray();
        var times = kept.Select(i => i / fps).ToArray();

        // 보정 없이: 빠진 프레임만큼 시간이 짧게 계산됨 → 심박수가 높게 나옴
        var plain = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames.Length, frames));
        // 보정: 실제 시각으로 일정 간격을 다시 채움
        var fixedResult = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames.Length, frames, TimestampsSec: times));

        double? plainHr = plain.Summary.Single(s => s.SignalType == "HR").MeanValue;
        double? fixedHr = fixedResult.Summary.Single(s => s.SignalType == "HR").MeanValue;
        output.WriteLine($"정답 {hr} → 보정 없이 {plainHr}, 보정 후 {fixedHr}");

        Assert.NotNull(fixedHr);
        Assert.InRange(fixedHr!.Value, hr - 0.5, hr + 0.5);
        Assert.True(Math.Abs(plainHr!.Value - hr) > Math.Abs(fixedHr.Value - hr), "보정 후가 정답에 더 가까워야 함");
    }

    [Theory]
    // 실제 폰 기록(2026-11-13 정답 호흡 시험)과 같은 조건: 프레임 수, 첫~마지막 프레임 사이 시간
    [InlineData(1741, 29.99808)]
    [InlineData(1784, 29.99512)]
    [InlineData(1791, 29.98667)]
    public void 시각을_주어도_30초_기록이면_구간_3개가_다_나온다(int frames, double seconds)
    {
        // 평균 fps = (프레임 수 - 1) ÷ 걸린 시간을 소수 4자리로 반올림(meta.json에 저장되는 값처럼).
        // 반올림으로 fps가 조금 작아지면, 다시 채운 프레임 수로 길이를 셀 때 29.998초가 되어 마지막 구간이 빠졌다.
        // (2026-11-16: 원래 프레임 수로 길이를 세도록 고쳐 막음. 시험 화면은 반올림하지 않은 fps를 써서 실제로는 3개였음)
        double fps = Math.Round((frames - 1) / seconds, 4);
        var times = Enumerable.Range(0, frames).Select(i => i * seconds / (frames - 1)).ToArray();
        var rgb = times.Select(t =>
        {
            double beat = 0.4 * Math.Sin(2 * Math.PI * 72 / 60 * t);
            return new Rgb((float)(150 + 0.5 * beat), (float)(110 + beat), (float)(95 + 0.25 * beat));
        }).ToArray();
        var chest = times.Take(frames - 1).Select(t => 0.05 * Math.Cos(2 * Math.PI * 15 / 60 * t)).ToArray();

        var withTimes = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames, rgb, ChestMotion: chest, TimestampsSec: times));
        var plain = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames, rgb, ChestMotion: chest));

        // 서버 엔진처럼 "프레임 수 ÷ fps"로 길이를 세면 30초 이상 → 구간 3개(0~20, 5~25, 10~30초)
        Assert.Equal(3, withTimes.Segments.Count(s => s.SignalType == "HR"));
        Assert.Equal(3, withTimes.Segments.Count(s => s.SignalType == "RR"));
        Assert.Equal(plain.Segments.Select(s => (s.SignalType, s.StartMs)), withTimes.Segments.Select(s => (s.SignalType, s.StartMs)));
        output.WriteLine($"{frames}장 · {seconds}초 · fps {fps:0.00} → 구간 {withTimes.Segments.Count(s => s.SignalType == "HR")}개, " +
            string.Join(" ", withTimes.Summary.Select(s => $"{s.SignalType} {s.MeanValue} ({s.ValidCount}/{s.TotalCount})")));
    }

    [Fact]
    public void 간격이_흔들려도_심박수가_맞다()
    {
        // 프레임마다 시각이 ±3ms 흔들림 (실제 카메라처럼)
        const double fps = 60, hr = 80;
        var rng = new Random(5);
        var times = Enumerable.Range(0, 1800).Select(i => i / fps + (rng.NextDouble() - 0.5) * 0.006).ToArray();
        // 흔들린 시각에서의 실제 색 = 그 시각의 맥박 값
        var frames = times.Select(t =>
        {
            double beat = 0.4 * Math.Sin(2 * Math.PI * hr / 60 * t);
            return new Rgb((float)(150 + 0.5 * beat), (float)(110 + beat), (float)(95 + 0.25 * beat));
        }).ToArray();

        var result = RppgAnalyzer.Analyze(new AnalysisInput(fps, frames.Length, frames, TimestampsSec: times));
        var hrSummary = result.Summary.Single(s => s.SignalType == "HR");
        output.WriteLine($"정답 {hr} → {hrSummary.MeanValue} ({hrSummary.ValidCount}/3)");
        Assert.Equal(3, hrSummary.ValidCount);
        Assert.InRange(hrSummary.MeanValue!.Value, hr - 0.5, hr + 0.5);
    }
}
