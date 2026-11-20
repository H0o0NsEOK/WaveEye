namespace WaveEye.Analysis;

/// <summary>
/// 측정 중 화면에 그릴 맥박·호흡 파형. 숫자(LiveRateMonitor)가 나오기 전부터 "신호를 잡고 있다"는 것을 보여 주는 용도.
/// 계산에 쓰는 신호를 그대로 그린다(꾸며 낸 모양이 아님):
///   - 맥박: 얼굴 색 → POS 맥박 신호(BVP, 최종 심박 계산과 같은 단계) 최근 4초
///   - 호흡: 가슴 세로 움직임 → 호흡 대역 필터 → 누적(속도 → 위치) 최근 10초
/// 결과는 화면 폭에 맞춘 points개 값(-1~1, 위가 +). 아직 채워지지 않은 왼쪽은 NaN(그리지 않음).
/// 한 번에 수 ms. 화면 스레드가 아닌 곳에서 부른다.
/// </summary>
public static class LiveWave
{
    public const double PulseShowSec = 4;
    public const double BreathShowSec = 10;

    /// <summary>맥박 파형을 그리기 시작하는 데 필요한 길이(초). POS 창(1.6초)보다 조금 길게</summary>
    public const double PulseMinSec = 2.5;

    /// <summary>호흡 파형을 그리기 시작하는 데 필요한 길이(초). 호흡 대역 필터가 자리를 잡는 시간</summary>
    public const double BreathMinSec = 4;

    /// <summary>계산에 앞쪽 여유를 더 넣어(맥박 2초·호흡 4초) 필터 시작 부분의 흔들림이 화면에 보이지 않게 한다</summary>
    public static double SnapshotSec => BreathShowSec + 4;

    public static float[]? Pulse(OnDeviceCaptureData? recent, int points = 120)
    {
        if (!TryTimes(recent, PulseMinSec, out var times, out double fps)) return null;
        try
        {
            int i0 = FirstIndexFrom(times, times[^1] - (PulseShowSec + 2));
            int count = times.Length - i0;
            var rgb = Resampler.ToUniform(new ArraySegment<double>(times, i0, count), new ArraySegment<Rgb>(recent!.Rgb, i0, count), fps);
            var bvp = Pos.Compute(rgb, fps);
            return Fit(bvp, fps, PulseShowSec, points);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static float[]? Breath(OnDeviceCaptureData? recent, int points = 120)
    {
        if (!TryTimes(recent, BreathMinSec, out var times, out double fps)) return null;
        try
        {
            int i0 = FirstIndexFrom(times, times[^1] - (BreathShowSec + 4));
            int pairs = Math.Min(times.Length - 1 - i0, recent!.ChestMotion.Length - i0);
            if (pairs < 2) return null;
            var t = new ArraySegment<double>(times, i0, pairs);
            var motion = Resampler.ToUniform(t, new ArraySegment<double>(recent.ChestMotion, i0, pairs), fps, Resampler.GridCount(t.ToArray(), fps));

            // 호흡 대역(최종 계산과 같은 0.12~0.5Hz)만 남긴 "움직이는 속도"를 차례로 더하면 가슴의 "위치"가 된다(숨 들이쉬면 올라감)
            var cfg = OnDeviceEngine.Config.Rr;
            var (b, a) = Butterworth.Bandpass(2, cfg.BandLowHz / (fps / 2), cfg.BandHighHz / (fps / 2));
            double mean = NumPyMath.Mean(motion);
            var centered = new double[motion.Length];
            for (int i = 0; i < motion.Length; i++) centered[i] = motion[i] - mean;
            var velocity = Filters.FiltFilt(b, a, centered);
            var position = new double[velocity.Length];
            double sum = 0;
            for (int i = 0; i < velocity.Length; i++) { sum += velocity[i]; position[i] = -sum; }   // 화면 좌표는 아래가 +라 부호를 바꿔 위로 그린다
            return Fit(position, fps, BreathShowSec, points);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>신호의 끝 showSec초를 points칸으로 줄이고 -1~1로 맞춘다. 신호가 짧으면 오른쪽부터 채우고 왼쪽은 NaN</summary>
    internal static float[] Fit(double[] signal, double fps, double showSec, int points)
    {
        var result = new float[points];
        Array.Fill(result, float.NaN);
        int show = (int)Math.Round(showSec * fps);
        int start = Math.Max(0, signal.Length - show);
        int have = signal.Length - start;
        if (have < 2) return result;

        // 보여 줄 부분의 평균을 빼고 가장 큰 크기로 나눈다(크기는 매번 달라도 모양을 보는 용도라 괜찮다)
        double mean = 0;
        for (int i = start; i < signal.Length; i++) mean += signal[i];
        mean /= have;
        double peak = 0;
        for (int i = start; i < signal.Length; i++) peak = Math.Max(peak, Math.Abs(signal[i] - mean));
        if (!(peak > 1e-12) || !double.IsFinite(peak)) peak = 1;

        int firstPoint = points - Math.Max(2, (int)Math.Round((double)points * have / show));
        firstPoint = Math.Clamp(firstPoint, 0, points - 2);
        int span = points - 1 - firstPoint;
        for (int k = firstPoint; k < points; k++)
        {
            double pos = start + (double)(k - firstPoint) / span * (have - 1);
            int j = (int)pos;
            double w = pos - j;
            double v = j + 1 < signal.Length ? signal[j] * (1 - w) + signal[j + 1] * w : signal[j];
            result[k] = (float)((v - mean) / peak);
        }
        return result;
    }

    private static bool TryTimes(OnDeviceCaptureData? recent, double minSec, out double[] times, out double fps)
    {
        times = [];
        fps = 0;
        if (recent is null || recent.FrameCount < 2) return false;
        times = recent.TimesSec();
        double span = times[^1];
        if (!(span >= minSec)) return false;
        fps = (recent.FrameCount - 1) / span;
        return fps > 0 && double.IsFinite(fps);
    }

    private static int FirstIndexFrom(double[] times, double from)
    {
        int i = Array.BinarySearch(times, from);
        return i >= 0 ? i : ~i;
    }
}
