using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Options;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 휴대폰 분석 결과 검사(POST /measurements/{id}/device-result, DB에 가기 전).
/// 서버가 값을 다시 계산할 수 없으므로 형식·범위 검사와 서버 쪽 요약 계산이 맞는지 확인한다.
/// </summary>
public class DeviceResultRulesTests
{
    private static readonly MeasurementOptions Capture = TestHelpers.LoadMeasurementOptions();
    private static readonly DeviceAnalysisOptions Device = TestHelpers.LoadOptions<DeviceAnalysisOptions>(DeviceAnalysisOptions.SectionName);

    private static DeviceSegmentDto Valid(string type, int startSec, double value) =>
        new(type, startSec * 1000, (startSec + 20) * 1000, "VALID", value, null);

    private static DeviceSegmentDto Hold(string type, int startSec, string reason) =>
        new(type, startSec * 1000, (startSec + 20) * 1000, "HOLD", null, reason);

    /// <summary>폰 시험(2026-11-13)과 비슷한 정상 결과: 60fps 30초, 심박 3구간, 호흡 1구간 유효</summary>
    private static DeviceResultRequest Good(IReadOnlyList<DeviceSegmentDto>? segments = null, string engine = "analysis-0.2",
        double fps = 59.4, double duration = 30.0, int frames = 1782) =>
        new(engine, fps, duration, frames, 4, 420, segments ??
        [
            Valid("HR", 0, 76.6), Valid("HR", 5, 77.1), Valid("HR", 10, 75.9),
            Valid("RR", 0, 8.6), Hold("RR", 5, "OUT_OF_RANGE"), Hold("RR", 10, "OUT_OF_RANGE"),
        ]);

    private static string Code(DeviceResultRequest request) =>
        Assert.Throws<ApiException>(() => DeviceResultRules.Validate(request, Capture, Device)).Code;

    // ── 통과하는 경우 ─────────────────────────────────────────

    [Fact]
    public void 정상_결과는_통과하고_요약은_서버가_계산한다()
    {
        var result = DeviceResultRules.Validate(Good(), Capture, Device);

        Assert.Equal(6, result.Segments.Count);
        var hr = result.Summaries.Single(s => s.SignalType == "HR");
        var rr = result.Summaries.Single(s => s.SignalType == "RR");
        Assert.Equal(76.5m, hr.MeanValue);            // (76.6 + 77.1 + 75.9) / 3 = 76.533 → 76.5
        Assert.Equal((short)3, hr.ValidCount);
        Assert.Equal((short)3, hr.TotalCount);
        Assert.Equal(8.6m, rr.MeanValue);
        Assert.Equal((short)1, rr.ValidCount);
        Assert.Equal((short)3, rr.TotalCount);
    }

    [Fact]
    public void 호흡_구간이_없으면_요약은_0개_중_0개()
    {
        var result = DeviceResultRules.Validate(Good([Valid("HR", 0, 70), Valid("HR", 5, 71), Valid("HR", 10, 72)]), Capture, Device);
        var rr = result.Summaries.Single(s => s.SignalType == "RR");
        Assert.Null(rr.MeanValue);
        Assert.Equal((short)0, rr.ValidCount);
        Assert.Equal((short)0, rr.TotalCount);
    }

    [Fact]
    public void 유효_구간이_없으면_평균은_비어_있다()
    {
        var result = DeviceResultRules.Validate(Good(
            [Hold("HR", 0, "ROI_LOST"), Hold("HR", 5, "LOW_PERIODICITY"), Hold("HR", 10, "ROI_LOST")]), Capture, Device);
        var hr = result.Summaries.Single(s => s.SignalType == "HR");
        Assert.Null(hr.MeanValue);
        Assert.Equal((short)0, hr.ValidCount);
        Assert.Equal((short)3, hr.TotalCount);
    }

    [Fact]
    public void 초당_30장_기기도_통과한다()
    {
        DeviceResultRules.Validate(Good(fps: 29.9, frames: 898), Capture, Device);
    }

    // ── 분석 버전 ─────────────────────────────────────────────

    [Theory]
    [InlineData("analysis-0.1")]
    [InlineData("")]
    [InlineData("engine-0.2")]
    public void 등록된_버전이_아니면_UNKNOWN_ENGINE(string engine)
    {
        Assert.Equal("UNKNOWN_ENGINE", Code(Good(engine: engine)));
    }

    // ── 촬영 정보 ─────────────────────────────────────────────

    [Theory]
    [InlineData(20.0, 30.0, 600)]     // fps가 너무 낮음
    [InlineData(70.0, 30.0, 2100)]    // fps가 너무 높음
    [InlineData(60.0, 15.0, 900)]     // 너무 짧음
    [InlineData(60.0, 320.0, 19200)]  // 너무 김(5분 + 여유 5초 초과)
    [InlineData(60.0, 30.0, 900)]     // 프레임 수가 fps × 길이(1800)의 절반
    [InlineData(60.0, 30.0, 0)]       // 프레임 수 없음
    public void 촬영_정보가_범위를_벗어나면_INVALID_CAPTURE(double fps, double duration, int frames)
    {
        Assert.Equal("INVALID_CAPTURE", Code(Good(fps: fps, duration: duration, frames: frames)));
    }

    [Fact]
    public void 계산_시간이_음수면_INVALID_CAPTURE()
    {
        Assert.Equal("INVALID_CAPTURE", Code(Good() with { ProcessingMs = -1 }));
    }

    // ── 구간 ─────────────────────────────────────────────────

