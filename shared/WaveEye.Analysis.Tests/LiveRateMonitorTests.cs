using Xunit.Abstractions;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 측정 중 실시간 심박수·호흡수(LiveRateMonitor)와 기록기의 최근 구간 꺼내기(SnapshotRecent).
/// 화면이 1초마다 "최근 20초 치"를 꺼내 계산하는 것을 정답을 아는 가짜 신호로 흉내 낸다.
/// </summary>
public class LiveRateMonitorTests(ITestOutputHelper output)
{
    private const double Fps = 60;
    private const long FrameNs60 = 16_666_667;

    /// <summary>가짜 30초 측정에서 elapsed초까지 찍었을 때 기록기가 돌려줄 최근 구간(SnapshotRecent와 같은 모양)</summary>
    private static OnDeviceCaptureData Slice(Rgb[] face, double[] chest, double elapsed, double windowSec, Func<int, bool>? chestAt = null)
    {
        int last = Math.Min((int)Math.Floor(elapsed * Fps), face.Length - 1);
        int first = Math.Max(0, last - (int)Math.Round(windowSec * Fps));
        int count = last - first + 1;
        var t = new long[count]; var rgb = new Rgb[count]; var present = new bool[count]; var motion = new double[count - 1];
        for (int k = 0; k < count; k++)
        {
            int i = first + k;
            t[k] = (long)Math.Round(i * 1e9 / Fps);
            rgb[k] = face[i];
            present[k] = chestAt?.Invoke(i) ?? true;
            if (k < count - 1) motion[k] = chest[i];
        }
        return new OnDeviceCaptureData(DateTime.Now, t, rgb, motion, present, 60);
    }

    [Fact]
    public void 재료가_부족한_동안은_표시까지_남은_초를_알려_준다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new LiveRateMonitor();

        var reading = monitor.Update(Slice(face, chest, 5.2, 20), 5.2);

