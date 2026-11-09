using WaveEye.Api.Errors;
using WaveEye.Api.Models.Dtos;

namespace WaveEye.Api.Tests;

/// <summary>
/// 목록·날짜별 평균·측정 생성의 입력 검사.
/// 잘못된 입력은 DB에 가기 전에 400으로 막혀야 한다(저장소가 null이라 DB까지 가면 테스트가 실패함).
/// </summary>
public class QueryValidationTests
{
    private readonly WaveEye.Api.Services.MeasurementService _service = TestHelpers.CreateServiceForValidation();
    private static readonly Guid UserId = Guid.NewGuid();

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    [InlineData(-1)]
    public async Task 목록_limit이_1에서_50_밖이면_INVALID_LIMIT(int limit)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.ListAsync(UserId, null, null, null, limit, CancellationToken.None));
        Assert.Equal("INVALID_LIMIT", ex.Code);
    }

    [Fact]
    public async Task 목록_기간의_from이_to보다_늦으면_INVALID_PERIOD()
    {
        var from = new DateTimeOffset(2026, 11, 7, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 11, 6, 0, 0, 0, TimeSpan.Zero);
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.ListAsync(UserId, null, from, to, 20, CancellationToken.None));
        Assert.Equal("INVALID_PERIOD", ex.Code);
    }

    [Fact]
    public async Task 날짜별_평균_from이_to보다_늦으면_INVALID_PERIOD()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.GetDailySummaryAsync(UserId, new DateOnly(2026, 11, 30), new DateOnly(2026, 11, 1), null, CancellationToken.None));
        Assert.Equal("INVALID_PERIOD", ex.Code);
    }

    [Fact]
    public async Task 날짜별_평균_기간이_366일을_넘으면_INVALID_PERIOD()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.GetDailySummaryAsync(UserId, new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 2), null, CancellationToken.None));
        Assert.Equal("INVALID_PERIOD", ex.Code);
    }

    [Theory]
    [InlineData("Mars/Base")]
    [InlineData("한국")]
    public async Task 날짜별_평균_시간대_이름이_틀리면_INVALID_TIME_ZONE(string timeZone)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.GetDailySummaryAsync(UserId, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), timeZone, CancellationToken.None));
        Assert.Equal("INVALID_TIME_ZONE", ex.Code);
    }

    [Fact]
    public void 기본_시간대_Asia_Seoul을_서버가_인식한다()
    {
        // 배포 서버(Linux 컨테이너)에 시간대 데이터가 없으면 daily-summary가 전부 400이 된다. 그걸 미리 잡는다.
        Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(WaveEye.Api.Services.MeasurementService.DefaultTimeZone, out _));
    }

    [Fact]
    public async Task 측정_생성_clientRequestId가_빈_UUID면_INVALID_CLIENT_REQUEST_ID()
    {
        var request = new CreateMeasurementRequest { ClientRequestId = Guid.Empty };
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _service.CreateAsync(UserId, request, CancellationToken.None));
        Assert.Equal("INVALID_CLIENT_REQUEST_ID", ex.Code);
    }
}
