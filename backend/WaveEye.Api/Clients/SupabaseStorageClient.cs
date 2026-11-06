using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using WaveEye.Api.Options;

namespace WaveEye.Api.Clients;

/// <summary>
/// Supabase Storage HTTP API 호출(현재는 삭제만). service_role 키로 호출하므로 Storage 정책(RLS)을 우회한다.
///
/// 왜 SQL(DELETE FROM storage.objects)로 지우지 않나:
///   storage.objects는 파일 "목록"일 뿐이고 실제 파일은 별도 저장소에 있다. 행만 지우면 파일이 남는다.
///   그래서 Supabase는 이 테이블의 직접 삭제를 막고, Storage API로 지우게 한다.
///
/// HttpClient를 직접 new 하지 않고 AddHttpClient로 주입받는다(연결 재사용, 소켓 고갈 방지).
/// </summary>
public class SupabaseStorageClient(HttpClient httpClient, IOptions<SupabaseOptions> options)
{
    private const int MaxPathsPerRequest = 100;
    private readonly SupabaseOptions _options = options.Value;

    /// <summary>service_role 키가 설정돼 있는지 (없으면 삭제 기능을 쓸 수 없음)</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ServiceRoleKey);

    /// <summary>
    /// 여러 파일을 삭제한다. DELETE /storage/v1/object/{bucket} + { "prefixes": [경로들] } (100개씩 나눠 보냄)
    /// 이미 없는 파일은 오류 없이 건너뛴다 → 같은 경로를 여러 번 지워도 안전(재시도에 유리).
    /// 실패하면 예외를 던진다(호출한 쪽이 DELETE_FAILED로 기록하거나 작업을 중단).
    /// </summary>
    public async Task DeleteAsync(string bucket, IReadOnlyCollection<string> paths, CancellationToken ct)
    {
        if (paths.Count == 0) return;
        if (!IsConfigured) throw new InvalidOperationException("Supabase:ServiceRoleKey가 설정되지 않았습니다.");

        var url = $"{_options.Url.TrimEnd('/')}/storage/v1/object/{bucket}";
        foreach (var chunk in paths.Chunk(MaxPathsPerRequest))
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, url)
            {
                Content = JsonContent.Create(new { prefixes = chunk }),
            };
            SupabaseKeyHeaders.Apply(request, _options.ServiceRoleKey);

            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Storage 삭제 실패: {await SupabaseKeyHeaders.ReadErrorAsync(response, ct)}");
            }
        }
    }
}