        Assert.Equal(LiveStatus.Collecting, reading.Hr.Status);
        Assert.Equal(3, reading.Hr.SecondsLeft);   // 8초까지 2.8초 → 올림 3
        Assert.Equal(LiveStatus.Collecting, reading.Rr.Status);
        Assert.Equal(8, reading.Rr.SecondsLeft);   // 13초까지 7.8초 → 8
    }

    [Fact]
    public void 기록기가_아직_아무것도_주지_않아도_오류_없이_기다린다()
    {
        var reading = new LiveRateMonitor().Update(null, 0);

        Assert.Equal(LiveStatus.Collecting, reading.Hr.Status);
        Assert.Equal(8, reading.Hr.SecondsLeft);
        Assert.Equal(13, reading.Rr.SecondsLeft);
    }

    [Theory]
    [InlineData(72, 15)]
    [InlineData(55, 12)]
    [InlineData(110, 20)]
    [InlineData(72, 9)]
    [InlineData(72, 10)]
    public void 일초마다_계산하면_심박은_8초부터_호흡은_13초부터_정답_근처를_보여_준다(double hr, double rr)
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, hr);
        var chest = AnalyzerTests.FakeChest(Fps, 31, rr);
        var monitor = new LiveRateMonitor();

        for (int sec = 1; sec <= 30; sec++)
        {
            var reading = monitor.Update(Slice(face, chest, sec, monitor.Options.SnapshotSec), sec);
            output.WriteLine($"{sec,2}초: 심박 {reading.Hr.Status} {reading.Hr.Bpm} · 호흡 {reading.Rr.Status} {reading.Rr.Bpm}");

            if (sec < 8) Assert.Equal(LiveStatus.Collecting, reading.Hr.Status);
            else
            {
                Assert.Equal(LiveStatus.Value, reading.Hr.Status);
                // 짧은 구간(8~10초)이라 최종 결과(±1)보다 넉넉하게 ±3
                Assert.InRange(reading.Hr.Bpm!.Value, hr - 3, hr + 3);
            }

            if (sec < 13) Assert.Equal(LiveStatus.Collecting, reading.Rr.Status);
            else
            {
                Assert.Equal(LiveStatus.Value, reading.Rr.Status);
                Assert.InRange(reading.Rr.Bpm!.Value, rr - 2, rr + 2);
            }
        }
    }

    [Fact]
    public void 가슴이_절반_넘게_안_보이면_호흡은_믿기_어려움이고_심박은_그대로_나온다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new LiveRateMonitor();

        var reading = monitor.Update(Slice(face, chest, 20, 20, chestAt: i => i % 3 == 0), 20);   // 3장 중 1장만 가슴 있음

        Assert.Equal(LiveStatus.Value, reading.Hr.Status);
        Assert.Equal(LiveStatus.Unclear, reading.Rr.Status);
        Assert.Equal(HoldReason.RoiLost, reading.Rr.Reason);
        Assert.Null(reading.Rr.Bpm);
    }

    [Fact]
    public void 맥박이_없는_잡음뿐인_신호는_숫자_대신_믿기_어려움으로_보여_준다()
    {
        var rng = new Random(7);
        var face = Enumerable.Range(0, 31 * 60)
            .Select(_ => new Rgb((float)(150 + rng.NextDouble()), (float)(110 + rng.NextDouble()), (float)(95 + rng.NextDouble())))
            .ToArray();
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new LiveRateMonitor();

        var reading = monitor.Update(Slice(face, chest, 12, 20), 12);

        Assert.Equal(LiveStatus.Unclear, reading.Hr.Status);
        Assert.Null(reading.Hr.Bpm);
    }

    [Fact]
    public void 신호가_잠깐_나빠졌다가_돌아오면_다시_숫자가_나온다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new LiveRateMonitor();

        Assert.Equal(LiveStatus.Value, monitor.Update(Slice(face, chest, 20, 20), 20).Rr.Status);
        Assert.Equal(LiveStatus.Unclear, monitor.Update(Slice(face, chest, 21, 20, chestAt: _ => false), 21).Rr.Status);
        var back = monitor.Update(Slice(face, chest, 22, 20), 22).Rr;

        Assert.Equal(LiveStatus.Value, back.Status);
        Assert.InRange(back.Bpm!.Value, 13, 17);
    }

    // ── 기록기의 최근 구간 꺼내기 ─────────────────────────────

    [Fact]
    public async Task 기록기는_녹화를_멈추지_않고_최근_구간만_복사해_준다()
    {
        var recorder = new OnDeviceRecorder((a, b) => b[0] - a[0]);
        recorder.Start(60);
        for (int i = 0; i < 3 * 60; i++)
        {
            var chest = new byte[96 * 48];
            chest[0] = (byte)(i % 200);
            recorder.Add(i * FrameNs60, new Rgb(1, 2, 3), chest);
        }
        await Task.Delay(50);   // 가슴 움직임 계산(작업 스레드)이 따라오도록

        var recent = recorder.SnapshotRecent(1.0);

        Assert.NotNull(recent);
        Assert.InRange(recent.FrameCount, 60, 62);                         // 최근 1초 ≈ 61장
        Assert.Equal(recent.FrameCount - 1, recent.ChestMotion.Length);
        Assert.Equal(179 * FrameNs60, recent.TimestampsNs[^1]);             // 마지막 프레임까지
        Assert.All(recent.ChestMotion, m => Assert.Equal(1.0, m));
        Assert.True(recorder.IsRecording);                                 // 기록은 계속된다
        Assert.Equal(180, recorder.FrameCount);

        var all = (await recorder.FinishAsync())!;
        Assert.Equal(180, all.FrameCount);                                 // 복사가 원래 기록을 건드리지 않음
        Assert.Null(recorder.SnapshotRecent(1.0));                         // 끝난 뒤에는 없음
    }

    [Fact]
    public void 시작하지_않은_기록기는_최근_구간이_없다()
    {
        var recorder = new OnDeviceRecorder((a, b) => 0);
        Assert.Null(recorder.SnapshotRecent(20));
        recorder.Start(60);
        recorder.Add(0, new Rgb(1, 2, 3), null);
        Assert.Null(recorder.SnapshotRecent(20));   // 1장으로는 계산할 수 없음
    }
}
