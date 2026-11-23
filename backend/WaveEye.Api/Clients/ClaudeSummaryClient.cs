using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using WaveEye.Api.Options;

namespace WaveEye.Api.Clients;

/// <summary>Claude 답변 한 번. Text = 글자(text) 블록만 이어 붙인 것, StopReason = end_turn / max_tokens / refusal 등</summary>
public record AiModelReply(string Text, string? StopReason);

/// <summary>해설을 만들어 주는 모델. 테스트에서는 가짜로 바꿔 끼운다(실제 API를 부르지 않게)</summary>
public interface IAiSummaryModel
{
    bool IsConfigured { get; }
    string ModelName { get; }
    Task<AiModelReply> GenerateAsync(string system, string user, CancellationToken ct);
}

/// <summary>
/// Claude API 호출(공식 C# SDK, NuGet "Anthropic"). 설정은 재홍의 백엔드 전달서 3번과 같다:
///   - 모델 claude-sonnet-5-5, max_tokens 1000(설정 AiReport:MaxTokens)
///   - thinking {"type": "between_tools"}: 이 모델에서 "생각 끄기". "disabled"는 400으로 거절된다.
///     C# SDK 타입에 아직 between_tools가 없어 JSON으로 직접 넣는다(Claude API 문서의 C# 방법).
///   - 답변은 content[0]이 아니라 type이 text인 블록만 모아 읽는다(생각 블록이 앞에 올 수 있음)
/// 키는 서버 설정(Anthropic:ApiKey)에만 있고 앱에는 없다. AnthropicClient는 연결을 재사용하므로 하나만 만들어 쓴다(싱글턴 등록).
/// </summary>
public sealed class ClaudeSummaryClient(IOptions<AnthropicOptions> anthropic, IOptions<AiReportOptions> report) : IAiSummaryModel, IDisposable
{
    private readonly AiReportOptions _report = report.Value;
    private readonly Lazy<AnthropicClient> _client = new(() => new AnthropicClient { ApiKey = anthropic.Value.ApiKey.Trim() });

    public bool IsConfigured { get; } = !string.IsNullOrWhiteSpace(anthropic.Value.ApiKey);
    public string ModelName => _report.Model;

    public async Task<AiModelReply> GenerateAsync(string system, string user, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _report.TimeoutSeconds)));

        var response = await _client.Value.Messages.Create(new MessageCreateParams
        {
            Model = _report.Model,
            MaxTokens = _report.MaxTokens,
            System = system,
            Thinking = new ThinkingConfigParam(JsonSerializer.SerializeToElement(new { type = "between_tools" })),
            Messages = [new UserMessageParam { Content = user }],
        }, timeout.Token);

        var text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)).Trim();
        return new AiModelReply(text, response.StopReason?.Raw());   // Raw() = API가 보낸 글자 그대로(end_turn, refusal 등)
    }

    public void Dispose()
    {
        if (_client.IsValueCreated) _client.Value.Dispose();
    }
}
