using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>
/// 측정 시각(measured_at, 2026-11-23): 앱이 보낸 시작 시각을 검사해 저장하고,
/// 목록·날짜별 평균·AI 리포트가 created_at이 아니라 measured_at으로 세는지 확인한다.
/// </summary>
public class MeasuredAtTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 14, 54, 0, TimeSpan.FromHours(9));

    [Fact]
    public void 보내지_않으면_받은_시각()
    {
        Assert.Null(MeasurementService.ResolveMeasuredAt(null, Now));
    }

    [Fact]
    public void 범위_안이면_그_시각을_UTC로()
    {
        var started = Now.AddSeconds(-31);   // 30초 측정을 시작한 시각
        var at = MeasurementService.ResolveMeasuredAt(started, Now);
        Assert.Equal(started.UtcDateTime, at);
        Assert.Equal(DateTimeKind.Utc, at!.Value.Kind);   // Npgsql은 UTC DateTime만 timestamptz로 받는다

        // 인터넷이 끊겼다가 3시간 뒤 저장 → 잰 시각 그대로
        Assert.Equal(Now.AddHours(-3).UtcDateTime, MeasurementService.ResolveMeasuredAt(Now.AddHours(-3), Now));
        // 휴대폰 시계가 조금 빠름(3분)
        Assert.Equal(Now.AddMinutes(3).UtcDateTime, MeasurementService.ResolveMeasuredAt(Now.AddMinutes(3), Now));
    }

    [Theory]
    [InlineData(-24 * 60 - 1)]   // 하루보다 오래됨
    [InlineData(6)]              // 5분 넘게 미래
    [InlineData(-60 * 24 * 365)] // 시계가 1년 틀림
    public void 범위_밖이면_거절하지_않고_받은_시각(int minutes)
    {
        Assert.Null(MeasurementService.ResolveMeasuredAt(Now.AddMinutes(minutes), Now));
    }

    [Fact]
    public void 서버_범위는_DB_CHECK보다_좁다()
    {
        // DB ck_measurements_4: created_at - 25시간 ~ created_at + 10분
        Assert.True(MeasurementService.MeasuredAtMaxAge < TimeSpan.FromHours(25));
        Assert.True(MeasurementService.MeasuredAtMaxAhead < TimeSpan.FromMinutes(10));
        var sql = TestHelpers.ReadBackendFile("sql/2026-11-23_measured_at.sql");
        Assert.Contains("created_at - interval '25 hours' AND created_at + interval '10 minutes'", sql);
    }

    [Fact]
    public void 목록_날짜별_평균_AI_리포트는_측정_시각으로_센다()
    {
        var measurements = TestHelpers.ReadBackendFile("WaveEye.Api/Repositories/MeasurementRepository.cs");
        Assert.Contains("ORDER BY m.measured_at DESC", measurements);
        Assert.Contains("m.measured_at < @Before", measurements);
        Assert.Contains("(m.measured_at AT TIME ZONE @TimeZone)::date", measurements);
        Assert.DoesNotContain("m.created_at < @Before", measurements);
        Assert.DoesNotContain("ORDER BY m.created_at DESC", measurements);

        var ai = TestHelpers.ReadBackendFile("WaveEye.Api/Repositories/AiReportRepository.cs");
        Assert.DoesNotContain("m.created_at", ai);
        Assert.Contains("m.measured_at", ai);
    }
}