    public static TheoryData<string, DeviceSegmentDto> BadSegments => new()
    {
        { "종류가 HR·RR이 아님", new DeviceSegmentDto("SPO2", 0, 20000, "VALID", 98, null) },
        { "끝이 시작보다 앞", new DeviceSegmentDto("RR", 20000, 0, "VALID", 15, null) },
        { "끝이 측정 길이를 넘음", new DeviceSegmentDto("RR", 20000, 40000, "VALID", 15, null) },
        { "호흡 값이 범위 밖", new DeviceSegmentDto("RR", 0, 20000, "VALID", 30, null) },
        { "유효인데 값 없음", new DeviceSegmentDto("RR", 0, 20000, "VALID", null, null) },
        { "유효인데 이유 있음", new DeviceSegmentDto("RR", 0, 20000, "VALID", 15, "ROI_LOST") },
        { "보류인데 값 있음", new DeviceSegmentDto("RR", 0, 20000, "HOLD", 15, "ROI_LOST") },
        { "모르는 이유 코드", new DeviceSegmentDto("RR", 0, 20000, "HOLD", null, "NO_SEGMENTS") },
        { "판정이 VALID·HOLD가 아님", new DeviceSegmentDto("RR", 0, 20000, "OK", 15, null) },
        { "signal_quality가 1보다 큼", new DeviceSegmentDto("RR", 0, 20000, "VALID", 15, null, 1.5) },
    };

    [Theory]
    [MemberData(nameof(BadSegments))]
    public void 잘못된_구간이_있으면_INVALID_SEGMENTS(string why, DeviceSegmentDto bad)
    {
        Assert.False(string.IsNullOrEmpty(why));
        Assert.Equal("INVALID_SEGMENTS", Code(Good([Valid("HR", 0, 72), bad])));
    }

    [Fact]
    public void 같은_구간이_두_번이면_INVALID_SEGMENTS()
    {
        Assert.Equal("INVALID_SEGMENTS", Code(Good([Valid("HR", 0, 72), Valid("HR", 0, 73)])));
    }

    [Fact]
    public void 심박_구간이_없으면_INVALID_SEGMENTS()
    {
        Assert.Equal("INVALID_SEGMENTS", Code(Good([Valid("RR", 0, 15)])));
    }

    [Fact]
    public void 구간이_너무_많으면_INVALID_SEGMENTS()
    {
        var many = Enumerable.Range(0, Device.MaxSegmentsPerSignal + 1)
            .Select(i => new DeviceSegmentDto("HR", i * 100, i * 100 + 20000 > 30000 ? 30000 : i * 100 + 20000, "VALID", 72, null)).ToList();
        Assert.Equal("INVALID_SEGMENTS", Code(Good(many)));
    }

    // ── 측정 길이 선택(30초·1분·3분·5분, 2026-12-01 멘토링) ─────────

    /// <summary>앱과 같은 방식(20초 창·5초 간격)으로 측정 길이 전체를 자른 구간</summary>
    private static List<DeviceSegmentDto> FullSegments(int durationSec)
    {
        var list = new List<DeviceSegmentDto>();
        for (int start = 0; start + 20 <= durationSec; start += 5)
        {
            list.Add(Valid("HR", start, 72));
            list.Add(Valid("RR", start, 15));
        }
        return list;
    }

    [Theory]
    [InlineData(30, 3)]
    [InlineData(60, 9)]
    [InlineData(180, 33)]
    [InlineData(300, 57)]
    public void 고를_수_있는_측정_길이는_모두_통과한다(int durationSec, int segmentsPerSignal)
    {
        var segments = FullSegments(durationSec);
        var result = DeviceResultRules.Validate(
            Good(segments, fps: 59.4, duration: durationSec, frames: (int)Math.Round(59.4 * durationSec)), Capture, Device);

        var hr = result.Summaries.Single(s => s.SignalType == "HR");
        Assert.Equal((short)segmentsPerSignal, hr.TotalCount);
        Assert.Equal(72m, hr.MeanValue);
    }

    [Fact]
    public void 휴대폰_분석_길이_범위는_서버_분석과_따로다()
    {
        // 서버 분석(영상 업로드)은 50MB 업로드 한도 때문에 30초(25~35초) 그대로
        Assert.Equal(25m, Capture.MinDurationSec);
        Assert.Equal(35m, Capture.MaxDurationSec);
        // 휴대폰 분석은 30초~5분(+여유 5초), 5분 구간 57개를 받아야 함
        Assert.Equal(25m, Device.MinDurationSec);
        Assert.Equal(305m, Device.MaxDurationSec);
        Assert.True(Device.MaxSegmentsPerSignal >= FullSegments(300).Count / 2);
    }

    [Fact]
    public void 심박_범위_경계값은_통과한다()
    {
        DeviceResultRules.Validate(Good([Valid("HR", 0, 40), Valid("HR", 5, 180), Valid("RR", 0, 8), Valid("RR", 5, 28)]), Capture, Device);
    }

    // ── 설정이 DB 모델과 맞는지 ───────────────────────────────

    [Fact]
    public void 설정의_휴대폰_모델이_등록_SQL과_같다()
    {
        Assert.Equal("ONDEVICE_POS_CHEST_OF", Device.Algorithm);
        Assert.Equal("analysis-0.2", Device.CodeVersion);
        var sql = TestHelpers.ReadBackendFile("sql/2026-11-13_models_ondevice_0_2.sql");
        Assert.Contains($"'{Device.Algorithm}', '{Device.CodeVersion}'", sql);
    }

    [Fact]
    public void 보류_이유_코드는_엔진과_같다()
    {
        var engine = File.ReadAllText(Path.Combine(FindRepoRoot(), "ai", "engine", "analyze.py"));
        foreach (var reason in DeviceResultRules.HoldReasons) Assert.Contains($"\"{reason}\"", engine);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "ai", "engine"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("저장소 최상위를 찾지 못했습니다.");
    }
}
