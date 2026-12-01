using System.Text.Json;

namespace WaveEye.Analysis.Tests;

/// <summary>
/// 휴대폰 측정 기록기(OnDeviceRecorder)와 서버로 보낼 결과 만들기(DeviceReport).
/// OpenCV 대신 "이미지 첫 칸의 차이"를 움직임으로 돌려주는 가짜 함수를 써서 휴대폰 없이 확인한다.
/// </summary>
public class DeviceReportTests
{
    private const long FrameNs60 = 16_666_667; // 60fps 한 장 간격

    /// <summary>첫 칸에 값 v를 담은 가슴 이미지(96×48). 가짜 움직임 함수는 (다음 - 이전) 첫 칸 차이를 돌려준다</summary>
    private static byte[] Chest(byte v) { var b = new byte[96 * 48]; b[0] = v; return b; }

    private static double FakeFlow(byte[] prev, byte[] curr) => curr[0] - prev[0];

    // ── 기록기 ───────────────────────────────────────────────

    [Fact]
    public async Task 기록기는_녹화하면서_바로_앞_프레임과의_움직임을_계산해_둔다()
    {
        var recorder = new OnDeviceRecorder(FakeFlow);
        recorder.Start(60);
        for (int i = 0; i < 5; i++) recorder.Add(i * FrameNs60, new Rgb(1, 2, 3), Chest((byte)(i * i)));

        var data = await recorder.FinishAsync();

        Assert.NotNull(data);
        Assert.Equal(5, data.FrameCount);
        Assert.Equal([1.0, 3.0, 5.0, 7.0], data.ChestMotion);   // 0,1,4,9,16의 차이
        Assert.All(data.ChestPresent, Assert.True);
        Assert.Equal(60, data.TargetFps);
    }

    [Fact]
    public async Task 가슴_상자가_없던_프레임은_움직임_0이고_가슴_없음으로_남는다()
    {
        var recorder = new OnDeviceRecorder(FakeFlow);
        recorder.Start(60);
        byte[]?[] chest = [Chest(0), Chest(2), null, Chest(10), Chest(13)];
        for (int i = 0; i < chest.Length; i++) recorder.Add(i * FrameNs60, new Rgb(1, 2, 3), chest[i]);

        var data = (await recorder.FinishAsync())!;

        Assert.Equal([2.0, 0.0, 0.0, 3.0], data.ChestMotion);
        Assert.Equal([true, true, false, true, true], data.ChestPresent);
    }

    [Fact]
    public async Task 움직임_계산이_실패한_쌍은_뒤_프레임을_가슴_없음으로_표시한다()
    {
        var recorder = new OnDeviceRecorder((a, b) => b[0] == 7 ? throw new InvalidOperationException("OpenCV 오류 흉내") : b[0] - a[0]);
        recorder.Start(60);
        byte[] values = [0, 1, 7, 8];
        for (int i = 0; i < values.Length; i++) recorder.Add(i * FrameNs60, new Rgb(1, 2, 3), Chest(values[i]));

        var data = (await recorder.FinishAsync())!;

        Assert.Equal([1.0, 0.0, 1.0], data.ChestMotion);
        Assert.Equal([true, true, false, true], data.ChestPresent);
    }

    [Fact]
    public async Task 삼십초가_지나면_한_번만_완료를_알리고_더_받지_않는다()
    {
        var recorder = new OnDeviceRecorder(FakeFlow);
        int completed = 0;
        recorder.Completed += () => completed++;
        recorder.Start(60);
        for (int i = 0; i <= 31 * 60; i++) recorder.Add(i * FrameNs60, new Rgb(1, 2, 3), Chest(0));

        var data = (await recorder.FinishAsync())!;

        Assert.Equal(1, completed);
        Assert.False(recorder.IsRecording);
        Assert.InRange(data.FrameCount, 30 * 60, 30 * 60 + 1);  // 30초 안의 프레임만
        Assert.Equal(data.FrameCount - 1, data.ChestMotion.Length);
    }

    [Fact]
    public async Task 다시_시작하면_이전_기록은_버리고_취소하면_결과가_없다()
    {
        var recorder = new OnDeviceRecorder(FakeFlow);
        recorder.Start(60);
        recorder.Add(0, new Rgb(1, 2, 3), Chest(0));
        recorder.Add(FrameNs60, new Rgb(1, 2, 3), Chest(5));

        recorder.Start(30);
        recorder.Add(10 * FrameNs60, new Rgb(4, 5, 6), Chest(1));
        var data = (await recorder.FinishAsync())!;
        Assert.Equal(1, data.FrameCount);
        Assert.Equal(30, data.TargetFps);

        recorder.Cancel();
        Assert.Null(await recorder.FinishAsync());
    }

