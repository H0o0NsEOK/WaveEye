namespace WaveEye.Api.Options;

/// <summary>
/// appsettings.json의 "RateLimit" 섹션. 1분 동안 받을 수 있는 요청 수(넘으면 429).
/// 앱의 정상 사용량: 분석 결과 대기 4초 간격(분당 15회), 기록 자동 새로 고침 10초 간격, 기록 목록 새로 고침 1회에 최대 10회.
/// 그래서 로그인 사용자 120회는 정상 사용을 막지 않으면서, 스크립트로 쏟아붓는 요청은 막는 값이다.
/// </summary>
public class RateLimitOptions
{
    public const string SectionName = "RateLimit";

    /// <summary>false면 제한하지 않는다(부하 시험 등)</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>로그인한 사용자 1명이 1분에 보낼 수 있는 요청 수 (사용자 ID 기준으로 셈)</summary>
    public int UserPermitPerMinute { get; set; } = 120;

    /// <summary>로그인하지 않은 요청의 IP 하나당 1분 요청 수 (/health는 제외)</summary>
    public int AnonymousPermitPerMinute { get; set; } = 30;
}
