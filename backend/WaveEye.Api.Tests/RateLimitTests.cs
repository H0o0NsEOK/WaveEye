using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using WaveEye.Api.Options;
using WaveEye.Api.RateLimiting;

namespace WaveEye.Api.Tests;

/// <summary>요청 횟수 제한: 누구 단위로 세는지, 한도를 넘으면 막히는지, 실제 설정값</summary>
public class RateLimitTests
{
    private static HttpContext Context(string? userId = null, string ip = "203.0.113.7")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        if (userId is not null)
        {
            // 인증된 사용자: authenticationType을 주면 IsAuthenticated = true
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId)], "Bearer"));
        }
        return context;
    }

    [Fact]
    public void 로그인한_요청은_사용자_ID로_센다()
    {
        Assert.Equal("user:abc-123", RateLimitSetup.GetPartitionKey(Context(userId: "abc-123")));
    }

    [Fact]
    public void 로그인하지_않은_요청은_IP로_센다()
    {
        Assert.Equal("ip:203.0.113.7", RateLimitSetup.GetPartitionKey(Context()));
    }

    [Fact]
    public void 같은_IP라도_사용자가_다르면_따로_센다()
    {
        Assert.NotEqual(
            RateLimitSetup.GetPartitionKey(Context(userId: "a")),
            RateLimitSetup.GetPartitionKey(Context(userId: "b")));
    }

    [Fact]
    public void 한도까지는_통과하고_넘으면_막힌다()
    {
        var options = new RateLimitOptions { UserPermitPerMinute = 3 };
        var partition = RateLimitSetup.GetPartition("user:x", options);
        using var limiter = partition.Factory(partition.PartitionKey);

        for (var i = 0; i < 3; i++)
        {
            using var lease = limiter.AttemptAcquire();
            Assert.True(lease.IsAcquired);
        }
        using var rejected = limiter.AttemptAcquire();
        Assert.False(rejected.IsAcquired);
    }

    [Fact]
    public void 비로그인_요청은_더_낮은_한도를_쓴다()
    {
        var options = new RateLimitOptions { UserPermitPerMinute = 100, AnonymousPermitPerMinute = 1 };
        var partition = RateLimitSetup.GetPartition("ip:203.0.113.7", options);
        using var limiter = partition.Factory(partition.PartitionKey);

        using var first = limiter.AttemptAcquire();
        using var second = limiter.AttemptAcquire();
        Assert.True(first.IsAcquired);
        Assert.False(second.IsAcquired);
    }

    [Fact]
    public void 꺼져_있으면_제한하지_않는다()
    {
        var options = new RateLimitOptions { Enabled = false, UserPermitPerMinute = 1 };
        var partition = RateLimitSetup.GetPartition("user:x", options);
        using var limiter = partition.Factory(partition.PartitionKey);

        for (var i = 0; i < 10; i++)
        {
            using var lease = limiter.AttemptAcquire();
            Assert.True(lease.IsAcquired);
        }
    }

    [Fact]
    public void 서버_설정값은_사용자_120회_비로그인_30회다()
    {
        // 실제 appsettings.json 값을 읽는다(값을 바꾸면 이 테스트도 함께 고쳐서 의도한 변경임을 남긴다)
        var options = TestHelpers.LoadOptions<RateLimitOptions>(RateLimitOptions.SectionName);
        Assert.True(options.Enabled);
        Assert.Equal(120, options.UserPermitPerMinute);
        Assert.Equal(30, options.AnonymousPermitPerMinute);
    }
}
