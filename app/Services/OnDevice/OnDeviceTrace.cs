using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WaveEye.Services.OnDevice;

// ─────────────────────────────────────────────────────────────────────────────
// 기기 안 프레임 분석(실시간 측정). 홈의 측정 버튼이 이 흐름을 쓴다(Pages/Measure/MeasuringPage.cs).
// 영상 녹화·업로드 없이 카메라 프레임에서 바로 색·가슴 움직임을 모아 휴대폰에서 심박수·호흡수를 계산한다.
// 예전 서버 분석 흐름은 로고 7번 누르기로 들어가는 숨은 화면에 남아 있다(ServerMeasuringPage).
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>프레임 1장에서 얻은 값: 얼굴 맞춤 원 안의 평균 색.</summary>
/// <param name="TimestampNs">카메라 센서 시각(ns). 프레임 간격 계산에 쓴다(화면 갱신 시각보다 정확).</param>
/// <param name="R">원 안 평균 빨강(0~255)</param>
/// <param name="G">원 안 평균 초록(0~255). rPPG에서 맥박 신호가 가장 잘 보이는 색</param>
/// <param name="B">원 안 평균 파랑(0~255)</param>
/// <param name="Pixels">평균에 쓴 픽셀 수(2픽셀 간격으로 샘플링)</param>
/// <param name="ProcessMs">이 프레임의 색 계산에 걸린 시간(ms)</param>
public readonly record struct RgbSample(long TimestampNs, double R, double G, double B, int Pixels, double ProcessMs);

/// <summary>카메라 프레임 정보(meta.json에 기록).</summary>
/// <param name="FaceCenterUpright">얼굴 원 중심(바로 세운 프레임 기준 x, y 픽셀)</param>
/// <param name="ChestBoxUpright">가슴 상자(바로 세운 프레임 기준 x, y, 너비, 높이 픽셀). 화면 밖이면 null</param>
/// <param name="Mirrored">미리보기가 좌우 반전(거울)으로 보이는지(전면 카메라)</param>
public sealed record FrameInfo(int Width, int Height, int RotationDegrees, int RoiRadiusPx, int TargetFps,
    int[]? FaceCenterUpright = null, int[]? ChestBoxUpright = null, bool Mirrored = false);

/// <summary>
/// 화면의 얼굴 원·가슴 상자 배치(화면 단위 dp). 화면 그리기와 카메라 계산이 같은 값을 쓴다.
/// 가슴 상자는 서버 엔진(ai/engine/analyze.py _chest_box)과 같은 규칙: 얼굴 상자(원을 감싸는 정사각형) 기준
///   위 = 턱 끝(얼굴 상자 아래), 아래 = 얼굴 위에서 얼굴 높이 × 2.2, 좌우 = 얼굴 폭 양쪽으로 0.2배씩 넓힘(전체 1.4배)
/// </summary>
public sealed record RoiLayout(double FaceRadius = 80, double TopPad = 56, double BottomPad = 24)
{
    public const double ChestBottomFaceHeights = 2.2;   // 엔진: y + h * 2.2
    public const double ChestSideMargin = 0.2;          // 엔진: margin = w * 0.2

    /// <summary>카메라 화면(무대) 높이: 위 여백 + 얼굴(2r) + 가슴(1.2 × 2r) + 아래 여백</summary>
    public double StageHeight => TopPad + FaceRadius * 2 * ChestBottomFaceHeights + BottomPad;

    public Point FaceCenter(double stageWidth) => new(stageWidth / 2, TopPad + FaceRadius);

    public Rect ChestBox(double stageWidth)
    {
        double side = FaceRadius * 2, x = stageWidth / 2 - FaceRadius, y = TopPad, margin = side * ChestSideMargin;
        return new Rect(x - margin, y + side, side + margin * 2, side * (ChestBottomFaceHeights - 1));
    }
}

/// <summary>가슴 상자 흑백 이미지 크기(엔진: cv2.resize(g, (96, 48)) → 가로 96, 세로 48).</summary>
public static class ChestImage
{
    public const int Width = 96, Height = 48, Size = Width * Height;
}

