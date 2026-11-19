namespace WaveEye.Analysis;

/// <summary>
/// 신호의 봉우리(peak) 찾기. scipy.signal.find_peaks(x, distance=..., prominence=...)와 같은 순서로 계산한다.
/// 스트리밍 엔진(<see cref="StreamRateMonitor"/>)이 박동 수·호흡 수를 셀 때 쓴다.
///   1) 양옆보다 높은 점(평평한 꼭대기는 가운데)을 모두 찾는다
///   2) distance: 높은 봉우리부터 남기고, 그보다 가까이(distance칸 미만) 붙은 낮은 봉우리를 지운다
///   3) prominence: 봉우리가 주변 골짜기보다 얼마나 솟았는지가 기준 미만이면 지운다
/// </summary>
public static class Peaks
{
    public static int[] Find(ReadOnlySpan<double> x, int distance = 1, double prominence = 0)
    {
        var peaks = LocalMaxima(x);
        if (distance > 1 && peaks.Count > 1) peaks = SelectByDistance(x, peaks, distance);
        if (prominence > 0)
        {
            var kept = new List<int>(peaks.Count);
            foreach (int p in peaks)
                if (Prominence(x, p) >= prominence) kept.Add(p);
            peaks = kept;
        }
        return peaks.ToArray();
    }

    /// <summary>scipy _local_maxima_1d: 왼쪽보다 높고, 같은 값이 이어지다가 오른쪽에서 낮아지는 곳. 평평하면 가운데(내림)</summary>
    private static List<int> LocalMaxima(ReadOnlySpan<double> x)
    {
        var result = new List<int>();
        int i = 1, last = x.Length - 1;
        while (i < last)
        {
            if (x[i - 1] < x[i])
            {
                int ahead = i + 1;
                while (ahead < last && x[ahead] == x[i]) ahead++;
                if (x[ahead] < x[i])
                {
                    result.Add((i + ahead - 1) / 2);
                    i = ahead;
                }
            }
            i++;
        }
        return result;
    }

    /// <summary>scipy _select_by_peak_distance: 높은 봉우리부터 차례로 보면서, 남아 있는 봉우리의 distance칸 안쪽 이웃을 지운다</summary>
    private static List<int> SelectByDistance(ReadOnlySpan<double> x, List<int> peaks, int distance)
    {
        int n = peaks.Count;
        var keep = new bool[n];
        Array.Fill(keep, true);
        var heights = new double[n];
        for (int i = 0; i < n; i++) heights[i] = x[peaks[i]];
        var order = Enumerable.Range(0, n).ToArray();
        Array.Sort((double[])heights.Clone(), order);   // 낮은 것부터 → 뒤에서부터(높은 것부터) 본다

        for (int r = n - 1; r >= 0; r--)
        {
            int j = order[r];
            if (!keep[j]) continue;
            for (int k = j - 1; k >= 0 && peaks[j] - peaks[k] < distance; k--) keep[k] = false;
            for (int k = j + 1; k < n && peaks[k] - peaks[j] < distance; k++) keep[k] = false;
        }
        var result = new List<int>();
        for (int i = 0; i < n; i++) if (keep[i]) result.Add(peaks[i]);
        return result;
    }

    /// <summary>
    /// scipy _peak_prominences(창 제한 없음): 봉우리에서 왼쪽·오른쪽으로 더 높은 점을 만날 때까지(또는 끝까지) 가며 가장 낮은 값을 찾고,
    /// 두 최저값 중 높은 쪽과 봉우리 높이의 차이
    /// </summary>
    internal static double Prominence(ReadOnlySpan<double> x, int peak)
    {
        double top = x[peak];
        double leftMin = top;
        for (int i = peak; i >= 0 && x[i] <= top; i--) if (x[i] < leftMin) leftMin = x[i];
        double rightMin = top;
        for (int i = peak; i < x.Length && x[i] <= top; i++) if (x[i] < rightMin) rightMin = x[i];
        return top - Math.Max(leftMin, rightMin);
    }
}
