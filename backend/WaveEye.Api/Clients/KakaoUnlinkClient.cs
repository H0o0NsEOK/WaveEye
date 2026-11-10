using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using WaveEye.Api.Options;

namespace WaveEye.Api.Clients;

/// <summary>
/// 카카오 로그인 연결 끊기 (어드민 키 방식).
/// 탈퇴한 카카오 사용자의 "연결된 서비스"에서 WaveEye를 없앤다.
/// </summary>
public class KakaoUnlinkClient(HttpClient httpClient, IOptions<KakaoOptions> options)
{
    private readonly KakaoOptions _options = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.AdminKey);

    /// <summary>POST https://kapi.kakao.com/v1/user/unlink. 이미 끊긴 사용자(-101)는 성공으로 본다.</summary>
    public async Task UnlinkAsync(string kakaoUserId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://kapi.kakao.com/v1/user/unlink")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["target_id_type"] = "user_id",
                ["target_id"] = kakaoUserId,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("KakaoAK", _options.AdminKey);

        using var response = await httpClient.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return;

        var body = await response.Content.ReadAsStringAsync(ct);
        if (body.Contains("\"code\":-101")) return;   // 이미 연결이 없는 사용자
        throw new HttpRequestException($"카카오 연결 끊기 실패: {(int)response.StatusCode} {body[..Math.Min(body.Length, 200)]}");
    }
}