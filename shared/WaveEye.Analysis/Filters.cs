namespace WaveEye.Analysis;

/// <summary>
/// 신호 필터링. scipy.signal의 lfilter·lfilter_zi·filtfilt와 같은 방식.
/// filtfilt: 필터를 앞에서 뒤로 한 번, 뒤에서 앞으로 한 번 적용한다. 한 번만 하면 신호가 뒤로 밀리는데(지연),
/// 두 번 하면 밀림이 상쇄돼 박동 위치가 그대로 유지된다.
/// </summary>
public static class Filters
{
    /// <summary>
    /// scipy.signal.filtfilt(b, a, x) (기본값: padtype="odd", padlen = 3·max(len(a), len(b))).
    /// 양 끝에서 필터가 튀지 않게, 신호 앞뒤를 점대칭으로 늘린 뒤 필터를 걸고 늘린 부분을 잘라 낸다.
    /// </summary>
    public static double[] FiltFilt(double[] b, double[] a, ReadOnlySpan<double> x)
    {
        int edge = 3 * Math.Max(a.Length, b.Length);
        if (x.Length <= edge)
            throw new ArgumentException($"신호가 너무 짧습니다(길이 {x.Length}, {edge}보다 길어야 함).");

        // odd_ext: 앞쪽 2·x[0] - x[edge..1], 뒤쪽 2·x[-1] - x[-2..-(edge+1)]
        int n = x.Length;
        var ext = new double[n + 2 * edge];
        for (int i = 0; i < edge; i++) ext[i] = 2 * x[0] - x[edge - i];
        x.CopyTo(ext.AsSpan(edge));
        for (int i = 0; i < edge; i++) ext[edge + n + i] = 2 * x[n - 1] - x[n - 2 - i];

        var zi = LFilterZi(b, a);

        // 앞 → 뒤
        var y = LFilter(b, a, ext, Scale(zi, ext[0]));
        // 뒤 → 앞 (뒤집어서 같은 필터)
        Array.Reverse(y);
        var y2 = LFilter(b, a, y, Scale(zi, y[0]));
        Array.Reverse(y2);
        return y2.AsSpan(edge, n).ToArray();
    }

    /// <summary>
    /// scipy.signal.lfilter(b, a, x, zi): 직접형 II 전치(direct form II transposed).
    /// scipy C 코드와 같은 순서로 곱하고 더한다. a[0]이 1이 아니면 b·a를 a[0]으로 나눈다.
    /// </summary>
    public static double[] LFilter(double[] b, double[] a, ReadOnlySpan<double> x, double[] zi)
    {
        var (bn, an) = Normalize(b, a);
        int len = bn.Length;
        var z = (double[])zi.Clone();
        if (z.Length != len - 1) throw new ArgumentException("초기 상태(zi) 길이가 맞지 않습니다.");

        var y = new double[x.Length];
        for (int k = 0; k < x.Length; k++)
        {
            double xn = x[k];
            if (len > 1)
            {
                double yn = z[0] + bn[0] * xn;
                for (int i = 0; i < len - 2; i++)
                    z[i] = z[i + 1] + xn * bn[i + 1] - yn * an[i + 1];
                z[len - 2] = xn * bn[len - 1] - yn * an[len - 1];
                y[k] = yn;
            }
            else
            {
                y[k] = xn * bn[0];
            }
        }
        return y;
    }

    /// <summary>
    /// scipy.signal.lfilter_zi: 입력이 계속 1일 때 필터가 이미 안정된 상태인 초기값.
    /// filtfilt가 이 값에 첫 샘플을 곱해 시작하면 처음 부분이 튀지 않는다.
    /// (scipy 주석에 있는 명시적 공식. 선형 방정식 풀이와 수학적으로 같다)
    /// </summary>
    public static double[] LFilterZi(double[] b, double[] a)
    {
        var (bn, an) = Normalize(b, a);
        int n = bn.Length;
        var zi = new double[n - 1];
        if (n < 2) return zi;

        double bSum = 0.0, aSum = 1.0;
        for (int k = 1; k < n; k++)
        {
            bSum += bn[k] - an[k] * bn[0];
            aSum += an[k];
        }
        zi[0] = bSum / aSum;
        double asum = 1.0, csum = 0.0;
        for (int k = 1; k < n - 1; k++)
        {
            asum += an[k];
            csum += bn[k] - an[k] * bn[0];
            zi[k] = asum * zi[0] - csum;
        }
        return zi;
    }

    /// <summary>a[0]으로 나누고, b와 a의 길이를 같게 맞춘다(짧은 쪽 뒤에 0)</summary>
    private static (double[] B, double[] A) Normalize(double[] b, double[] a)
    {
        if (a.Length == 0 || a[0] == 0) throw new ArgumentException("a[0]은 0이 아니어야 합니다.");
        int n = Math.Max(a.Length, b.Length);
        var bn = new double[n];
        var an = new double[n];
        for (int i = 0; i < b.Length; i++) bn[i] = a[0] == 1.0 ? b[i] : b[i] / a[0];
        for (int i = 0; i < a.Length; i++) an[i] = a[0] == 1.0 ? a[i] : a[i] / a[0];
        return (bn, an);
    }

    private static double[] Scale(double[] v, double s)
    {
        var r = new double[v.Length];
        for (int i = 0; i < v.Length; i++) r[i] = v[i] * s;
        return r;
    }
}
