namespace WaveEye.Analysis.Tests;

/// <summary>
/// 실시간 심박 안정 기준(재홍 PR #48 test_hr_spread.py와 같은 입력·기대값):
/// 최근 5개 계산값의 차이(최대 - 최소)가 10 이하면 안정, 넘으면 흔들림(UNSTABLE).
/// </summary>
public class HrSpreadTests
{
    private static readonly BandConfig Hr = OnDeviceEngine.Config.Hr;
    private static readonly double Ok = StreamOptions.Default.HrSpreadOk;

    private static double Spread(double[] v) => v.Max() - v.Min();

    [Fact]
    public void 기준은_10이다()
    {
        Assert.Equal(10.0, Ok);
        Assert.Equal(5, StreamOptions.Default.HrSpreadCount);
    }

    [Fact]
    public void 차이_8은_안정_12는_흔들림()
    {
        double[] calm = [100, 104, 108, 101, 106];    // 차이 8
        double[] shaky = [100, 104, 112, 101, 106];   // 차이 12
        Assert.True(Spread(calm) <= Ok);
        Assert.True(Spread(shaky) > Ok);
        Assert.Null(MeasurementIssue.Of(105, null, Spread(calm) <= Ok, Hr));
        Assert.Equal(MeasurementIssue.Unstable, MeasurementIssue.Of(105, null, Spread(shaky) <= Ok, Hr));
    }
}
