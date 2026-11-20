using System.ComponentModel.DataAnnotations;

namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /reports/ai-summary 요청 본문. 예: { "from": "2026-11-14", "to": "2026-11-20", "timeZone": "Asia/Seoul" }
/// from·to는 timeZone 기준 날짜이며 둘 다 포함한다(리포트 화면에서 고른 기간 그대로). 7일 기간이면 지난주 대비도 함께 해설한다.
/// </summary>
public class AiSummaryRequest
{
    [Required] public DateOnly? From { get; set; }
    [Required] public DateOnly? To { get; set; }
    public string? TimeZone { get; set; }
}

/// <summary>
/// AI 해설 응답.
/// Source: AI(Claude 해설, 검사 통과) / FALLBACK(검사에 두 번 걸렸거나 호출 실패 → 서버가 숫자만 넣은 기본 문구) /
///         FIXED(측정 3번 미만·범위 밖 값 → Claude를 부르지 않은 고정 문장)
/// Cached: 같은 기록으로 전에 만든 해설을 다시 돌려줬는지(하루 한도에 세지 않음)
/// MeasurementCount: 해설에 쓴 유효 측정 수
/// </summary>
public record AiSummaryResponse(string Summary, string Source, bool Cached, DateTimeOffset GeneratedAt, int MeasurementCount);
