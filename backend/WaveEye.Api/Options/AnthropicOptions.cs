namespace WaveEye.Api.Options;

/// <summary>
/// "Anthropic" 설정 섹션: Claude API 키.
/// ApiKey는 비밀값이라 appsettings.json에 넣지 않고 user-secrets(Anthropic:ApiKey) 또는 환경 변수(Anthropic__ApiKey)로만 넣는다.
/// 키는 재홍(AI 담당)의 콘솔 계정에서 만든 waveeye-backend 키다(2026-11-20, 잔액에서 차감). 노출되면 바로 삭제하고 새로 만든다.
/// </summary>
public class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    /// Claude API 키. 비어 있으면 AI 해설이 503 AI_SUMMARY_UNAVAILABLE을 돌려준다(서버의 다른 기능은 그대로). 로그에 절대 남기지 않는다.
    public string ApiKey { get; set; } = string.Empty;
}