/// <summary>
/// 30초 기록기. 카메라 분석 스레드가 Add를 부르고, 화면은 Snapshot으로 상태를 읽는다.
/// 시간은 카메라 센서 시각 기준이라 화면이 잠깐 멈춰도 값은 끊기지 않는다.
/// </summary>
public sealed class OnDeviceRecorder
{
    public const int DurationSeconds = 30;
    readonly object gate = new();
    readonly List<RgbSample> samples = new(DurationSeconds * 65);
    readonly List<byte[]?> chest = new(DurationSeconds * 65);     // samples와 같은 순서(같은 프레임)
    long firstNs = -1;
    bool recording;

    public event Action? Completed;

    public bool IsRecording { get { lock (gate) return recording; } }

    public void Start()
    {
        lock (gate) { samples.Clear(); chest.Clear(); firstNs = -1; recording = true; }
    }

    public void Cancel()
    {
        lock (gate) recording = false;
    }

    /// <summary>분석 스레드에서 호출. 30초가 지나면 스스로 멈추고 Completed를 알린다.</summary>
    public void Add(RgbSample s, byte[]? chestGray = null)
    {
        bool done = false;
        lock (gate)
        {
            if (!recording) return;
            if (firstNs < 0) firstNs = s.TimestampNs;
            if (s.TimestampNs - firstNs > DurationSeconds * 1_000_000_000L) { recording = false; done = true; }
            else { samples.Add(s); chest.Add(chestGray); }
        }
        if (done) Completed?.Invoke();
    }

    public IReadOnlyList<RgbSample> Snapshot() { lock (gate) return samples.ToArray(); }

    /// <summary>프레임마다 가슴 상자 흑백 96×48(가로×세로, 위→아래 줄 순서). 상자가 화면 밖이던 프레임은 null.</summary>
    public IReadOnlyList<byte[]?> ChestSnapshot() { lock (gate) return chest.ToArray(); }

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
/// 내보내는 파일. 분석 담당의 정답지 도구(ai/tools/export_golden.py)가 영상마다 만드는 폴더와 같은 모양으로 맞춘다.
///   rgb.csv   : frame, t_sec, r, g, b  (정답지 rgb.csv와 같은 열·같은 숫자 표기·머리말 없음 → 같은 코드로 바로 비교)
///   meta.json : fps, n_frames, width, height, duration_sec, device … (정답지 meta.json과 같은 이름) + 휴대폰 기록 정보
/// 두 파일을 zip 하나로 묶어 공유한다. 파이썬에서 읽기: pandas.read_csv("rgb.csv")
/// </summary>
public static class OnDeviceCsv
{
    public const string FormatVersion = "waveeye-ondevice v1 (정답지 rgb.csv 형식)";

    /// <summary>기기 정보(meta.json용). 휴대폰 밖 시험에서는 직접 넣는다.</summary>
    public sealed record DeviceText(string Device, string Android, string App);

    public static DeviceText CurrentDevice()
        => new($"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}", DeviceInfo.Current.VersionString, AppInfo.Current.VersionString);

