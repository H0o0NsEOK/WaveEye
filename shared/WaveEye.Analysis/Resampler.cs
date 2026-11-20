namespace WaveEye.Analysis;

/// <summary>
/// 프레임 간격 보정. 휴대폰 카메라는 프레임 간격이 조금씩 흔들리고, 가끔 몇 장을 건너뛴다(끊김).
/// 분석 계산(POS·필터·주파수 분석)은 "일정한 간격"을 가정하므로, 빠진 만큼 시간이 짧게 계산되어
/// 심박수가 조금 높게 나온다(예: 30초에 1% 빠지면 약 1% 높게).
///
/// 그래서 프레임마다 기록한 실제 시각을 이용해, 일정한 간격(1/fps초)의 값으로 다시 채운다(선형 보간:
/// 두 프레임 사이의 값을 직선으로 이어서 그 사이 시각의 값을 정함).
/// 간격이 원래 일정하면 값이 그대로 나온다(테스트로 확인).
/// </summary>
public static class Resampler
{
    /// <summary>
    /// 실제 시각(초)의 평균 색을 일정한 간격으로 다시 채운다. 시작 시각은 첫 프레임 시각, 간격은 1/fps초.
    /// 시각이 앞 프레임보다 같거나 이른 프레임(센서 오류)은 건너뛴다.
    /// </summary>
    public static Rgb[] ToUniform(IReadOnlyList<double> timesSec, IReadOnlyList<Rgb> rgb, double fps)
    {
        var (t, keep) = CleanTimes(timesSec, rgb.Count);
        var r = new double[keep.Length];
        var g = new double[keep.Length];
        var b = new double[keep.Length];
        for (int i = 0; i < keep.Length; i++)
        {
            r[i] = rgb[keep[i]].R;
            g[i] = rgb[keep[i]].G;
            b[i] = rgb[keep[i]].B;
        }
        int count = GridCount(t, fps);
        var ri = Interpolate(t, r, fps, count);
        var gi = Interpolate(t, g, fps, count);
        var bi = Interpolate(t, b, fps, count);
        var result = new Rgb[count];
        for (int k = 0; k < count; k++) result[k] = new Rgb((float)ri[k], (float)gi[k], (float)bi[k]);
        return result;
    }

    /// <summary>
    /// 같은 방식으로 실수 신호 하나를 다시 채운다(예: 가슴 움직임). 결과 길이는 count.
    /// </summary>
    public static double[] ToUniform(IReadOnlyList<double> timesSec, IReadOnlyList<double> values, double fps, int count)
    {
        var (t, keep) = CleanTimes(timesSec, values.Count);
        var v = keep.Select(i => values[i]).ToArray();
        return Interpolate(t, v, fps, count);
    }

    /// <summary>원래 프레임 시각 → 다시 채운 뒤의 프레임 번호(가장 가까운 칸)</summary>
    public static int ToGridIndex(double timeSec, double t0, double fps) => (int)Math.Round((timeSec - t0) * fps);

    /// <summary>첫 시각부터 마지막 시각까지 1/fps초 간격으로 몇 칸이 들어가는지</summary>
    internal static int GridCount(double[] t, double fps) =>
        t.Length == 0 ? 0 : (int)Math.Floor((t[^1] - t[0]) * fps + 1e-9) + 1;

    private static (double[] Times, int[] Keep) CleanTimes(IReadOnlyList<double> timesSec, int count)
    {
        if (timesSec.Count != count)
            throw new ArgumentException($"시각 개수({timesSec.Count})와 값 개수({count})가 다릅니다.");
        var times = new List<double>(count);
        var keep = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            double ti = timesSec[i];
            if (!double.IsFinite(ti)) continue;
            if (times.Count > 0 && ti <= times[^1]) continue;     // 시각이 거꾸로 가거나 같은 프레임은 버림
            times.Add(ti);
            keep.Add(i);
        }
        return (times.ToArray(), keep.ToArray());
    }

    /// <summary>시각 t[]의 값 v[]를, t[0]부터 1/fps 간격 count칸의 값으로 (직선으로 이어서) 바꾼다</summary>
    private static double[] Interpolate(double[] t, double[] v, double fps, int count)
    {
        var result = new double[count];
        if (t.Length == 0) return result;
        int j = 0;
        for (int k = 0; k < count; k++)
        {
            double tk = t[0] + k / fps;
            while (j + 1 < t.Length && t[j + 1] <= tk) j++;
            if (j + 1 >= t.Length || tk <= t[j])
            {
                result[k] = v[Math.Min(j, v.Length - 1)];          // 끝이거나 정확히 프레임 시각
                continue;
            }
            double w = (tk - t[j]) / (t[j + 1] - t[j]);
            result[k] = v[j] + w * (v[j + 1] - v[j]);
        }
        return result;
    }
}
