using System.Numerics;

namespace WaveEye.Analysis;

/// <summary>
/// 버터워스 대역 통과 필터의 계수(b, a)를 만든다. scipy.signal.butter(order, [lo, hi], btype="band")와 같은 순서로 계산한다.
/// 대역 통과 필터: 정해진 주파수 범위(예: 심박 0.7~3Hz)만 남기고 나머지(느린 조명 변화, 빠른 잡음)를 줄인다.
///
/// 계산 순서 (scipy iirfilter)
///   1) 아날로그 저역 통과 원형의 극점(buttap)
///   2) 주파수 미리 왜곡(pre-warp): warped = 4·tan(π·Wn/2)
///   3) 저역 통과 → 대역 통과 변환(lp2bp_zpk)
///   4) 아날로그 → 디지털 변환(bilinear_zpk, fs=2)
///   5) 영점·극점 → 다항식 계수(zpk2tf)
/// </summary>
public static class Butterworth
{
    /// <summary>
    /// 대역 통과 필터 계수. low·high는 나이퀴스트 주파수(샘플링 주파수의 절반)를 1로 본 값(0~1 사이)이다.
    /// 파이썬과 끝자리까지 같게 하려면 호출하는 쪽도 파이썬과 같은 식으로 low·high를 계산해야 한다
    /// (예: 엔진은 lo / (fs / 2), POS는 0.75 / fs * 2).
    /// </summary>
    public static (double[] B, double[] A) Bandpass(int order, double low, double high)
    {
        if (order < 1) throw new ArgumentOutOfRangeException(nameof(order));
        if (!(low > 0 && high < 1 && low < high))
            throw new ArgumentException("필터 범위는 0 < low < high < 1 이어야 합니다.");

        // 1) buttap: p = -exp(j·π·m / (2N)), m = -N+1, -N+3, ..., N-1
        var poles = new Complex[order];
        for (int i = 0; i < order; i++)
        {
            int m = -order + 1 + 2 * i;
            double theta = Math.PI * m / (2 * order);
            poles[i] = -Complex.Exp(new Complex(0, theta));
        }
        double gain = 1.0;

        // 2) pre-warp (fs = 2)
        const double fs = 2.0;
        double w1 = 2 * fs * Math.Tan(Math.PI * low / fs);
        double w2 = 2 * fs * Math.Tan(Math.PI * high / fs);
        double bw = w2 - w1;
        double wo = Math.Sqrt(w1 * w2);

        // 3) lp2bp_zpk: 극점을 대역폭에 맞게 줄이고, +wo / -wo 쪽으로 복제해 옮긴다. 영점은 원점에 N개
        int degree = order;                         // 저역 통과 원형에는 영점이 없다
        var bpPoles = new Complex[2 * order];
        for (int i = 0; i < order; i++)
        {
            Complex pl = poles[i] * bw / 2;
            Complex root = Complex.Sqrt(pl * pl - wo * wo);
            bpPoles[i] = pl + root;
            bpPoles[order + i] = pl - root;
        }
        var bpZeros = new Complex[degree];          // 모두 0
        gain *= Math.Pow(bw, degree);

        // 4) bilinear_zpk (fs = 2 → fs2 = 4)
        const double fs2 = 2.0 * fs;
        int zDegree = bpPoles.Length - bpZeros.Length;
        var dZeros = new Complex[bpZeros.Length + zDegree];
        var dPoles = new Complex[bpPoles.Length];
        Complex numProd = Complex.One, denProd = Complex.One;
        for (int i = 0; i < bpZeros.Length; i++)
        {
            dZeros[i] = (fs2 + bpZeros[i]) / (fs2 - bpZeros[i]);
            numProd *= fs2 - bpZeros[i];
        }
        for (int i = 0; i < zDegree; i++) dZeros[bpZeros.Length + i] = -Complex.One;   // 무한대 영점 → 나이퀴스트
        for (int i = 0; i < bpPoles.Length; i++)
        {
            dPoles[i] = (fs2 + bpPoles[i]) / (fs2 - bpPoles[i]);
            denProd *= fs2 - bpPoles[i];
        }
        gain *= (numProd / denProd).Real;

        // 5) zpk2tf: b = k·poly(z), a = poly(p). 켤레 복소수 쌍이라 계수는 실수
        var b = Poly(dZeros);
        var a = Poly(dPoles);
        var bReal = new double[b.Length];
        var aReal = new double[a.Length];
        for (int i = 0; i < b.Length; i++) bReal[i] = gain * b[i].Real;
        for (int i = 0; i < a.Length; i++) aReal[i] = a[i].Real;
        return (bReal, aReal);
    }

    /// <summary>np.poly: 근(root)들로 다항식 계수 만들기. [1]에서 시작해 (x - 근)을 하나씩 곱한다(convolve).</summary>
    private static Complex[] Poly(Complex[] roots)
    {
        var c = new Complex[] { Complex.One };
        foreach (var r in roots)
        {
            var next = new Complex[c.Length + 1];
            for (int i = 0; i < c.Length; i++)
            {
                next[i] += c[i];
                next[i + 1] += c[i] * -r;
            }
            c = next;
        }
        return c;
    }
}
