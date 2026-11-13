using System.Text.Json;
using Xunit.Abstractions;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 정답지와 단계별 비교. 단계마다 나눠서 보면 결과가 다를 때 어느 단계에서 달라졌는지 바로 알 수 있다.
/// 각 정답지는 만들 때 쓴 엔진 설정(meta.json의 config, 예: engine-0.1 / 0.2)으로 계산해 비교한다.
///
/// 허용 오차(상대 오차 = 가장 큰 차이 ÷ 정답 값의 최대 크기)
///   - 필터 계수: 1e-12   (같은 공식, cos·sin 함수 차이 정도만)
///   - 신호 단계: 1e-6    (파이썬 POS에 float32 계산이 섞여 있고, 추세 제거를 역행렬 대신 띠 행렬 풀이로 계산)
///   - 최종 심박수·호흡수·판정: 완전히 같아야 함
///
/// 호흡은 오차를 더 넓게 둔다(신호 1e-4, peak_ratio 1e-5).
///   호흡 대역(0.1~0.5Hz)은 초당 30~60장에 비해 매우 느려서, 3차 필터 계수(b, a 형태)가 아주 민감하다.
///   계수 차이가 컴퓨터 표현 한계(1e-16)여도 필터 결과가 1e-7~1e-6, peak_ratio가 1e-7 정도 달라진다(2026-11-12 측정).
///   파이썬끼리도 컴퓨터가 다르면 같은 정도로 달라질 수 있는 크기이고, 판정 기준(0.25)을 바꿀 수 없는 크기다.
///   호흡수 값과 판정은 완전히 같은지 그대로 확인한다.
/// </summary>
public class GoldenStageTests(ITestOutputHelper output)
{
    private const double CoefTol = 1e-12;
    private const double SignalTol = 1e-6;
    private const double RatioTol = 1e-9;
    private const double RrSignalTol = 1e-4;
    private const double RrRatioTol = 1e-5;

    public static TheoryData<string> Videos => GoldenVideo.All();

    [Theory]
    [MemberData(nameof(Videos))]
    public void 필터_계수가_scipy와_같다(string dir)
    {
        var v = GoldenVideo.Load(dir);
        var cfg = v.Config;
        foreach (var seg in Measured(v.HrSegments))
        {
            var (pb, pa) = Butterworth.Bandpass(1, 0.75 / v.Fps * 2, 3.0 / v.Fps * 2);
            AssertClose(seg.Doubles("pos_filter_b"), pb, CoefTol, $"{v} POS 필터 b");
            AssertClose(seg.Doubles("pos_filter_a"), pa, CoefTol, $"{v} POS 필터 a");
            var (eb, ea) = Butterworth.Bandpass(3, cfg.Hr.BandLowHz / (v.Fps / 2), cfg.Hr.BandHighHz / (v.Fps / 2));
            AssertClose(seg.Doubles("estimate_filter_b"), eb, CoefTol, $"{v} 심박 추정 필터 b");
            AssertClose(seg.Doubles("estimate_filter_a"), ea, CoefTol, $"{v} 심박 추정 필터 a");
        }
        foreach (var seg in Measured(v.RrSegments))
        {
            var (eb, ea) = Butterworth.Bandpass(3, cfg.Rr.BandLowHz / (v.Fps / 2), cfg.Rr.BandHighHz / (v.Fps / 2));
            AssertClose(seg.Doubles("estimate_filter_b"), eb, CoefTol, $"{v} 호흡 추정 필터 b");
            AssertClose(seg.Doubles("estimate_filter_a"), ea, CoefTol, $"{v} 호흡 추정 필터 a");
        }
    }

    [Theory]
    [MemberData(nameof(Videos))]
    public void POS_단계별_신호가_같다(string dir)
    {
        var v = GoldenVideo.Load(dir);
        foreach (var seg in Measured(v.HrSegments))
        {
            int i0 = seg.GetProperty("i0").GetInt32(), i1 = seg.GetProperty("i1").GetInt32();
            var csv = Path.Combine(dir, seg.GetProperty("csv").GetString()!);
            var stages = Pos.ComputeStages(v.Rgb.AsSpan(i0, i1 - i0), v.Fps);

            Assert.Equal(seg.GetProperty("pos_window_frames").GetInt32(), stages.WindowFrames);
            AssertClose(GoldenVideo.Column(csv, 1), stages.Raw, SignalTol, $"{v} 구간{Index(seg)} POS 원신호");
            AssertClose(GoldenVideo.Column(csv, 2), stages.Detrended, SignalTol, $"{v} 구간{Index(seg)} 추세 제거");
            AssertClose(GoldenVideo.Column(csv, 3), stages.Bvp, SignalTol, $"{v} 구간{Index(seg)} POS 필터(BVP)");
        }
    }

    [Theory]
    [MemberData(nameof(Videos))]
    public void 심박수_추정이_같다(string dir)
    {
        // 정답지의 BVP를 그대로 넣어 "추정" 단계만 따로 확인한다
        var v = GoldenVideo.Load(dir);
        foreach (var seg in Measured(v.HrSegments))
        {
            var csv = Path.Combine(dir, seg.GetProperty("csv").GetString()!);
            var est = RateEstimator.Run(GoldenVideo.Column(csv, 3), v.Fps, v.Config.Hr);
            AssertClose(GoldenVideo.Column(csv, 4), est.Filtered, SignalTol, $"{v} 구간{Index(seg)} 추정 필터");
            AssertEstimate(seg, est, v.Config.Hr, $"{v} 심박 구간{Index(seg)}");
        }
    }

