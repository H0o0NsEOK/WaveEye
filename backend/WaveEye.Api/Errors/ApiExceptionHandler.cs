using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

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
        if (exception is not ApiException apiException)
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
