using System.Globalization;
using System.Text;

namespace WaveEye.Services.OnDevice;

// ─────────────────────────────────────────────────────────────────────────────
// [시험판 proto/on-device 전용] 기기 안에서 프레임을 분석하는 실험.
// 서버 측정 흐름(측정 준비·실시간 측정·업로드·분석 서버)과는 완전히 별개이며, 그 코드는 건드리지 않는다.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>프레임 1장에서 얻은 값: 얼굴 맞춤 원 안의 평균 색.</summary>
/// <param name="TimestampNs">카메라 센서 시각(ns). 프레임 간격 계산에 쓴다(화면 갱신 시각보다 정확).</param>
/// <param name="R">원 안 평균 빨강(0~255)</param>
/// <param name="G">원 안 평균 초록(0~255). rPPG에서 맥박 신호가 가장 잘 보이는 색</param>
/// <param name="B">원 안 평균 파랑(0~255)</param>
/// <param name="Pixels">평균에 쓴 픽셀 수(2픽셀 간격으로 샘플링)</param>
/// <param name="ProcessMs">이 프레임의 색 계산에 걸린 시간(ms)</param>
public readonly record struct RgbSample(long TimestampNs, double R, double G, double B, int Pixels, double ProcessMs);

/// <summary>카메라 프레임 정보(파일 머리말에 기록).</summary>
public sealed record FrameInfo(int Width, int Height, int RotationDegrees, int RoiRadiusPx, int TargetFps);

/// <summary>
/// 30초 기록기. 카메라 분석 스레드가 Add를 부르고, 화면은 Snapshot으로 상태를 읽는다.
/// 시간은 카메라 센서 시각 기준이라 화면이 잠깐 멈춰도 값은 끊기지 않는다.
/// </summary>
public sealed class OnDeviceRecorder
{
    public const int DurationSeconds = 30;
    readonly object gate = new();
    readonly List<RgbSample> samples = new(DurationSeconds * 65);
    long firstNs = -1;
    bool recording;

    public event Action? Completed;

    public bool IsRecording { get { lock (gate) return recording; } }

    public void Start()
    {
        lock (gate) { samples.Clear(); firstNs = -1; recording = true; }
    }

    public void Cancel()
    {
        lock (gate) recording = false;
    }

    /// <summary>분석 스레드에서 호출. 30초가 지나면 스스로 멈추고 Completed를 알린다.</summary>
    public void Add(RgbSample s)
    {
        bool done = false;
        lock (gate)
        {
            if (!recording) return;
            if (firstNs < 0) firstNs = s.TimestampNs;
            if (s.TimestampNs - firstNs > DurationSeconds * 1_000_000_000L) { recording = false; done = true; }
            else samples.Add(s);
        }
        if (done) Completed?.Invoke();
    }

    public IReadOnlyList<RgbSample> Snapshot() { lock (gate) return samples.ToArray(); }

    public double ElapsedSeconds
    {
        get { lock (gate) return samples.Count < 2 ? 0 : (samples[^1].TimestampNs - samples[0].TimestampNs) / 1e9; }
    }
}

/// <summary>기록 품질 요약(끊김 확인용).</summary>
public sealed record TraceStats(int Frames, double Seconds, double AvgFps, double MedianIntervalMs, double MaxGapMs, int Gaps, double AvgProcessMs)
{
    /// <summary>프레임 간격이 보통 간격의 2.5배를 넘으면 '끊김' 1회로 센다.</summary>
    public static TraceStats From(IReadOnlyList<RgbSample> s)
    {
        if (s.Count < 2) return new TraceStats(s.Count, 0, 0, 0, 0, 0, s.Count == 1 ? s[0].ProcessMs : 0);
        var gaps = new double[s.Count - 1];
        for (int i = 1; i < s.Count; i++) gaps[i - 1] = (s[i].TimestampNs - s[i - 1].TimestampNs) / 1e6;
        var sorted = gaps.OrderBy(g => g).ToArray();
        double median = sorted[sorted.Length / 2];
        double seconds = (s[^1].TimestampNs - s[0].TimestampNs) / 1e9;
        return new TraceStats(
            s.Count, seconds, seconds > 0 ? (s.Count - 1) / seconds : 0, median,
            sorted[^1], gaps.Count(g => g > median * 2.5), s.Average(x => x.ProcessMs));
    }
}