    /// <summary>rgb.csv: 정답지와 같은 열(frame, t_sec, r, g, b), 줄바꿈 \n, 머리말 없음.
    /// t_sec는 카메라 센서 시각(첫 프레임 = 0). 정답지는 frame/fps라서, 끊김이 있으면 이 값이 실제 시각을 더 정확히 보여 준다.</summary>
    public static string RgbCsv(IReadOnlyList<RgbSample> samples)
    {
        var sb = new StringBuilder(samples.Count * 64);
        sb.Append("frame,t_sec,r,g,b\n");
        long t0 = samples.Count > 0 ? samples[0].TimestampNs : 0;
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            sb.Append(i).Append(',')
              .Append(Num((s.TimestampNs - t0) / 1e9)).Append(',')
              .Append(Num(s.R)).Append(',')
              .Append(Num(s.G)).Append(',')
              .Append(Num(s.B)).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>meta.json: 정답지 meta.json과 같은 이름의 값 + 휴대폰 기록 정보.</summary>
    public static byte[] MetaJson(IReadOnlyList<RgbSample> samples, FrameInfo? frame, TraceStats stats, DateTime startedAt, DeviceText? device = null,
        IReadOnlyList<byte[]?>? chest = null)
    {
        device ??= CurrentDevice();
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatVersion);
            w.WriteString("source", "on-device");
            w.WriteString("device", device.Device);
            w.WriteNull("reference_hr");
            w.WriteNull("note");
            w.WriteNumber("fps", Math.Round(stats.AvgFps, 4));
            w.WriteNumber("n_frames", stats.Frames);
            if (frame != null) { w.WriteNumber("width", frame.Width); w.WriteNumber("height", frame.Height); }
            else { w.WriteNull("width"); w.WriteNull("height"); }
            w.WriteNumber("duration_sec", Math.Round(stats.Seconds, 6));

            w.WriteStartObject("on_device");
            w.WriteString("started_at", startedAt.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture));
            w.WriteString("android", device.Android);
            w.WriteString("app", device.App);
            if (frame != null)
            {
                w.WriteNumber("target_fps", frame.TargetFps);
                w.WriteNumber("rotation_degrees", frame.RotationDegrees);
            }
            if (frame != null) w.WriteBoolean("preview_mirrored", frame.Mirrored);
            w.WriteStartObject("roi");
            w.WriteString("type", "circle");
            if (frame != null) w.WriteNumber("radius_px", frame.RoiRadiusPx);
            if (frame?.FaceCenterUpright is { } fc) { w.WriteStartArray("center_upright_xy"); w.WriteNumberValue(fc[0]); w.WriteNumberValue(fc[1]); w.WriteEndArray(); }
            w.WriteNumber("step_px", 2);
            w.WriteBoolean("face_detection", false);
            w.WriteString("rgb_mean", "원 안 픽셀 평균(2픽셀 간격), RGB 순서, double");
            w.WriteEndObject();
            w.WriteStartObject("timing");
            w.WriteString("t_sec", "카메라 센서 시각, 첫 프레임 = 0");
            w.WriteNumber("median_interval_ms", Math.Round(stats.MedianIntervalMs, 3));
            w.WriteNumber("max_gap_ms", Math.Round(stats.MaxGapMs, 3));
            w.WriteNumber("gaps", stats.Gaps);
            w.WriteString("gap_rule", "프레임 간격 > 보통 간격 × 2.5");
            w.WriteNumber("process_ms_avg", Math.Round(stats.AvgProcessMs, 3));
            w.WriteEndObject();
            if (chest is { Count: > 0 })
            {
                w.WriteStartObject("chest");
                w.WriteString("file", ChestFileName);
                w.WriteStartArray("shape"); w.WriteNumberValue(chest.Count); w.WriteNumberValue(ChestImage.Height); w.WriteNumberValue(ChestImage.Width); w.WriteEndArray();
                w.WriteString("dtype", "uint8");
                w.WriteNumber("missing_frames", chest.Count(c => c is null));
                w.WriteString("missing_rule", "가슴 상자가 화면 밖이던 프레임은 0으로 채움");
                w.WriteString("gray", "OpenCV COLOR_BGR2GRAY와 같은 계수 (0.299R + 0.587G + 0.114B)");
                w.WriteString("resize", "가슴 상자 → 가로 96 × 세로 48, 양선형(cv2.resize 기본 INTER_LINEAR와 같은 좌표 규칙)");
                w.WriteString("box_rule", "엔진 _chest_box: 얼굴 상자(원을 감싸는 정사각형) 아래부터 얼굴 높이 2.2배까지, 좌우 1.4배");
                w.WriteString("orientation", "바로 세운 화면 기준(위 = 머리 쪽, 아래 = 배 쪽), 좌우 반전 없음");
                if (frame?.ChestBoxUpright is { } cb)
                {
                    w.WriteStartArray("box_upright_xywh");
                    foreach (var v in cb) w.WriteNumberValue(v);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();

            w.WriteEndObject();
        }
        ms.WriteByte((byte)'\n');
        return ms.ToArray();
    }

        public const string ChestFileName = "chest_u8.bin";

    /// <summary>rgb.csv + meta.json (+ 가슴 상자가 있으면 chest_u8.bin)을 zip 하나로 저장한다.
    /// chest_u8.bin: 프레임 수 × 48 × 96 uint8를 그대로 이어 붙인 것. 파이썬: np.fromfile(path, np.uint8).reshape(-1, 48, 96)</summary>
    public static void SaveZip(string path, IReadOnlyList<RgbSample> samples, FrameInfo? frame, TraceStats stats, DateTime startedAt, DeviceText? device = null,
        IReadOnlyList<byte[]?>? chest = null)
    {
        if (chest is { Count: 0 } || chest?.All(c => c is null) == true) chest = null;
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        using (var e = zip.CreateEntry("rgb.csv").Open())
        {
            var bytes = new UTF8Encoding(false).GetBytes(RgbCsv(samples));
            e.Write(bytes, 0, bytes.Length);
        }
        using (var e = zip.CreateEntry("meta.json").Open())
        {
            var bytes = MetaJson(samples, frame, stats, startedAt, device, chest);
            e.Write(bytes, 0, bytes.Length);
        }
        if (chest != null)
        {
            using var e = zip.CreateEntry(ChestFileName).Open();
            var empty = new byte[ChestImage.Size];
            foreach (var c in chest) e.Write(c ?? empty, 0, ChestImage.Size);
        }
    }

