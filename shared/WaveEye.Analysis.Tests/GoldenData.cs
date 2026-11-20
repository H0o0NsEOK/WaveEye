using System.Globalization;
using System.Text.Json;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 정답지(ai/tools/export_golden.py 결과) 읽기.
///
/// 어디서 읽나
///   - 저장소에 있는 것: Golden/ 아래 폴더 전부 (synthetic = 합성 영상, real_20261112 = 실제 측정 3개, 촬영자 동의 받음)
///   - 내 PC에만 있는 것: 환경 변수 WAVEEYE_GOLDEN_DIRS에 정답지 폴더를 적으면(여러 개는 ;로 구분) 그것도 함께 시험한다.
///     실제 사람에게서 나온 정답지는 본인 동의 전에는 저장소에 넣지 않고 이렇게 따로 읽는다.
/// </summary>
public sealed class GoldenVideo
{
    public required string Label { get; init; }
    public required string Dir { get; init; }
    public required double Fps { get; init; }
    public required int FrameCount { get; init; }
    public required Rgb[] Rgb { get; init; }
    public required List<(int Frame, bool Detected)> FaceChecks { get; init; }
    public double[]? Flow { get; init; }
    public required JsonElement HrSegments { get; init; }
    public required JsonElement RrSegments { get; init; }
    public required JsonElement Result { get; init; }
    public required JsonElement Meta { get; init; }

    /// <summary>
    /// 이 정답지를 만들 때 엔진이 쓴 설정(meta.json의 config). 정답지마다 엔진 버전이 다를 수 있어서
    /// (engine-0.1로 만든 것, 0.2로 만든 것) 각 정답지는 자기 설정으로 계산해 비교한다.
    /// </summary>
    public AnalysisConfig Config => ConfigFromMeta(Meta.GetProperty("config"));

    public override string ToString() => Label;

    /// <summary>엔진 config(JSON) → AnalysisConfig. peak_weight가 없으면 0(engine-0.1)</summary>
    public static AnalysisConfig ConfigFromMeta(JsonElement c)
    {
        static BandConfig Band(JsonElement b) => new(
            b.GetProperty("band")[0].GetDouble(), b.GetProperty("band")[1].GetDouble(),
            b.GetProperty("bpm_range")[0].GetDouble(), b.GetProperty("bpm_range")[1].GetDouble(),
            b.GetProperty("peak_width").GetDouble(), b.GetProperty("peak_ratio_min").GetDouble(),
            b.TryGetProperty("peak_weight", out var w) ? w.GetDouble() : 0.0);
        return new AnalysisConfig(
            c.GetProperty("win_sec").GetDouble(), c.GetProperty("hop_sec").GetDouble(),
            c.GetProperty("min_seg_sec").GetDouble(), c.GetProperty("face_det_ok_min").GetDouble(),
            Band(c.GetProperty("hr")), Band(c.GetProperty("rr")));
    }

    /// <summary>시험할 정답지 영상 폴더 목록 (xUnit MemberData용)</summary>
    public static TheoryData<string> All()
    {
        var data = new TheoryData<string>();
        foreach (var dir in Roots())
        {
            foreach (var v in Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "meta.json"))).Order())
            {
                data.Add(v);
            }
        }
        return data;
    }

    private static IEnumerable<string> Roots()
    {
        var builtIn = Path.Combine(AppContext.BaseDirectory, "Golden");
        if (Directory.Exists(builtIn))
        {
            foreach (var d in Directory.GetDirectories(builtIn).Order()) yield return d;
        }
        var extra = Environment.GetEnvironmentVariable("WAVEEYE_GOLDEN_DIRS");
        if (!string.IsNullOrWhiteSpace(extra))
        {
            foreach (var d in extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Directory.Exists(d)) yield return d;
            }
        }
    }

    private static readonly Dictionary<string, GoldenVideo> Cache = new();

    public static GoldenVideo Load(string dir)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(dir, out var cached)) return cached;
            var meta = Json(Path.Combine(dir, "meta.json"));
            var rgbRows = Csv(Path.Combine(dir, "rgb.csv"));
            var flowPath = Path.Combine(dir, "rr_flow.csv");
            var video = new GoldenVideo
            {
                Label = $"{Path.GetFileName(Path.GetDirectoryName(dir))}/{Path.GetFileName(dir)}",
                Dir = dir,
                Fps = meta.GetProperty("fps").GetDouble(),
                FrameCount = meta.GetProperty("n_frames").GetInt32(),
                // rgb.csv 값은 float32에서 나온 값이라 float로 바꿔도 정확히 같다
                Rgb = rgbRows.Select(r => new Rgb((float)r[2]!.Value, (float)r[3]!.Value, (float)r[4]!.Value)).ToArray(),
                FaceChecks = Csv(Path.Combine(dir, "face_checks.csv")).Select(r => ((int)r[0]!.Value, r[1]!.Value != 0)).ToList(),
                Flow = File.Exists(flowPath) ? Csv(flowPath).Select(r => r[1]!.Value).ToArray() : null,
                HrSegments = Json(Path.Combine(dir, "hr_segments.json")),
                RrSegments = Json(Path.Combine(dir, "rr_segments.json")),
                Result = Json(Path.Combine(dir, "result.json")),
                Meta = meta,
            };
            Cache[dir] = video;
            return video;
        }
    }

    /// <summary>CSV 한 파일을 읽는다(첫 줄은 열 이름). 빈칸은 null</summary>
    public static List<double?[]> Csv(string path) =>
        File.ReadLines(path).Skip(1).Where(l => l.Length > 0)
            .Select(l => l.Split(',').Select(c => c.Length == 0 ? (double?)null : double.Parse(c, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray())
            .ToList();

    public static double[] Column(string path, int index) => Csv(path).Select(r => r[index]!.Value).ToArray();

    private static JsonElement Json(string path) => JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
}

internal static class JsonExtensions
{
    public static double? NumberOrNull(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static string? StringOrNull(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double[] Doubles(this JsonElement e, string name) =>
        e.GetProperty(name).EnumerateArray().Select(x => x.GetDouble()).ToArray();
}
