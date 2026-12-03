using System.Numerics;

namespace WaveEye.Analysis;

/// <summary>
/// 신호에서 분당 횟수(심박수·호흡수) 찾기. 엔진의 _estimate와 같은 계산.
///   1) 평균을 빼고 3차 대역 필터(앞뒤로)
///   2) 주파수 분석(periodogram, nfft=16384): 어떤 빠르기의 반복이 얼마나 강한지
///   3) 대역 안에서 가장 강한 빠르기 = 결과. 그 주변(±PeakWidthHz) 힘이 전체에서 차지하는 비율 = peak_ratio(뚜렷함)
///      engine-0.2부터 호흡은 힘을 주파수로 나눈(1/f 가중) 값으로 고른다(BandConfig.PeakWeight).
/// </summary>
public static class RateEstimator
{
    public const int Nfft = 16384;

    public sealed record Estimate(
        double? Rate,            // 분당 횟수. 계산할 수 없으면 null
        double PeakRatio,        // 0~1, 클수록 리듬이 뚜렷함
        double? PeakFreqHz,
        double[] Filtered,
        double[] FilterB, double[] FilterA,
        double[]? Freqs = null,  // 대역 안 주파수(Hz)
        double[]? Power = null); // 그 주파수의 힘(가중 전). 실시간 심박 봉우리 고르기(HighPeakRate)에 쓴다

    // 2π·j/16384의 cos·sin을 미리 계산해 둔 표(주파수 분석을 빠르고 정확하게)
    private static readonly Lazy<(double[] Cos, double[] Sin)> Twiddle = new(() =>
    {
        var cos = new double[Nfft];
        var sin = new double[Nfft];
        for (int j = 0; j < Nfft; j++)
        {
            double angle = 2 * Math.PI * j / Nfft;
            cos[j] = Math.Cos(angle);
            sin[j] = Math.Sin(angle);
        }
        return (cos, sin);
    });

    public static Estimate Run(ReadOnlySpan<double> signal, double fs, BandConfig p)
    {
        // 1) 필터 (엔진: butter(3, [lo / (fs / 2), hi / (fs / 2)]))
        var (b, a) = Butterworth.Bandpass(3, p.BandLowHz / (fs / 2), p.BandHighHz / (fs / 2));
        double mean = NumPyMath.Mean(signal);
        var centered = new double[signal.Length];
        for (int i = 0; i < signal.Length; i++) centered[i] = signal[i] - mean;
        var filtered = Filters.FiltFilt(b, a, centered);

        // 2) periodogram (scipy 기본값: boxcar 창, 평균 빼기, 한쪽 스펙트럼, 밀도 단위)
        int n = Math.Min(filtered.Length, Nfft);
        var x = filtered.AsSpan(0, n);
        double m2 = NumPyMath.Mean(x);
        var xd = new double[n];
        for (int i = 0; i < n; i++) xd[i] = x[i] - m2;

        double step = 1.0 / (Nfft * (1.0 / fs));          // rfftfreq: k × (1 / (n·d)), d = 1/fs
        double scale = 1.0 / (fs * n);
        var (cos, sin) = Twiddle.Value;

        var freqs = new List<double>();
        var power = new List<double>();
        for (int k = 0; k <= Nfft / 2; k++)
        {
            double f = k * step;
            if (f < p.BandLowHz || f > p.BandHighHz) continue;
            // X_k = Σ x[t]·e^(-2πi·k·t/N)  (대역 안의 주파수만 직접 계산)
            double re = 0, im = 0;
            long idx = 0;
            for (int t = 0; t < n; t++)
            {
                re += xd[t] * cos[idx];
                im -= xd[t] * sin[idx];
                idx += k;
                if (idx >= Nfft) idx -= Nfft;
            }
            double pw = (re * re + im * im) * scale;
            if (k != 0 && k != Nfft / 2) pw *= 2;
            freqs.Add(f);
            power.Add(pw);
        }

        var pm = power.ToArray();
        var fr = freqs.ToArray();
        var raw = power.ToArray();
        if (!(NumPyMath.PairwiseSum(pm) > 0)) return new Estimate(null, 0.0, null, filtered, b, a);

        // (engine-0.2) 힘을 주파수^PeakWeight로 나눈다. 엔진과 같은 순서: 힘이 0인지 먼저 본 뒤 가중 →
        // 최고점·비율은 가중한 값으로 계산. PeakWeight가 0이면 1로 나누는 것이라 값이 그대로다.
        for (int i = 0; i < pm.Length; i++) pm[i] = pm[i] / Math.Pow(Math.Max(freqs[i], 1e-9), p.PeakWeight);
        double total = NumPyMath.PairwiseSum(pm);

        // 3) 가장 강한 빠르기 (np.argmax: 같은 값이면 앞의 것)
        int best = 0;
        for (int i = 1; i < pm.Length; i++)
            if (pm[i] > pm[best]) best = i;
        double fpk = freqs[best];

        var near = new List<double>();
        for (int i = 0; i < pm.Length; i++)
            if (Math.Abs(freqs[i] - fpk) <= p.PeakWidthHz) near.Add(pm[i]);
        double ratio = NumPyMath.PairwiseSum(near.ToArray()) / total;
        return new Estimate(fpk * 60.0, ratio, fpk, filtered, b, a, fr, raw);
    }