    // ── 서버로 보낼 결과 ─────────────────────────────────────

    /// <summary>정답을 아는 가짜 측정(기본 30초). dropEvery를 주면 그 간격마다 1장씩 빠뜨린다(끊김 흉내)</summary>
    private static OnDeviceCaptureData FakeCapture(double hr = 72, double rr = 15, int dropEvery = 0, Func<int, bool>? chestAt = null, int seconds = 30)
    {
        const double fps = 60;
        var face = AnalyzerTests.FakeFace(fps, seconds + 0.5, hr);
        var chest = AnalyzerTests.FakeChest(fps, seconds + 0.5, rr);
        var t = new List<long>(); var rgb = new List<Rgb>(); var present = new List<bool>(); var motion = new List<double>();
        for (int i = 0; i < face.Length; i++)
        {
            if (dropEvery > 0 && i % dropEvery == dropEvery - 1) continue;
            long ns = (long)Math.Round(i * 1e9 / fps);
            if (ns > seconds * 1_000_000_000L) break;
            if (t.Count > 0) motion.Add(i - 1 < chest.Length ? chest[i - 1] : 0);
            t.Add(ns); rgb.Add(face[i]); present.Add(chestAt?.Invoke(i) ?? true);
        }
        return new OnDeviceCaptureData(DateTime.Now, t.ToArray(), rgb.ToArray(), motion.ToArray(), present.ToArray(), 60);
    }

    [Fact]
    public void 서버로_보낼_결과는_촬영_정보와_구간_6개를_담는다()
    {
        var (result, report) = DeviceReport.Build(FakeCapture());

        Assert.NotNull(report);
        Assert.Equal(OnDeviceEngine.Version, report.EngineVersion);
        Assert.Equal(1801, report.FrameCount);
        Assert.Equal(60.0, report.Fps, 3);
        Assert.Equal(30.0, report.DurationSec, 1);
        Assert.Equal(report.FrameCount, report.Fps * report.DurationSec, 1);   // 서버 규칙: 프레임 수 ≈ fps × 길이
        Assert.Equal(0, report.DroppedFrames);
        Assert.InRange(report.ProcessingMs, 0, 60_000);
        Assert.Equal(3, report.Segments.Count(s => s.SignalType == "HR"));
        Assert.Equal(3, report.Segments.Count(s => s.SignalType == "RR"));
        Assert.All(report.Segments.Where(s => s.SignalType == "HR"), s => Assert.InRange(s.Value!.Value, 71, 73));
        Assert.All(report.Segments.Where(s => s.SignalType == "RR"), s => Assert.InRange(s.Value!.Value, 14, 16));
        Assert.Equal(result.Segments.Count, report.Segments.Count);
    }

    /// <summary>측정 길이 선택(2026-12-01 멘토링): 1·3·5분도 20초 구간·5초 간격으로 끝까지 계산하고, 서버 한도(구간 60개·계산 60초) 안에 든다</summary>
    [Theory]
    [InlineData(60, 9)]
    [InlineData(180, 33)]
    [InlineData(300, 57)]
    public void 긴_측정도_구간을_끝까지_계산한다(int seconds, int segmentsPerSignal)
    {
        var (_, report) = DeviceReport.Build(FakeCapture(seconds: seconds));

        Assert.NotNull(report);
        Assert.Equal(seconds, report.DurationSec, 1);
        Assert.Equal(report.FrameCount, report.Fps * report.DurationSec, 1);
        Assert.Equal(segmentsPerSignal, report.Segments.Count(s => s.SignalType == "HR"));
        Assert.Equal(segmentsPerSignal, report.Segments.Count(s => s.SignalType == "RR"));
        Assert.True(segmentsPerSignal <= 60);   // 백엔드 DeviceAnalysis:MaxSegmentsPerSignal
        Assert.InRange(report.ProcessingMs, 0, 60_000);
        Assert.All(report.Segments.Where(s => s.SignalType == "HR"), s => Assert.InRange(s.Value!.Value, 71, 73));
        Assert.All(report.Segments.Where(s => s.SignalType == "RR"), s => Assert.InRange(s.Value!.Value, 14, 16));
    }

