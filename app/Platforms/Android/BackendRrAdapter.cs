using System.Diagnostics;
using System.Globalization;
using WaveEye.Analysis;
using WaveEye.Services.OnDevice;

namespace WaveEye.Platforms.Android;

/// <summary>
/// 휴대폰 호흡수 어댑터. 측정 화면이 모은 "가슴 상자 흑백 96×48" 프레임으로 호흡수를 낸다.
/// 서버 엔진(ai/engine/analyze.py)과 같은 순서:
///   ① 연속한 두 프레임마다 OpenCV Farneback(같은 설정) → 세로 움직임 중앙값 (= 엔진 _chest_signal)
///   ② 그 신호를 20초 구간 3개로 나눠 주파수 분석 → 판정 (= 엔진 _estimate·_judge, engine-0.2 설정)
/// 휴대폰에서만 더하는 것:
///   - 카메라 센서 시각으로 끊김·간격 흔들림 보정(라이브러리 TimestampsSec)
///   - 가슴 상자가 화면 밖이던 프레임은 "가슴 없음" → 구간의 절반 넘게 없으면 서버처럼 "얼굴 인식 부족"(ROI_LOST)
/// </summary>
public sealed class BackendRrAdapter : IRespirationEstimator
{
    const string Tag = "WaveEye/rr";

    public string Name => "OpenCV Farneback + WaveEye.Analysis (engine-0.2)";

    public SignalEstimate EstimateRr(IReadOnlyList<byte[]?> chest, IReadOnlyList<RgbSample> samples, double fps)
    {
        int n = Math.Min(chest.Count, samples.Count);
        if (n < 2 || !(fps > 0)) return SignalEstimate.Failed("VIDEO_TOO_SHORT");

        // ① 프레임 쌍마다 가슴 세로 움직임. 쌍마다 따로 계산할 수 있어 폰의 여러 코어로 나눠 동시에 한다.
        OpenCvFlow.EnsureLoaded();
        var motion = new double[n - 1];
        var watch = Stopwatch.StartNew();
        Parallel.For(0, n - 1, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, k =>
        {
            var a = chest[k];
            var b = chest[k + 1];
            motion[k] = a is null || b is null ? 0.0 : OpenCvFlow.MedianVerticalFlow(a, b, ChestImage.Width, ChestImage.Height);
        });
        double flowMs = watch.Elapsed.TotalMilliseconds;

        // ② 라이브러리 분석. 얼굴 색(rgb)도 함께 넣지만 여기서는 호흡 결과만 쓴다(심박은 BackendHrAdapter).
        var rgb = new Rgb[n];
        var times = new double[n];
        var present = new List<(int Frame, bool Detected)>(n);
        long t0 = samples[0].TimestampNs;
        for (int i = 0; i < n; i++)
        {
            rgb[i] = new Rgb((float)samples[i].R, (float)samples[i].G, (float)samples[i].B);
            times[i] = (samples[i].TimestampNs - t0) / 1e9;
            present.Add((i, chest[i] is not null));
        }
        var result = RppgAnalyzer.Analyze(new AnalysisInput(fps, n, rgb, present, motion, times));
        var rr = result.Summary.FirstOrDefault(s => s.SignalType == "RR");

        // 서버 결과와 맞춰 볼 수 있게 구간별 값을 휴대폰 기록(logcat)에 남긴다(개인 정보 없음: 숫자만)
        var inv = CultureInfo.InvariantCulture;
        var segs = string.Join(" / ", result.Segments.Where(s => s.SignalType == "RR").Select(s =>
            s.Status == SegmentStatus.Valid
                ? $"{s.Value?.ToString(inv)} (ratio {s.PeakRatio?.ToString("0.00", inv)})"
                : $"{s.HoldReason} (raw {s.RateRaw?.ToString("0.0", inv) ?? "-"})"));
        global::Android.Util.Log.Info(Tag,
            $"프레임 {n}장 · 가슴 없음 {present.Count(p => !p.Detected)}장 · Farneback {flowMs.ToString("0", inv)}ms" +
            $" · 호흡수 {rr?.MeanValue?.ToString(inv) ?? "-"} ({rr?.ValidCount ?? 0}/{rr?.TotalCount ?? 0}) · 구간 {segs}");

        return SignalEstimate.From(result, "RR");
    }
}
