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

        var reading = monitor.Update(Slice(face, chest, 3.2, 20), 3.2);

        Assert.Equal(LiveStatus.Collecting, reading.Hr.Status);
        Assert.Equal(2, reading.Hr.SecondsLeft);   // 미리 보기(5초)까지 1.8초 → 올림 2
        Assert.Equal(LiveStatus.Collecting, reading.Rr.Status);
        Assert.Equal(10, reading.Rr.SecondsLeft);  // 13초까지 9.8초 → 10
    }

    [Fact]
    public void 기록기가_아직_아무것도_주지_않아도_오류_없이_기다린다()
    {
        var reading = new LiveRateMonitor().Update(null, 0);

        Assert.Equal(LiveStatus.Collecting, reading.Hr.Status);
        Assert.Equal(5, reading.Hr.SecondsLeft);
        Assert.Equal(13, reading.Rr.SecondsLeft);
    }

    [Theory]
    [InlineData(72, 15)]
    [InlineData(55, 12)]
    [InlineData(110, 20)]
    [InlineData(72, 9)]
    [InlineData(72, 10)]
    public void 일초마다_계산하면_심박은_5초에_미리_보기_8초부터_진하게_호흡은_13초부터_정답_근처를_보여_준다(double hr, double rr)
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, hr);
        var chest = AnalyzerTests.FakeChest(Fps, 31, rr);
        var monitor = new LiveRateMonitor();

        for (int sec = 1; sec <= 30; sec++)
        {
            var reading = monitor.Update(Slice(face, chest, sec, monitor.Options.SnapshotSec), sec);
            output.WriteLine($"{sec,2}초: 심박 {reading.Hr.Status} {reading.Hr.Bpm} · 호흡 {reading.Rr.Status} {reading.Rr.Bpm}");

            if (sec < 5) Assert.Equal(LiveStatus.Collecting, reading.Hr.Status);
            else if (sec < 8)
            {
                // 미리 보기(5~7초): 흐린 숫자. 구간이 더 짧아 ±5까지 허용
                Assert.Equal(LiveStatus.Preview, reading.Hr.Status);
                Assert.InRange(reading.Hr.Bpm!.Value, hr - 5, hr + 5);
            }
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

    [Fact]
    public void 맥박이_약해_뚜렷함이_낮아도_매초_비슷한_값이면_숫자를_보여_준다()
    {
        // 실기기처럼 맥박이 약한 신호(가짜 얼굴의 맥박 크기를 1/8로). 엄격한 기준만 쓰면 22번 중 4번만 숫자가 나온다
        var face = AnalyzerTests.FakeFace(Fps, 31, 72, seed: 5, pulse: 0.05);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        var monitor = new LiveRateMonitor();
        var strict = new LiveRateMonitor(new LiveOptions(HrLoosePeakRatioMin: 9));
        int shown = 0, shownStrict = 0, total = 0;

        for (int sec = 1; sec <= 29; sec++)
        {
            var hr = monitor.Update(Slice(face, chest, sec, 20), sec).Hr;
            var hrStrict = strict.Update(Slice(face, chest, sec, 20), sec).Hr;
            if (sec < 8) continue;
            total++;
            if (hrStrict.Status == LiveStatus.Value) shownStrict++;
            if (hr.Status != LiveStatus.Value) continue;
            shown++;
            Assert.InRange(hr.Bpm!.Value, 68, 76);
        }
        output.WriteLine($"약한 맥박 {total}번 중 숫자: 엄격만 {shownStrict}번 → 연달아 비슷함 포함 {shown}번");
        Assert.True(shown >= shownStrict * 2, $"엄격만 {shownStrict}, 포함 {shown}");
        Assert.True(shown >= total / 2, $"{shown}/{total}");
    }

    [Fact]
    public void 미리_보기_값이_믿기_어려우면_숫자_대신_진한_숫자까지_남은_초를_보여_준다()
    {
        var rng = new Random(3);
        var face = Enumerable.Range(0, 31 * 60)
            .Select(_ => new Rgb((float)(150 + rng.NextDouble()), (float)(110 + rng.NextDouble()), (float)(95 + rng.NextDouble())))
            .ToArray();
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);

        var hr = new LiveRateMonitor().Update(Slice(face, chest, 6.2, 20), 6.2).Hr;

        Assert.Equal(LiveStatus.Collecting, hr.Status);
        Assert.Equal(2, hr.SecondsLeft);   // 8초까지 1.8초
        Assert.Null(hr.Bpm);
    }

    /// <summary>잡음뿐인 얼굴 색(맥박 없음)</summary>
    private static Rgb[] NoiseFace(int seed) =>
        Enumerable.Range(0, 31 * 60).Select(_ => 0).Aggregate((Rng: new Random(seed), List: new List<Rgb>()), (acc, _) =>
        {
            acc.List.Add(new Rgb((float)(150 + acc.Rng.NextDouble()), (float)(110 + acc.Rng.NextDouble()), (float)(95 + acc.Rng.NextDouble())));
            return acc;
        }).List.ToArray();

    [Fact]
    public void 잡음뿐인_얼굴은_진한_숫자가_거의_나오지_않고_흐린_숫자도_적다()
    {
        // 최종 결과 기준(0.25)만 쓰면 짧은 구간에서는 잡음 30개 중 대부분이 숫자로 나왔다 → 실시간용 기준을 높인 이유.
        // 화면처럼 1초마다 부른다(구간이 90% 겹쳐 잡음도 연달아 비슷하게 나올 수 있으므로 실제와 같은 조건으로).
        // 실기기 약한 맥박을 위해 "연달아 비슷함"(진한 숫자)·흐린 숫자도 쓰므로 0은 아니다
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        int solid = 0, gray = 0, total = 0;
        for (int seed = 1; seed <= 30; seed++)
        {
            var face = NoiseFace(seed);
            var monitor = new LiveRateMonitor();
            for (int sec = 1; sec <= 29; sec++)
            {
                var hr = monitor.Update(Slice(face, chest, sec, 20), sec).Hr;
                if (sec < 5) continue;
                total++;
                if (hr.Status == LiveStatus.Value) solid++;
                if (hr.Status == LiveStatus.Preview) gray++;
            }
        }
        output.WriteLine($"잡음 {total}번 중 진한 숫자 {solid}번 · 흐린 숫자 {gray}번");
        Assert.InRange(solid, 0, total / 10);           // 진한 숫자 10% 이하(현재 약 6%)
        Assert.InRange(solid + gray, 0, total * 35 / 100); // 흐린 숫자 포함 35% 이하(현재 약 27%)
    }

    [Theory]
    [InlineData(0.04)]
    [InlineData(0.05)]
    public void 맥박이_더_약하면_흐린_숫자로라도_정답_근처를_보여_준다(double pulse)
    {
        // 두 번째 실기기 측정처럼 뚜렷함이 0.33~0.49로 낮은 경우. 진한 숫자 기준은 못 넘어도 흐린 숫자("추정 중")로 보여 준다
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);
        int solid = 0, gray = 0, grayOff = 0, total = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var face = AnalyzerTests.FakeFace(Fps, 31, 72, seed: seed, pulse: pulse);
            var monitor = new LiveRateMonitor();
            for (int sec = 1; sec <= 29; sec++)
            {
                var hr = monitor.Update(Slice(face, chest, sec, 20), sec).Hr;
                if (sec < 8) continue;
                total++;
                if (hr.Status == LiveStatus.Value) solid++;
                if (hr.Status != LiveStatus.Preview) continue;
                gray++;
                if (Math.Abs(hr.Bpm!.Value - 72) > 4) grayOff++;
            }
        }
        output.WriteLine($"맥박 {pulse}: {total}번 중 진한 숫자 {solid} · 흐린 숫자 {gray}(4 넘게 틀림 {grayOff})");
        Assert.True(gray > 0);
        Assert.True(solid + gray >= total / 2, $"{solid}+{gray}/{total}");
        Assert.InRange(grayOff, 0, gray / 5);   // 흐린 숫자도 대부분은 정답 ±4 안
    }

    [Fact]
    public void 잡음뿐인_가슴_움직임은_호흡_숫자가_거의_나오지_않는다()
    {
        // 화면처럼 1초마다 부른다(흐린 숫자는 연달아 비슷한지를 보므로 실제와 같은 조건으로)
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        int solid = 0, gray = 0, total = 0;
        for (int seed = 1; seed <= 30; seed++)
        {
            var rng = new Random(seed);
            var chest = Enumerable.Range(0, 31 * 60).Select(_ => (rng.NextDouble() - 0.5) * 0.05).ToArray();
            var monitor = new LiveRateMonitor();
            for (int sec = 1; sec <= 29; sec++)
            {
                var rr = monitor.Update(Slice(face, chest, sec, 20), sec).Rr;
                if (sec < 13) continue;
                total++;
                if (rr.Status == LiveStatus.Value) solid++;
                if (rr.Status == LiveStatus.Preview) gray++;
            }
        }
        output.WriteLine($"가슴 잡음 {total}번 중 진한 숫자 {solid}번 · 흐린 숫자 {gray}번");
        // 호흡은 진짜 신호와 잡음이 조금 겹쳐 0으로 만들 수 없다(최종 기준 0.25면 20초 구간에서 30개 중 22개가 통과)
        // 범위 밖 값이면 직전 숫자를 2초 유지하므로(HoldSec) 잡음이 한 번 통과하면 조금 더 오래 보인다: 진한 숫자 7% → 약 11%
        Assert.InRange(solid, 0, total * 12 / 100);         // 진한 숫자 12% 이하(현재 약 11%, 유지 없으면 7%)
        Assert.InRange(solid + gray, 0, total * 18 / 100);  // 흐린 숫자 포함 18% 이하(현재 약 16%)
    }

    [Fact]
    public void 호흡이_약해_뚜렷함이_낮아도_매초_비슷하면_흐린_숫자로_보여_준다()
    {
        // 실기기(2026-11-18 14:41, 직접 센 호흡 분당 24회)처럼 계산값은 일정한데 뚜렷함이 0.4~0.66인 경우를 흉내 낸다
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        int solid = 0, gray = 0, grayOff = 0, strictOnly = 0, total = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var rng = new Random(seed);
            var chest = Enumerable.Range(0, 31 * 60)
                .Select(i => 0.008 * Math.Cos(2 * Math.PI * 24 / 60.0 * i / Fps) + (rng.NextDouble() - 0.5) * 0.05).ToArray();
            var monitor = new LiveRateMonitor();
            var strict = new LiveRateMonitor(new LiveOptions(RrHintPeakRatioMin: 9, HoldSec: 0));
            for (int sec = 1; sec <= 29; sec++)
            {
                var rr = monitor.Update(Slice(face, chest, sec, 20), sec).Rr;
                var rrStrict = strict.Update(Slice(face, chest, sec, 20), sec).Rr;
                if (sec < 13) continue;
                total++;
                if (rrStrict.Status is LiveStatus.Value or LiveStatus.Preview) strictOnly++;
                if (rr.Status == LiveStatus.Value) solid++;
                if (rr.Status != LiveStatus.Preview) continue;
                gray++;
                if (Math.Abs(rr.Bpm!.Value - 24) > 2) grayOff++;
            }
        }
        output.WriteLine($"약한 호흡 {total}번 중: 흐린 숫자 없이 {strictOnly}번 → 진한 {solid} + 흐린 {gray}번(2 넘게 틀림 {grayOff})");
        Assert.True(solid + gray >= total * 6 / 10, $"{solid}+{gray}/{total}");
        Assert.True(solid + gray >= strictOnly * 3 / 2, $"엄격만 {strictOnly}, 포함 {solid + gray}");
        Assert.InRange(grayOff, 0, gray / 10);
    }

    [Fact]
    public void 진한_숫자_뒤에_범위_밖_값이_끼면_2초까지_직전_숫자를_유지하고_가슴이_안_보이면_바로_알린다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var good = AnalyzerTests.FakeChest(Fps, 31, 20);
        var slow = AnalyzerTests.FakeChest(Fps, 31, 6);   // 분당 6회 → 허용 범위(8~28) 밖
        var monitor = new LiveRateMonitor();

        var shown = monitor.Update(Slice(face, good, 20, 20), 20).Rr;
        Assert.Equal(LiveStatus.Value, shown.Status);

        // 20초 이후 구간을 범위 밖 신호로 바꿔 넣는다(Slice는 구간 전체를 그 신호에서 자르므로 계산값이 범위 밖이 된다)
        var held1 = monitor.Update(Slice(face, slow, 21, 20), 21).Rr;
        var held2 = monitor.Update(Slice(face, slow, 22, 20), 22).Rr;
        var gone = monitor.Update(Slice(face, slow, 23, 20), 23).Rr;
        output.WriteLine($"21초 {held1.Status}/{held1.Bpm}/{held1.Raw:0.0} · 22초 {held2.Status} · 23초 {gone.Status}/{gone.Raw:0.0}");

        Assert.Equal(LiveStatus.Value, held1.Status);
        Assert.True(held1.Held);
        Assert.Equal(shown.Bpm, held1.Bpm);
        Assert.Equal(LiveStatus.Value, held2.Status);
        Assert.Equal(LiveStatus.Unclear, gone.Status);   // 3초째에는 "--"

        // 가슴이 안 보이면 유지하지 않는다
        var m2 = new LiveRateMonitor();
        Assert.Equal(LiveStatus.Value, m2.Update(Slice(face, good, 20, 20), 20).Rr.Status);
        var lost = m2.Update(Slice(face, good, 21, 20, chestAt: _ => false), 21).Rr;
        Assert.Equal(HoldReason.RoiLost, lost.Reason);
        Assert.Equal(LiveStatus.Unclear, lost.Status);
    }

    // ── 파형 ─────────────────────────────────────────────────

    /// <summary>파형이 0을 몇 번 지나는지(오르내림 1번 = 2번). 그리지 않는 칸(NaN)은 건너뛴다</summary>
    private static int ZeroCrossings(float[] wave)
    {
        var v = wave.Where(x => !float.IsNaN(x)).ToArray();
        int n = 0;
        for (int i = 1; i < v.Length; i++) if (Math.Sign(v[i]) != Math.Sign(v[i - 1]) && v[i] != 0) n++;
        return n;
    }

    [Fact]
    public void 맥박_파형은_25초부터_그리고_최근_4초에_맥박_수만큼_오르내린다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);

        Assert.Null(LiveWave.Pulse(Slice(face, chest, 2.0, 20)));

        var wave = LiveWave.Pulse(Slice(face, chest, 10, 20))!;
        output.WriteLine($"맥박 파형 0 지남 {ZeroCrossings(wave)}번");
        Assert.Equal(120, wave.Length);
        Assert.All(wave, x => Assert.InRange(x, -1.0001f, 1.0001f));   // NaN이면 실패 → 4초가 모두 채워짐
        Assert.Contains(wave, x => Math.Abs(x) > 0.99f);              // 가장 큰 값이 ±1
        // 72회/분 × 4초 = 4.8번 오르내림 → 0을 약 9.6번 지남
        Assert.InRange(ZeroCrossings(wave), 7, 12);
    }

    [Fact]
    public void 호흡_파형은_4초부터_그리고_최근_10초에_호흡_수만큼_오르내린다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);

        Assert.Null(LiveWave.Breath(Slice(face, chest, 3.0, 20)));

        var wave = LiveWave.Breath(Slice(face, chest, 16, 20))!;
        output.WriteLine($"호흡 파형 0 지남 {ZeroCrossings(wave)}번");
        Assert.All(wave, x => Assert.InRange(x, -1.0001f, 1.0001f));
        // 15회/분 × 10초 = 2.5번 오르내림 → 0을 약 5번 지남
        Assert.InRange(ZeroCrossings(wave), 3, 7);
    }

    [Fact]
    public void 아직_짧으면_파형은_오른쪽부터_채우고_왼쪽은_비워_둔다()
    {
        var face = AnalyzerTests.FakeFace(Fps, 31, 72);
        var chest = AnalyzerTests.FakeChest(Fps, 31, 15);

        var wave = LiveWave.Pulse(Slice(face, chest, 3.0, 20))!;   // 3초 치 → 4초 화면의 약 3/4

        Assert.True(float.IsNaN(wave[0]));
        Assert.False(float.IsNaN(wave[^1]));
        int drawn = wave.Count(x => !float.IsNaN(x));
        Assert.InRange(drawn, 80, 100);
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
