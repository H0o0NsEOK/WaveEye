namespace WaveEye.Api.Options;

/// <summary>
/// "AiReport" 설정 섹션: AI 리포트 해설(POST /reports/ai-summary).
/// 모델·출력 길이·지시문 버전은 재홍의 ai/report/ai_report_eval.py(지시문 v8, 2026-11-24)와 같다. 한도는 팀 결정(2026-11-20).
/// </summary>
public class AiReportOptions
{
    public const string SectionName = "AiReport";

    /// 전달서에서 시험한 모델. 바꾸면 지시문 시험을 다시 해야 한다(between_tools 생각 끄기는 이 모델 전용)
    public string Model { get; set; } = "claude-sonnet-5-5";

    /// 답변 최대 길이(토큰). 3~5문장이면 150토큰 안팎이지만 생각에 토큰을 쓰면 400으로는 답이 빈 채로 올 수 있어 1000(전달서 v6, 요금은 쓴 만큼)
    public int MaxTokens { get; set; } = 1000;

    /// 지시문 버전. 지시문(AiReportRules.SystemPrompt)을 바꾸면 올린다 → 옛 해설을 재사용하지 않는다
    public string PromptVersion { get; set; } = "v8";

    /// 사용자 1명이 하루(한국 시간)에 새로 만들 수 있는 해설 수. 저장된 해설을 다시 보는 것은 세지 않는다
    public int DailyLimitPerUser { get; set; } = 5;

    /// 서비스 전체 하루 새 해설 수(잔액 보호, 1번 약 0.003달러)
    public int DailyLimitTotal { get; set; } = 200;

    /// 이보다 적게 측정한 기간은 Claude를 부르지 않고 고정 문장을 준다
    public int MinMeasurements { get; set; } = 3;

    /// Claude 응답을 기다리는 최대 시간(초)
    public int TimeoutSeconds { get; set; } = 30;
}
