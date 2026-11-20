using System.ComponentModel.DataAnnotations;

namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /reports/ai-summary 요청 본문. 둘 중 하나:
///   기간: { "from": "2026-11-14", "to": "2026-11-20", "timeZone": "Asia/Seoul" } (리포트 화면, 둘 다 포함)
///   고른 날짜: { "dates": ["2026-11-10", "2026-11-13", "2026-11-17"], "timeZone": "Asia/Seoul" } (기록 탭 달력에서 하루씩 고름, 2026-11-20)
/// 날짜는 timeZone 기준. 연속한 7일이면 지난주 대비도 함께 해설한다.
/// </summary>
public class AiSummaryRequest
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<DateOnly>? Dates { get; set; }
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
