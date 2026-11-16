using WaveEye.Api.Errors;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Dtos;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 휴대폰 분석 흐름(analysisMode: DEVICE → device-result) 중 DB에 가기 전에 정해지는 것들.
/// 저장소가 null이라, 막혀야 할 요청이 DB까지 가면 NullReferenceException으로 테스트가 실패한다.
/// 실제 저장(트랜잭션)은 smoke-test.ps1의 휴대폰 분석 항목에서 실제 DB로 확인한다.
/// </summary>
public class DeviceFlowTests
{
    private readonly MeasurementService _service = TestHelpers.CreateServiceForValidation();
    private static readonly Guid UserId = Guid.NewGuid();

    // ── analysisMode ─────────────────────────────────────────

    [Theory]
    [InlineData(null, AnalysisModes.Server)]   // 기존 앱은 analysisMode를 보내지 않는다 → 서버 분석
    [InlineData("", AnalysisModes.Server)]
    [InlineData("SERVER", AnalysisModes.Server)]
    [InlineData("DEVICE", AnalysisModes.Device)]
    [InlineData(" device ", AnalysisModes.Device)] // 대소문자·앞뒤 공백은 봐준다
    public void analysisMode_값을_해석한다(string? input, string expected)
    {
        Assert.Equal(expected, MeasurementService.ParseAnalysisMode(input));
    }

    [Theory]
    [InlineData("PHONE")]
    [InlineData("ON_DEVICE")]
    public void 모르는_analysisMode는_INVALID_ANALYSIS_MODE(string input)
    {
        var ex = Assert.Throws<ApiException>(() => MeasurementService.ParseAnalysisMode(input));
        Assert.Equal("INVALID_ANALYSIS_MODE", ex.Code);
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task 측정_생성에서_잘못된_analysisMode는_DB_전에_막힌다()
    {
        var request = new CreateMeasurementRequest { ClientRequestId = Guid.NewGuid(), AnalysisMode = "PHONE" };
        var ex = await Assert.ThrowsAsync<ApiException>(() => _service.CreateAsync(UserId, request, CancellationToken.None));
        Assert.Equal("INVALID_ANALYSIS_MODE", ex.Code);
    }

    // ── 동의 규칙 ────────────────────────────────────────────

    private static ConsentRecord Consent(string purpose) => new() { ConsentId = Guid.NewGuid(), Purpose = purpose };

    [Fact]
    public void 휴대폰_분석은_건강정보_동의만_있으면_된다()
    {
        var onlyHealth = new[] { Consent(ConsentPurposes.HealthData) };
        Assert.True(ConsentService.HasHealthData(onlyHealth));
        Assert.False(ConsentService.HasRequired(onlyHealth)); // 서버 분석은 영상 업로드 동의도 필요
    }

    [Fact]
    public void 영상_동의만_있으면_휴대폰_분석도_안_된다()
    {
        Assert.False(ConsentService.HasHealthData([Consent(ConsentPurposes.VideoUpload), Consent(ConsentPurposes.DevRetention)]));
    }

    // ── 결과 저장 ────────────────────────────────────────────

    [Fact]
    public async Task 잘못된_결과는_측정을_찾기_전에_400으로_막힌다()
    {
        var request = new DeviceResultRequest("engine-9.9", 60, 30, 1800, 0, 400,
            [new DeviceSegmentDto("HR", 0, 20000, "VALID", 75, null)]);
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.SaveDeviceResultAsync(UserId, Guid.NewGuid(), request, CancellationToken.None));
        Assert.Equal("UNKNOWN_ENGINE", ex.Code);
    }

    // ── 응답 모양 ────────────────────────────────────────────

    [Fact]
    public void 영상_없는_측정의_응답에는_업로드_위치가_없다()
    {
        var response = MeasurementResponse.From(new Measurement
        {
            MeasurementId = Guid.NewGuid(), Status = MeasurementStatuses.Created, VideoStatus = VideoStatuses.None, VideoPath = null,
        });
        Assert.Null(response.UploadBucket);
        Assert.Null(response.VideoPath);
    }

    [Fact]
    public void 서버_분석_측정의_응답에는_업로드_위치가_있다()
    {
        var response = MeasurementResponse.From(new Measurement
        {
            Status = MeasurementStatuses.Created, VideoStatus = VideoStatuses.Pending, VideoPath = "u/m.mp4",
        });
        Assert.Equal("measurement-videos", response.UploadBucket);
        Assert.Equal("u/m.mp4", response.VideoPath);
    }
}
