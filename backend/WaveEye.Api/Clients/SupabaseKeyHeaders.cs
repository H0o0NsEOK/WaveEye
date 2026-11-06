using System.Net.Http.Headers;

namespace WaveEye.Api.Clients;

/// <summary>
/// Supabase 관리 API(Storage·Auth)를 service_role 권한으로 부를 때 붙이는 인증 헤더.
/// 키 종류에 따라 헤더가 다르다.
/// - 새 형식 비밀 키(sb_secret_...): apikey 헤더만. (JWT가 아니라서 Authorization에 넣으면 거부될 수 있음)
/// - 예전 형식 service_role 키(eyJ...로 시작하는 JWT): apikey + Authorization: Bearer 둘 다.
/// 키 값은 절대 로그에 남기지 않는다(HttpClient 기본 로그는 헤더를 출력하지 않는다).
/// </summary>
internal static class SupabaseKeyHeaders
{
    public static void Apply(HttpRequestMessage request, string serviceKey)
    {
        request.Headers.Add("apikey", serviceKey);
        if (!serviceKey.StartsWith("sb_", StringComparison.Ordinal))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", serviceKey);
        }
    }

    /// <summary>실패 응답 본문 앞부분만 (오류 메시지 확인용, 너무 길지 않게)</summary>
    public static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        return $"{(int)response.StatusCode} {body[..Math.Min(body.Length, 200)]}";
    }
}