    public static string FileName(DateTime startedAt)
        => $"waveeye_ondevice_{Safe(DeviceInfo.Current.Model)}_{startedAt:yyyyMMdd_HHmmss}.zip";

    /// <summary>정답지와 같은 숫자 표기: 다시 읽어도 값이 그대로인 가장 짧은 표기(파이썬 repr처럼 정수도 ".0").</summary>
    public static string Num(double x)
    {
        if (!double.IsFinite(x)) return "";
        var t = x.ToString("R", CultureInfo.InvariantCulture);
        return t.Contains('.') || t.Contains('E') ? t : t + ".0";
    }

    static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
}

/// <summary>
/// 신호 하나(심박 또는 호흡)의 계산 결과. 서버 결과(measurement_summaries + analysis_segments)와 같은 뜻이다.
/// </summary>
/// <param name="Mean">유효 구간 평균(bpm 또는 회/분). 유효 구간이 없으면 null</param>
/// <param name="ValidCount">값을 낸 구간 수</param>
/// <param name="TotalCount">전체 구간 수(30초 기준 보통 3)</param>
/// <param name="HoldReason">값을 내지 못한 구간에서 가장 많이 나온 사유(엔진 코드: ROI_LOST, LOW_PERIODICITY 등)</param>
/// <param name="ErrorCode">분석 자체가 실패한 경우의 코드(VIDEO_TOO_SHORT 등). 정상이면 null</param>
public sealed record SignalEstimate(double? Mean, int ValidCount, int TotalCount, string? HoldReason, string? ErrorCode)
{
    public static SignalEstimate Failed(string code) => new(null, 0, 0, null, code);

    /// <summary>라이브러리 분석 결과에서 한 신호(HR/RR)만 뽑는다.</summary>
    public static SignalEstimate From(WaveEye.Analysis.AnalysisResult result, string signalType)
    {
        if (result.ErrorCode is not null) return Failed(result.ErrorCode);
        var summary = result.Summary.FirstOrDefault(s => s.SignalType == signalType);
        var hold = result.Segments
            .Where(s => s.SignalType == signalType && s.HoldReason != null)
            .GroupBy(s => s.HoldReason!).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        return new SignalEstimate(summary?.MeanValue, summary?.ValidCount ?? 0, summary?.TotalCount ?? 0, hold, null);
    }
}

/// <summary>
/// 심박수 계산기. 원 안 평균 색 시계열로 심박수를 계산한다.
/// 연결: MauiProgram에서 OnDeviceHeartRate.Estimator = new BackendHrAdapter();
/// </summary>
public interface IHeartRateEstimator
{
    string Name { get; }
    SignalEstimate EstimateHr(IReadOnlyList<RgbSample> samples, double fps);
}

public static class OnDeviceHeartRate
{
    public static IHeartRateEstimator? Estimator { get; set; }
}

/// <summary>
/// 호흡수 계산기. 서버처럼 가슴 상자 흑백 96×48 프레임 사이의 세로 움직임(optical flow 중앙값)으로 호흡수를 잰다.
/// 연결: MauiProgram에서 OnDeviceRespiration.Estimator = new BackendRrAdapter(); (OpenCV가 필요해 안드로이드 전용)
/// </summary>
public interface IRespirationEstimator
{
    string Name { get; }
    /// <param name="chest">프레임마다 가슴 상자 흑백 96×48 (samples와 같은 순서, 상자가 화면 밖이던 프레임은 null)</param>
    SignalEstimate EstimateRr(IReadOnlyList<byte[]?> chest, IReadOnlyList<RgbSample> samples, double fps);
}

public static class OnDeviceRespiration
{
    public static IRespirationEstimator? Estimator { get; set; }
}
