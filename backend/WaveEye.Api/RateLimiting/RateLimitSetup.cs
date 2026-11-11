using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WaveEye.Api.Options;

namespace WaveEye.Api.RateLimiting;

/// <summary>
/// 요청 횟수 제한(ASP.NET Core 기본 기능 Rate Limiting).
/// - 로그인한 요청은 "사용자 ID(sub)"별로, 로그인하지 않은 요청은 "IP"별로 따로 센다.
///   (IP로만 세면 같은 와이파이를 쓰는 여러 사람이 한 묶음이 되고, 사용자로만 세면 로그인 전 요청을 못 막는다)
/// - 방식은 고정 창(Fixed Window): 1분마다 개수를 0으로 되돌린다. 단순하고 이해하기 쉽다.
/// - 넘으면 429와 Retry-After(몇 초 뒤에 다시 하면 되는지) 헤더, 다른 오류와 같은 형식의 { code: "RATE_LIMITED" }를 돌려준다.
/// - /health는 감시 서비스가 부르므로 컨트롤러에 [DisableRateLimiting]을 붙여 뺀다.
/// </summary>
public static class RateLimitSetup
{
    public const string RejectedCode = "RATE_LIMITED";

    public static IServiceCollection AddWaveEyeRateLimiter(this IServiceCollection services, RateLimitOptions options)
    {
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
                context => GetPartition(GetPartitionKey(context), options));
            limiter.OnRejected = WriteRejectedAsync;
        });
        return services;
    }

    /// <summary>요청을 어느 묶음으로 셀지 정한다. 인증 미들웨어 뒤에서 불려야 User가 채워져 있다.</summary>
    internal static string GetPartitionKey(HttpContext context)
    {
        var userId = context.User.Identity?.IsAuthenticated == true ? context.User.FindFirst("sub")?.Value : null;
        // Render 같은 프록시 뒤에서는 UseForwardedHeaders가 RemoteIpAddress를 실제 사용자 IP로 바꿔 둔다
        return userId is not null ? $"user:{userId}" : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
    }

    /// <summary>묶음별 제한기. 같은 키는 같은 제한기를 계속 쓴다(키별로 1분 창).</summary>
    internal static RateLimitPartition<string> GetPartition(string key, RateLimitOptions options)
    {
        if (!options.Enabled)
        {
            return RateLimitPartition.GetNoLimiter(key);
        }
        var permit = key.StartsWith("user:", StringComparison.Ordinal)
            ? options.UserPermitPerMinute
            : options.AnonymousPermitPerMinute;
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,              // 기다리게 하지 않고 바로 429
            AutoReplenishment = true,
        });
    }

    private static async ValueTask WriteRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }

        // 로그에는 사용자 ID(다른 로그에도 남는 값)만 남기고, IP 주소는 남기지 않는다(개인정보 최소화)
        var key = GetPartitionKey(http);
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimit");
        logger.LogWarning("요청 횟수 제한 초과: {Partition} {Method} {Path}",
            key.StartsWith("user:", StringComparison.Ordinal) ? key : "anonymous", http.Request.Method, http.Request.Path);

        var problemDetails = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = RejectedCode,
                Detail = "요청이 너무 많습니다. 잠시 후 다시 시도하세요.",
                Extensions = { ["code"] = RejectedCode },
            },
        });
    }
}
