using Xunit.Abstractions;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 스트리밍 엔진(StreamRateMonitor, 재홍 stream.py PR #33 이식). 화면처럼 1초마다 "측정 시작부터 지금까지"를 넘겨 부른다.
/// </summary>
public class StreamRateMonitorTests(ITestOutputHelper output)
{
    private const double Fps = 60;

    /// <summary>가짜 측정에서 elapsed초까지 찍은 기록(기록기 SnapshotRecent(40)와 같은 모양: 측정 시작부터 전부)</summary>
    private static OnDeviceCaptureData Upto(Rgb[] face, double[] chest, double elapsed, Func<int, bool>? chestAt = null)
    {
        int count = Math.Min((int)Math.Floor(elapsed * Fps), face.Length - 1) + 1;
        var t = new long[count]; var rgb = new Rgb[count]; var present = new bool[count]; var motion = new double[count - 1];
        for (int i = 0; i < count; i++)
        {
            t[i] = (long)Math.Round(i * 1e9 / Fps);
            rgb[i] = face[i];
            present[i] = chestAt?.Invoke(i) ?? true;
            if (i < count - 1) motion[i] = chest[i];
        }
        return new OnDeviceCaptureData(DateTime.Now, t, rgb, motion, present, 60);
    }

    [Fact]
    public void 재료가_부족한_동안은_표시까지_남은_초를_알려_준다()
    {
        var monitor = new StreamRateMonitor();
        Assert.Equal(10, monitor.Update(null, 0).Hr.SecondsLeft);

        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var r = monitor.Update(Upto(face, chest, 3.2), 3.2);
        Assert.Equal(LiveStatus.Collecting, r.Hr.Status);
        Assert.Equal(7, r.Hr.SecondsLeft);    // 10초까지 6.8초 → 7
        Assert.Equal(LiveStatus.Collecting, r.Rr.Status);
        Assert.Equal(10, r.Rr.SecondsLeft);   // 13초까지 9.8초 → 10
    }

    [Theory]
    [InlineData(72, 15)]
    [InlineData(55, 12)]
    [InlineData(110, 20)]
    [InlineData(72, 10)]
    public void 심박은_10초부터_호흡은_13초부터_정답_근처를_보여_주고_횟수도_센다(double hr, double rr)
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, hr);
        var chest = AnalyzerTests.FakeChest(Fps, 31, rr);
        var monitor = new StreamRateMonitor();
        StreamReading? r = null;

        for (int sec = 1; sec <= 30; sec++)
        {
            r = monitor.Update(Upto(face, chest, sec), sec);
            output.WriteLine($"{sec,2}초: 심박 {r.Hr.Status} {r.Hr.Bpm} (퍼짐 {r.HrSpread:0.0}) · 호흡 {r.Rr.Status} {r.Rr.Bpm} (창 {r.RrWindowSec}, 퍼짐 {r.RrSpread:0.0}) · 박동 {r.Beats} · 숨 {r.Breaths}");

            if (sec < 10) Assert.Equal(LiveStatus.Collecting, r.Hr.Status);
            else
            {
                Assert.InRange(r.Hr.Bpm!.Value, hr - 3, hr + 3);
                if (sec >= 14) Assert.Equal(LiveStatus.Value, r.Hr.Status);   // 5번 쌓이면 퍼짐을 보고 진한 숫자
            }

            if (sec < 13) Assert.Equal(LiveStatus.Collecting, r.Rr.Status);
            else
            {
                Assert.InRange(r.Rr.Bpm!.Value, rr - 2, rr + 2);
                if (sec < 20) Assert.Equal(LiveStatus.Preview, r.Rr.Status);   // 창 20초 미만은 "대략"
            }
        }

        Assert.Equal(LiveStatus.Value, r!.Rr.Status);
        Assert.Equal(30, r.RrWindowSec);
        // 박동은 첫 심박 값(10초) 뒤 20초 동안, 호흡은 30초 동안 센다. 끝 부분 봉우리는 아직 확정되지 않을 수 있어 넉넉히
        Assert.InRange(r.Beats, hr / 60 * 20 - 3, hr / 60 * 20 + 1);
        Assert.InRange(r.Breaths, rr / 60 * 30 - 2, rr / 60 * 30 + 1);
    }

    /// <summary>재홍 test_rr_live_weight.py(PR #42): 실시간 호흡은 가중 0, null이면 엔진 설정 그대로. 대역·범위는 엔진과 같다</summary>
    [Fact]
    public void 실시간_호흡은_최고점_가중을_끄고_대역과_범위는_엔진과_같다()
    {
        var engine = OnDeviceEngine.Config.Rr;
        var live = new StreamRateMonitor().RrLive;
        Assert.Equal(0.0, live.PeakWeight);
        Assert.Equal(1.0, engine.PeakWeight);   // 30초 최종 결과(누적하지 않은 신호)는 그대로 1/f 가중
        Assert.Equal((engine.BandLowHz, engine.BandHighHz, engine.RateMin, engine.RateMax), (live.BandLowHz, live.BandHighHz, live.RateMin, live.RateMax));
        Assert.Equal(engine.PeakWeight, new StreamRateMonitor(StreamOptions.Default with { RrLivePeakWeight = null }).RrLive.PeakWeight);
    }

    [Fact]
    public void 분당_15회_호흡은_15초_창에서_15_근처()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new StreamRateMonitor();
        StreamReading? r = null;
        for (int sec = 1; sec <= 16; sec++) r = monitor.Update(Upto(face, chest, sec), sec);
        Assert.Equal(15, r!.RrWindowSec);
        Assert.InRange(r.Rr.Bpm!.Value, 14, 16);
    }

    [Fact]
    public void 호흡은_정해진_때만_다시_계산하고_사이에는_값을_유지한다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new StreamRateMonitor();
        var windows = new List<(int Sec, double? Win)>();
        for (int sec = 13; sec <= 30; sec++)
        {
            var r = monitor.Update(Upto(face, chest, sec), sec);
            windows.Add((sec, r.RrWindowSec));
        }
        // 13초(창 13) → 15초(창 15) → 20초(창 20) → 25초(창 25) → 29초부터 창 30(측정 전체)
        // stream.py test_rr_win25.py와 같은 기대값(20초 → 20, 25초 → 25, 30초 → 30)
        Assert.Equal(13, windows.Single(w => w.Sec == 14).Win);
        Assert.Equal(15, windows.Single(w => w.Sec == 15).Win);
        Assert.Equal(15, windows.Single(w => w.Sec == 19).Win);
        Assert.Equal(20, windows.Single(w => w.Sec == 20).Win);
        Assert.Equal(20, windows.Single(w => w.Sec == 24).Win);
        Assert.Equal(25, windows.Single(w => w.Sec == 25).Win);
        Assert.Equal(25, windows.Single(w => w.Sec == 28).Win);
        Assert.Equal(30, windows.Single(w => w.Sec == 29).Win);
        Assert.Equal(30, windows.Single(w => w.Sec == 30).Win);
    }

    [Fact]
    public void 휴대폰처럼_0_2초씩_어긋나게_불러도_측정이_끝나기_전에_30초_창으로_계산한다()
    {
        // 2026-11-19 실기기: 화면이 13.2, 14.2 … 29.3초에 불렀고 측정은 30.0초에 끝나 30초 창 계산(예정 30.2초)이 한 번도 없었다
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new StreamRateMonitor();
        StreamReading? r = null;
        for (int k = 0; k <= 29; k++)
        {
            double sec = k + 0.25;
            r = monitor.Update(Upto(face, chest, sec), sec);
        }
        Assert.Equal(30, r!.RrWindowSec);
        Assert.InRange(r.Rr.Bpm!.Value, 14, 16);
    }

    [Fact]
    public void 가슴_상자를_쓸_수_없으면_호흡은_가슴을_맞추라고_알린다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new StreamRateMonitor();
        var r = monitor.Update(Upto(face, chest, 13, chestAt: _ => false), 13);
        Assert.Equal(LiveStatus.Unclear, r.Rr.Status);
        Assert.Equal(HoldReason.RoiLost, r.Rr.Reason);
    }

    /// <summary>문제 코드(PR #44): 1초마다 기록되고, 측정 끝 요약은 마지막 상태의 가장 심각한 문제 + 횟수</summary>
    [Fact]
    public void 가슴_상자를_못_쓰면_호흡_문제는_NO_CHEST이고_요약에_남는다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new StreamRateMonitor();
        StreamReading? r = null;
        for (int sec = 1; sec <= 20; sec++) r = monitor.Update(Upto(face, chest, sec, _ => false), sec);
        Assert.Equal(MeasurementIssue.NoChest, r!.RrIssue);
        var issues = monitor.FinalIssues();
        Assert.Equal(MeasurementIssue.NoChest, issues.Main);
        Assert.Equal(8, issues.RrCounts[MeasurementIssue.NoChest]);   // 13~20초
    }

    [Fact]
    public void 깨끗한_신호는_끝에_문제가_없다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new StreamRateMonitor();
        StreamReading? r = null;
        for (int sec = 1; sec <= 30; sec++) r = monitor.Update(Upto(face, chest, sec), sec);
        Assert.Null(r!.HrIssue);
        Assert.Null(r.RrIssue);
        Assert.Null(monitor.FinalIssues().Main);
    }

    [Fact]
    public void 파형은_맥박_2초_호흡은_바로_그리고_값은_마이너스1에서_1_사이다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        Assert.Null(StreamWave.Pulse(Upto(face, chest, 1.5)));

        var pulse = StreamWave.Pulse(Upto(face, chest, 20))!;
        var breath = StreamWave.Breath(Upto(face, chest, 20))!;
        Assert.All(pulse.Where(float.IsFinite), v => Assert.InRange(v, -1.0001f, 1.0001f));
        Assert.All(breath.Where(float.IsFinite), v => Assert.InRange(v, -1.0001f, 1.0001f));
        Assert.True(pulse.All(float.IsFinite));    // 6초가 다 찼으므로 빈칸 없음
        Assert.True(breath.All(float.IsFinite));   // 15초가 다 찼으므로 빈칸 없음
    }

    [Fact]
    public void 봉우리_찾기는_scipy와_같은_규칙을_따른다()
    {
        // 평평한 꼭대기는 가운데(내림), 끝점은 봉우리가 아님
        Assert.Equal([2, 6], Peaks.Find([0, 1, 3, 1, 0, 2, 2, 2, 2, 0]));
        // distance: 높은 봉우리(인덱스 3)가 가까운 낮은 봉우리(1, 5)를 지운다
        Assert.Equal([3], Peaks.Find([0, 2, 0, 5, 0, 2, 0], distance: 3));
        Assert.Equal([1, 3, 5], Peaks.Find([0, 2, 0, 5, 0, 2, 0], distance: 2));
        // prominence: 큰 봉우리 옆 작은 흔들림(4.8, 왼쪽 골짜기 4.5 → 솟은 정도 0.3)은 1.0 기준에서 빠진다
        Assert.Equal([1], Peaks.Find([0, 5, 4.5, 4.8, 0], prominence: 1.0));
        Assert.Equal(0.3, Peaks.Prominence([0, 5, 4.5, 4.8, 0], 3), 9);
        Assert.Equal(5.0, Peaks.Prominence([0, 5, 4.5, 4.8, 0], 1), 9);
    }
}