    /// <summary>
    /// 센 봉우리 중 가장 빠른 것(분당). 재홍 stream.py _pick_high_peak(PR #45, 2026-11-23)와 같은 규칙:
    /// 같은 스펙트럼에서 "양옆보다 크고(오른쪽과 같아도 됨) 가장 센 힘의 frac배 이상"인 봉우리 중 주파수가 가장 높은 것.
    /// 봉우리가 없거나 스펙트럼이 없으면 null(그대로 가장 센 봉우리를 쓴다).
    /// 왜: 심박이 실제보다 낮게(절반 쪽 봉우리로) 나오는 창을 줄인다. 재홍 UBFC 6명: 평균 오차 5.32 → 4.42.
    /// </summary>
    public static double? HighPeakRate(Estimate est, double frac)
    {
        if (est.Freqs is not { } fm || est.Power is not { } pm || pm.Length < 3) return null;
        double max = pm.Max();
        if (!(max > 0)) return null;
        int pick = -1;
        for (int i = 1; i < pm.Length - 1; i++)
            if (pm[i] > pm[i - 1] && pm[i] >= pm[i + 1] && pm[i] >= frac * max) pick = i;   // 뒤로 갈수록 높은 주파수 → 마지막 것
        return pick < 0 ? null : fm[pick] * 60.0;
    }

    /// <summary>
    /// 운동 직후 모드(분당). 재홍 stream.py _pick_post_exercise(PR #118, 2026-12-03)와 같은 규칙:
    /// 같은 스펙트럼의 봉우리("양옆보다 크고, 오른쪽과 같아도 됨")를 센 순서로 k개 고른 뒤 floor(회/분) 미만을 빼고,
    /// 남은 것 중 가장 센 것의 frac배 이상인 봉우리 중 가장 빠른 것. 남는 봉우리가 없으면 null(가장 센 봉우리를 그대로 쓴다).
    /// 왜: 운동 직후 영상에서 틀린 1등이 분당 50~70 구간(호흡·움직임 추정)에 몰려 있었다.
    /// </summary>
    public static double? PostExerciseRate(Estimate est, double floor, double frac, int k = 5)
    {
        if (est.Freqs is not { } fm || est.Power is not { } pm || pm.Length < 3) return null;
        if (!(pm.Max() > 0)) return null;
        var peaks = new List<int>();
        for (int i = 1; i < pm.Length - 1; i++)
            if (pm[i] > pm[i - 1] && pm[i] >= pm[i + 1]) peaks.Add(i);
        // Python sort(key=-힘)는 같은 값이면 원래 순서(낮은 주파수 먼저)를 지킨다 → OrderBy도 안정 정렬
        var cand = peaks.OrderByDescending(i => pm[i]).Take(k).Where(i => fm[i] * 60.0 >= floor).ToList();
        if (cand.Count == 0) return null;
        double max = cand.Max(i => pm[i]);
        return cand.Where(i => pm[i] >= frac * max).Max(i => fm[i] * 60.0);
    }
}
