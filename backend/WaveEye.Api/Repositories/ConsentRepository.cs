using Dapper;
using Npgsql;
using WaveEye.Api.Models.Entities;

namespace WaveEye.Api.Repositories;

/// <summary>
/// public.consent_records 테이블의 SQL을 담당한다.
/// 모든 쿼리에 user_id 조건을 넣는다. 백엔드는 RLS를 우회하므로 이 조건이 곧 "본인 데이터만" 보장이다.
/// </summary>
public class ConsentRepository(NpgsqlDataSource dataSource)
{
    private const string Columns =
        "consent_id, user_id, purpose, text_version, consented_at, withdrawn_at";

    /// <summary>
    /// 목적(purpose)별로 가장 최근의 "유효한"(철회되지 않은) 동의 1건씩을 가져온다.
    /// DISTINCT ON (purpose)는 PostgreSQL 전용 문법으로, ORDER BY 순서상 purpose별 첫 행만 남긴다.
    /// </summary>
    public async Task<IReadOnlyList<ConsentRecord>> GetActiveAsync(Guid userId, CancellationToken ct)
    {
        const string sql = $"""
            SELECT DISTINCT ON (purpose) {Columns}
              FROM public.consent_records
             WHERE user_id = @UserId
               AND withdrawn_at IS NULL
             ORDER BY purpose, consented_at DESC
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var rows = await connection.QueryAsync<ConsentRecord>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: ct));
        return rows.ToList();
    }

    /// <summary>같은 목적·같은 문구 버전의 유효한 동의가 이미 있으면 가져온다(없으면 null).</summary>
    public async Task<ConsentRecord?> FindActiveAsync(
        Guid userId, string purpose, string textVersion, CancellationToken ct)
    {
        const string sql = $"""
            SELECT {Columns}
              FROM public.consent_records
             WHERE user_id = @UserId
               AND purpose = @Purpose
               AND text_version = @TextVersion
               AND withdrawn_at IS NULL
             ORDER BY consented_at DESC
             LIMIT 1
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<ConsentRecord>(
            new CommandDefinition(sql,
                new { UserId = userId, Purpose = purpose, TextVersion = textVersion },
                cancellationToken: ct));
    }

    /// <summary>
    /// 동의 행을 새로 추가한다. consent_id·consented_at은 DB 기본값(gen_random_uuid(), now())으로 채워지고,
    /// RETURNING으로 저장된 행을 바로 돌려받는다.
    /// </summary>
    public async Task<ConsentRecord> InsertAsync(
        Guid userId, string purpose, string textVersion, CancellationToken ct)
    {
        const string sql = $"""
            INSERT INTO public.consent_records (user_id, purpose, text_version)
            VALUES (@UserId, @Purpose, @TextVersion)
            RETURNING {Columns}
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleAsync<ConsentRecord>(
            new CommandDefinition(sql,
                new { UserId = userId, Purpose = purpose, TextVersion = textVersion },
                cancellationToken: ct));
    }

    /// <summary>
    /// 해당 목적의 유효한 동의를 모두 철회한다(행은 지우지 않고 withdrawn_at만 채운다).
    /// 철회된 행 수를 돌려준다. 0이면 철회할 동의가 없었던 것이다.
    /// </summary>
    public async Task<int> WithdrawAsync(Guid userId, string purpose, CancellationToken ct)
    {
        const string sql = """
            UPDATE public.consent_records
               SET withdrawn_at = now()
             WHERE user_id = @UserId
               AND purpose = @Purpose
               AND withdrawn_at IS NULL
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(
            new CommandDefinition(sql, new { UserId = userId, Purpose = purpose }, cancellationToken: ct));
    }
}
