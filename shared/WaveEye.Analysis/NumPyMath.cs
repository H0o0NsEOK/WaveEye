using System.Globalization;
using System.Numerics;

namespace WaveEye.Analysis;

/// <summary>
/// 파이썬(NumPy)과 같은 순서로 계산하는 도우미.
/// 덧셈 순서가 다르면 소수점 끝자리가 달라질 수 있어서, 정답지와 최대한 같은 값을 내도록 NumPy 방식을 따라 한다.
/// </summary>
internal static class NumPyMath
{
    /// <summary>
    /// NumPy의 합계(pairwise summation). 8개씩 나눠 더하고, 128개가 넘으면 반으로 나눠 따로 더한 뒤 합친다.
    /// 그냥 앞에서부터 더하는 것보다 반올림 오차가 작다. (numpy/core/src/umath/loops_utils.h.src)
    /// </summary>
    public static double PairwiseSum(ReadOnlySpan<double> a)
    {
        int n = a.Length;
        if (n < 8)
        {
            double res = 0.0;
            for (int i = 0; i < n; i++) res += a[i];
            return res;
        }
        if (n <= 128)
        {
            double r0 = a[0], r1 = a[1], r2 = a[2], r3 = a[3], r4 = a[4], r5 = a[5], r6 = a[6], r7 = a[7];
            int i;
            for (i = 8; i < n - (n % 8); i += 8)
            {
                r0 += a[i]; r1 += a[i + 1]; r2 += a[i + 2]; r3 += a[i + 3];
                r4 += a[i + 4]; r5 += a[i + 5]; r6 += a[i + 6]; r7 += a[i + 7];
            }
            double res = ((r0 + r1) + (r2 + r3)) + ((r4 + r5) + (r6 + r7));
            for (; i < n; i++) res += a[i];
            return res;
        }
        int n2 = n / 2;
        n2 -= n2 % 8;
        return PairwiseSum(a[..n2]) + PairwiseSum(a[n2..]);
    }

    /// <summary>np.mean (합계 ÷ 개수)</summary>
    public static double Mean(ReadOnlySpan<double> a) => PairwiseSum(a) / a.Length;

    /// <summary>np.std (모집단 표준편차, ddof=0): 평균을 빼고 제곱한 값의 평균의 제곱근</summary>
    public static double Std(ReadOnlySpan<double> a)
    {
        double mean = Mean(a);
        var sq = a.Length <= 4096 ? stackalloc double[a.Length] : new double[a.Length];
        for (int i = 0; i < a.Length; i++)
        {
            double d = a[i] - mean;
            sq[i] = d * d;
        }
        return Math.Sqrt(PairwiseSum(sq) / a.Length);
    }

    /// <summary>
    /// 파이썬 round(x, digits)와 같은 결과. 2진수 값을 정확한 10진수로 보고 반올림하며, 정확히 절반이면 짝수 쪽으로 간다.
    /// (C#의 Math.Round(x, digits)는 내부에서 10^digits를 곱해 반올림해서, 드물게 파이썬과 결과가 다르다.)
    /// </summary>
    public static double PyRound(double x, int digits)
    {
        if (!double.IsFinite(x) || x == 0) return x;
        long bits = BitConverter.DoubleToInt64Bits(x);
        bool negative = bits < 0;
        int exp = (int)((bits >> 52) & 0x7FF);
        long frac = bits & 0xFFFFFFFFFFFFFL;
        BigInteger mant = exp == 0 ? frac : frac | (1L << 52);
        int e2 = (exp == 0 ? 1 : exp) - 1075;                 // |x| = mant × 2^e2 (정확한 값)

        BigInteger scaled = mant * BigInteger.Pow(10, digits);  // |x| × 10^digits = scaled × 2^e2
        BigInteger q;
        if (e2 >= 0)
        {
            q = scaled << e2;
        }
        else
        {
            BigInteger den = BigInteger.One << -e2;
            q = BigInteger.DivRem(scaled, den, out var rem);
            int cmp = (rem * 2).CompareTo(den);
            if (cmp > 0 || (cmp == 0 && !q.IsEven)) q += 1;
        }

        // q ÷ 10^digits를 10진수 문자열로 만든 뒤 가장 가까운 double로 읽는다(.NET의 Parse는 정확히 반올림)
        string s = BigInteger.Abs(q).ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
        string text = digits > 0 ? s[..^digits] + "." + s[^digits..] : s;
        double result = double.Parse(text, CultureInfo.InvariantCulture);
        return negative ? -result : result;
    }
}