    [Fact]
    public async Task 기록기는_고른_길이가_차면_스스로_멈춘다()
    {
        var recorder = new OnDeviceRecorder(FakeFlow, durationSeconds: 60);
        int completed = 0;
        recorder.Completed += () => completed++;
        recorder.Start(60);
        for (int i = 0; i <= 60 * 61; i++) recorder.Add((long)Math.Round(i * 1e9 / 60), new Rgb(100, 100, 100), Chest((byte)(i % 7)));
        var data = await recorder.FinishAsync();

        Assert.Equal(1, completed);
        Assert.NotNull(data);
        Assert.InRange(data.TimesSec()[^1], 59.9, 60.01);
    }

    [Fact]
    public void 빠진_프레임을_세고_보정해서_값은_그대로_나온다()
    {
        var (_, report) = DeviceReport.Build(FakeCapture(dropEvery: 30));   // 30장마다 1장 빠짐 = 약 60장

        Assert.NotNull(report);
        Assert.InRange(report.DroppedFrames, 55, 65);
        Assert.All(report.Segments.Where(s => s.SignalType == "HR"), s => Assert.InRange(s.Value!.Value, 71, 73));
    }

    [Fact]
    public void 가슴이_절반_넘게_없던_구간의_호흡만_얼굴_인식_부족으로_보류한다()
    {
        // 처음 18초 동안 가슴 상자가 없음 → 0~20초 구간(가슴 10%)은 보류, 5~25초(35%)도 보류, 10~30초(60%)는 유효
        var (result, report) = DeviceReport.Build(FakeCapture(chestAt: i => i >= 18 * 60));

        var rr = report!.Segments.Where(s => s.SignalType == "RR").ToArray();
        Assert.Equal(["HOLD", "HOLD", "VALID"], rr.Select(s => s.Status));
        Assert.Equal("ROI_LOST", rr[0].HoldReason);
        Assert.Null(rr[0].Value);
        Assert.Equal(3, report.Segments.Count(s => s.SignalType == "HR" && s.Status == "VALID"));   // 심박은 그대로

        var rrSummary = result.Summary.Single(s => s.SignalType == "RR");
        Assert.Equal((1, 3), (rrSummary.ValidCount, rrSummary.TotalCount));
    }

    [Fact]
    public void 가슴이_전혀_없으면_호흡은_모두_보류하고_심박은_낸다()
    {
        var (_, report) = DeviceReport.Build(FakeCapture(chestAt: _ => false));

        Assert.All(report!.Segments.Where(s => s.SignalType == "RR"), s => Assert.Equal(("HOLD", "ROI_LOST"), (s.Status, s.HoldReason)));
        Assert.All(report.Segments.Where(s => s.SignalType == "HR"), s => Assert.Equal("VALID", s.Status));
    }

    [Fact]
    public void 너무_짧으면_서버로_보낼_결과가_없다()
    {
        var data = FakeCapture();
        var shortData = data with
        {
            TimestampsNs = data.TimestampsNs[..600], Rgb = data.Rgb[..600],
            ChestMotion = data.ChestMotion[..599], ChestPresent = data.ChestPresent[..600],
        };

        var (result, report) = DeviceReport.Build(shortData);

        Assert.Null(report);
        Assert.Equal("VIDEO_TOO_SHORT", result.ErrorCode);
    }

    // ── 서버와 맞는지 ────────────────────────────────────────

    [Fact]
    public void 분석_버전은_백엔드가_받는_버전과_같다()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(FindRepoFile("backend/WaveEye.Api/appsettings.json")));
        var serverVersion = settings.RootElement.GetProperty("DeviceAnalysis").GetProperty("CodeVersion").GetString();
        Assert.Equal(OnDeviceEngine.Version, serverVersion);
    }

    [Fact]
    public void JSON으로_바꾸면_백엔드가_기대하는_이름이_된다()
    {
        var json = JsonSerializer.Serialize(DeviceReport.Build(FakeCapture()).Report, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var name in new[] { "\"engineVersion\"", "\"fps\"", "\"durationSec\"", "\"frameCount\"", "\"droppedFrames\"", "\"processingMs\"",
                     "\"segments\"", "\"signalType\"", "\"startMs\"", "\"endMs\"", "\"status\"", "\"value\"", "\"holdReason\"" })
            Assert.Contains(name, json);
    }

    /// <summary>테스트 실행 폴더에서 위로 올라가며 저장소 안의 파일을 찾는다</summary>
    private static string FindRepoFile(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(relativePath);
    }
}
