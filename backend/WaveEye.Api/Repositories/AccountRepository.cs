using Dapper;
using Npgsql;

namespace WaveEye.Api.Repositories;

/// <summary>회원 탈퇴에 필요한 조회</summary>
public class AccountRepository(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// 사용자 폴더({user_id}/...)에 있는 모든 파일 경로.
    /// measurements.video_path만 보면 "측정을 만들기 전에 올린 파일"이나 이미 정리된 측정의 남은 파일을 놓칠 수 있어서,
    /// Storage의 파일 목록(storage.objects)을 직접 본다.
    /// </summary>
    public async Task<IReadOnlyList<string>> ListUserFilesAsync(string bucket, Guid userId, CancellationToken ct)
    {
        // uuid에는 LIKE의 특수문자(%, _)가 없으므로 접두어 검색이 안전하다.
        const string sql = """
            SELECT name
              FROM storage.objects
             WHERE bucket_id = @Bucket
               AND name LIKE @Prefix
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(sql,
            new { Bucket = bucket, Prefix = $"{userId}/%" }, cancellationToken: ct));
        return rows.AsList();
    }
}
