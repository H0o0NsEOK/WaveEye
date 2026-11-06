using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace WaveEye.Api.Errors;

/// <summary>
/// ApiException을 표준 오류 응답(ProblemDetails, RFC 9457)으로 바꾼다.
/// 그 외 예상하지 못한 예외는 처리하지 않고(false) 기본 처리기에 넘긴다 → 상세 내용 없이 500.
/// </summary>
public class ApiExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var apiException = exception switch
        {
            ApiException e => e,

            // 탈퇴한 사용자의 토큰: JWT는 만료 전까지 서명상 유효하지만 auth.users 행은 이미 없다.
            // 이때 user_id를 넣는 INSERT가 FK 위반(23503)으로 실패한다 → 500 대신 401로 알려 앱이 로그아웃하게 한다.
            PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation, ConstraintName: { } name }
                when name.EndsWith("_user_id", StringComparison.Ordinal)
                => new ApiException(StatusCodes.Status401Unauthorized, "ACCOUNT_NOT_FOUND",
                    "계정을 찾을 수 없습니다. 다시 로그인하세요."),

            _ => null,
        };

        if (apiException is null)
        {
            return false;
        }

        httpContext.Response.StatusCode = apiException.StatusCode;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = apiException.StatusCode,
                Title = apiException.Code,
                Detail = apiException.Message,
                Extensions = { ["code"] = apiException.Code },
            },
        });
    }
}
