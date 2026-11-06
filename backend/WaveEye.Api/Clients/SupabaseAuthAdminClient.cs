using System.Net;
using Microsoft.Extensions.Options;
using WaveEye.Api.Options;

namespace WaveEye.Api.Clients;

/// <summary>
/// Supabase Auth 관리 API (service_role 권한). 현재는 회원 탈퇴용 사용자 삭제만.
/// auth.users 행이 지워지면 우리 테이블의 user_id FK(ON DELETE CASCADE)를 따라
/// 동의·측정·분석 작업·결과가 DB에서 함께 삭제된다.
/// </summary>
public class SupabaseAuthAdminClient(HttpClient httpClient, IOptions<SupabaseOptions> options)
{
    private readonly SupabaseOptions _options = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ServiceRoleKey);

    /// <summary>DELETE /auth/v1/admin/users/{id}. 이미 없는 사용자(404)는 성공으로 본다(재시도 안전).</summary>
    public async Task DeleteUserAsync(Guid userId, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("Supabase:ServiceRoleKey가 설정되지 않았습니다.");

        var url = $"{_options.Url.TrimEnd('/')}/auth/v1/admin/users/{userId}";
        using var request = new HttpRequestMessage(HttpMethod.Delete, url);
        SupabaseKeyHeaders.Apply(request, _options.ServiceRoleKey);

        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
        {
            throw new HttpRequestException($"Auth 사용자 삭제 실패: {await SupabaseKeyHeaders.ReadErrorAsync(response, ct)}");
        }
    }
}
