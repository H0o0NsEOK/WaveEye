using WaveEye.Api.Errors;

namespace WaveEye.Api.Tests;

/// <summary>
/// 업로드 확인(upload-complete) 때 영상 정보 검사.
/// 팀 결정(2026-11-09): 촬영 30초(25~35 허용), 60FPS(24~65 허용), 짧은 변 480px 이상.
/// </summary>
public class VideoMetadataTests
{
    private readonly WaveEye.Api.Services.MeasurementService _service = TestHelpers.CreateServiceForValidation();

    [Theory]
    [InlineData(30.0, 60.0, 720, 1280)]   // 기준 그대로 (720p 세로)
    [InlineData(30.0, 59.94, 1280, 720)]  // 기기가 59.94fps로 보고하는 경우
    [InlineData(25.0, 30.0, 480, 640)]    // 경계값: 최소 길이, 30fps, 짧은 변 정확히 480
    [InlineData(35.0, 65.0, 1080, 1920)]  // 경계값: 최대 길이·최대 FPS
    public void 허용_범위의_영상은_통과한다(double duration, double fps, int width, int height)
    {
        var ex = Record.Exception(() => _service.ValidateMetadata((decimal)duration, (decimal)fps, width, height));
        Assert.Null(ex);
    }

    [Theory]
    [InlineData(60.0, 60.0, 720, 1280)]   // 이전 기준(60초) 촬영 → 거부되어야 함
    [InlineData(24.9, 60.0, 720, 1280)]   // 너무 짧음
    [InlineData(35.1, 60.0, 720, 1280)]   // 너무 김
    [InlineData(30.0, 120.0, 720, 1280)]  // FPS 너무 높음
    [InlineData(30.0, 15.0, 720, 1280)]   // FPS 너무 낮음
    [InlineData(30.0, 60.0, 360, 640)]    // 해상도 너무 낮음
    public void 범위를_벗어나면_INVALID_VIDEO_METADATA(double duration, double fps, int width, int height)
    {
        var ex = Assert.Throws<ApiException>(() => _service.ValidateMetadata((decimal)duration, (decimal)fps, width, height));
        Assert.Equal("INVALID_VIDEO_METADATA", ex.Code);
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public void 여러_항목이_틀리면_한_번에_모두_알려준다()
    {
        var ex = Assert.Throws<ApiException>(() => _service.ValidateMetadata(10, 5, 320, 240));
        Assert.Contains("길이", ex.Message);
        Assert.Contains("FPS", ex.Message);
        Assert.Contains("해상도", ex.Message);
    }

    [Fact]
    public void appsettings의_촬영_기준이_팀_결정과_같다()
    {
        var o = TestHelpers.LoadMeasurementOptions();
        Assert.Equal(25m, o.MinDurationSec);
        Assert.Equal(35m, o.MaxDurationSec);
        Assert.InRange(60m, o.MinFps, o.MaxFps);
        Assert.Equal(104_857_600, o.MaxFileSizeBytes); // Storage 버킷 한도(100MB)와 같아야 함
    }
}