/// <summary>
/// 파일 형식(임시 v0). 팀이 정한 형식을 받으면 이 클래스만 고치면 된다.
///   - 맨 위 '#' 줄: 측정 정보(기기·앱 버전·시각·목표 fps·원 크기 등)
///   - 표: t_ms(첫 프레임 기준 ms, 센서 시각), r, g, b(원 안 평균, 0~255), n_px, process_ms
/// 파이썬에서 읽기: pandas.read_csv(path, comment="#")
/// </summary>
public static class OnDeviceCsv
{
    public const string FormatVersion = "waveeye-ondevice-rgb v0 (임시)";

    /// <summary>기기 정보 한 줄(머리말용).</summary>
    public static string DeviceLine()
        => $"device={DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}, android={DeviceInfo.Current.VersionString}, app={AppInfo.Current.VersionString}";

    public static string Write(IReadOnlyList<RgbSample> samples, FrameInfo? frame, TraceStats stats, DateTime startedAt, string? deviceLine = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"# format={FormatVersion}");
        sb.AppendLine($"# {deviceLine ?? DeviceLine()}");
        sb.AppendLine($"# started={startedAt:yyyy-MM-ddTHH:mm:ssK}, duration_s={stats.Seconds.ToString("0.000", inv)}, frames={stats.Frames}");
        if (frame != null)
            sb.AppendLine($"# target_fps={frame.TargetFps}, avg_fps={stats.AvgFps.ToString("0.00", inv)}, frame={frame.Width}x{frame.Height}, rotation={frame.RotationDegrees}, roi=center_circle, roi_radius_px={frame.RoiRadiusPx}, roi_step=2");
        sb.AppendLine($"# max_gap_ms={stats.MaxGapMs.ToString("0.0", inv)}, gaps={stats.Gaps}, face_detection=none");
        sb.AppendLine("t_ms,r,g,b,n_px,process_ms");
        long t0 = samples.Count > 0 ? samples[0].TimestampNs : 0;
        foreach (var s in samples)
            sb.Append(((s.TimestampNs - t0) / 1e6).ToString("0.000", inv)).Append(',')
              .Append(s.R.ToString("0.0000", inv)).Append(',')
              .Append(s.G.ToString("0.0000", inv)).Append(',')
              .Append(s.B.ToString("0.0000", inv)).Append(',')
              .Append(s.Pixels).Append(',')
              .AppendLine(s.ProcessMs.ToString("0.00", inv));
        return sb.ToString();
    }

    public static string FileName(DateTime startedAt)
        => $"waveeye_ondevice_{Safe(DeviceInfo.Current.Model)}_{startedAt:yyyyMMdd_HHmmss}.csv";

    static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
}

/// <summary>
/// [5번] 백엔드가 주는 C# 심박수 라이브러리를 붙일 자리.
/// 라이브러리를 받으면 이 인터페이스를 구현하는 어댑터 클래스 하나를 만들고,
/// OnDeviceHeartRate.Estimator = new (그 어댑터)(); 한 줄로 연결한다. (예: MauiProgram 또는 시험 화면 생성자)
/// </summary>
public interface IHeartRateEstimator
{
    string Name { get; }
    /// <summary>원 안 평균 색 시계열로 심박수(bpm)를 계산한다. 계산할 수 없으면 null.</summary>
    double? EstimateBpm(IReadOnlyList<RgbSample> samples, double fps);
}

public static class OnDeviceHeartRate
{
    /// <summary>연결된 라이브러리. null이면 '라이브러리 연결 전'으로 표시한다.</summary>
    public static IHeartRateEstimator? Estimator { get; set; }
}
