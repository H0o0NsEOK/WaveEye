namespace WaveEye.Api.Errors;

/// <summary>
/// 서비스 코드에서 "요청을 처리할 수 없다"를 알릴 때 던지는 예외.
/// ApiExceptionHandler가 잡아서 { status, title, detail, code } 형태의 응답(ProblemDetails)으로 바꾼다.
/// code는 앱이 분기 처리할 수 있는 고정 문자열이고, detail은 사람이 읽을 설명이다.
/// </summary>
public class ApiException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;

    public static ApiException BadRequest(string code, string message) => new(StatusCodes.Status400BadRequest, code, message);
    public static ApiException Forbidden(string code, string message) => new(StatusCodes.Status403Forbidden, code, message);
    public static ApiException NotFound(string code, string message) => new(StatusCodes.Status404NotFound, code, message);
    public static ApiException Conflict(string code, string message) => new(StatusCodes.Status409Conflict, code, message);
    public static ApiException TooManyRequests(string code, string message) => new(StatusCodes.Status429TooManyRequests, code, message);
    // 사용자 잘못이 아니라 서버 쪽 준비가 안 된 경우(예: 활성 모델 없음). 잠시 후 다시 시도할 수 있다.
    public static ApiException ServiceUnavailable(string code, string message) => new(StatusCodes.Status503ServiceUnavailable, code, message);
}