    [Theory]
    [MemberData(nameof(Videos))]
    public void 호흡수_추정이_같다(string dir)
    {
        var v = GoldenVideo.Load(dir);
        foreach (var seg in Measured(v.RrSegments))
        {
            var csv = Path.Combine(dir, seg.GetProperty("csv").GetString()!);
            var est = RateEstimator.Run(GoldenVideo.Column(csv, 1), v.Fps, v.Config.Rr);
            AssertClose(GoldenVideo.Column(csv, 2), est.Filtered, RrSignalTol, $"{v} 호흡 구간{Index(seg)} 추정 필터");
            AssertEstimate(seg, est, v.Config.Rr, $"{v} 호흡 구간{Index(seg)}", RrRatioTol);
        }
    }

    [Theory]
    [MemberData(nameof(Videos))]
    public void 전체_분석_결과가_엔진과_같다(string dir)
    {
        // 평균 색 + 얼굴 검출 기록 + 가슴 움직임만 넣고 처음부터 끝까지 계산 → 엔진 result.json과 비교
        var v = GoldenVideo.Load(dir);
        var result = RppgAnalyzer.Analyze(new AnalysisInput(v.Fps, v.FrameCount, v.Rgb, v.FaceChecks, v.Flow), v.Config);

        Assert.Equal(v.Result.GetProperty("status").GetString(), result.Status);
        var expected = v.Result.GetProperty("segments").EnumerateArray().ToList();
        Assert.Equal(expected.Count, result.Segments.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            var e = expected[i];
            var a = result.Segments[i];
            string where = $"{v} {a.SignalType} {a.StartMs}~{a.EndMs}ms";
            Assert.True(e.GetProperty("signal_type").GetString() == a.SignalType, where);
            Assert.True(e.GetProperty("start_ms").GetInt32() == a.StartMs, $"{where} 시작");
            Assert.True(e.GetProperty("end_ms").GetInt32() == a.EndMs, $"{where} 끝");
            Assert.True(e.GetProperty("status").GetString() == a.Status, $"{where} 판정: 엔진 {e.GetProperty("status")} / C# {a.Status}");
            Assert.True(e.StringOrNull("hold_reason") == a.HoldReason, $"{where} 이유: 엔진 {e.StringOrNull("hold_reason")} / C# {a.HoldReason}");
            Assert.True(e.NumberOrNull("value") == a.Value, $"{where} 값: 엔진 {e.NumberOrNull("value")} / C# {a.Value}");
        }

        var expectedSummary = v.Result.GetProperty("summary").EnumerateArray().ToList();
        for (int i = 0; i < expectedSummary.Count; i++)
        {
            var e = expectedSummary[i];
            var a = result.Summary[i];
            Assert.Equal(e.GetProperty("signal_type").GetString(), a.SignalType);
            Assert.Equal(e.NumberOrNull("mean_value"), a.MeanValue);
            Assert.Equal(e.GetProperty("valid_count").GetInt32(), a.ValidCount);
            Assert.Equal(e.GetProperty("total_count").GetInt32(), a.TotalCount);
        }
        output.WriteLine($"{v}: " + string.Join(" · ", result.Summary.Select(s => $"{s.SignalType} {s.MeanValue} ({s.ValidCount}/{s.TotalCount})")));
    }

    // ---------- 도우미 ----------

    /// <summary>값을 계산한 구간만 (얼굴 인식 부족 등으로 계산을 건너뛴 구간은 비교할 신호가 없다)</summary>
    private static IEnumerable<JsonElement> Measured(JsonElement segments) =>
        segments.EnumerateArray().Where(s => s.TryGetProperty("csv", out _));

    private static int Index(JsonElement seg) => seg.GetProperty("index").GetInt32();

    private void AssertEstimate(JsonElement seg, RateEstimator.Estimate est, BandConfig p, string where, double ratioTol = RatioTol)
    {
        double? expectedRate = seg.NumberOrNull("bpm_raw");
        Assert.True(expectedRate == est.Rate, $"{where} 분당 횟수: 엔진 {expectedRate:R} / C# {est.Rate:R}");
        double expectedRatio = seg.GetProperty("peak_ratio").GetDouble();
        output.WriteLine($"{where} peak_ratio 차이: {Math.Abs(expectedRatio - est.PeakRatio):E2}");
        Assert.True(Math.Abs(expectedRatio - est.PeakRatio) <= ratioTol, $"{where} peak_ratio: 엔진 {expectedRatio:R} / C# {est.PeakRatio:R}");
        var (status, reason) = RppgAnalyzer.Judge(est.Rate, est.PeakRatio, p);
        Assert.Equal(seg.GetProperty("status").GetString(), status);
        Assert.Equal(seg.StringOrNull("hold_reason"), reason);
    }

    private void AssertClose(double[] expected, double[] actual, double tol, string what)
    {
        Assert.True(expected.Length == actual.Length, $"{what}: 길이 엔진 {expected.Length} / C# {actual.Length}");
        double maxAbs = 0, maxDiff = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            maxAbs = Math.Max(maxAbs, Math.Abs(expected[i]));
            maxDiff = Math.Max(maxDiff, Math.Abs(expected[i] - actual[i]));
        }
        double rel = maxAbs > 0 ? maxDiff / maxAbs : maxDiff;
        output.WriteLine($"{what}: 상대 오차 {rel:E2}");
        Assert.True(rel <= tol, $"{what}: 상대 오차 {rel:E2} > 허용 {tol:E0}");
    }
}
