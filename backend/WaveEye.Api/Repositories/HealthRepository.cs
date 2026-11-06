using Dapper;
using Npgsql;

namespace WaveEye.Api.Repositories;

/// <summary>DB 연결 상태를 확인하는 SQL을 담당한다.</summary>
public class HealthRepository(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// DB에 연결해 우리 테이블(model_versions)을 조회한다.
    /// 연결이 안 되거나 테이블이 없으면 예외가 발생한다.
    /// </summary>
    public async Task CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // SELECT 1만 하면 "연결"만 확인된다. 우리 테이블을 조회해 "스키마가 만들어졌는지"까지 확인한다.
        const string sql = "SELECT 1 FROM public.model_versions LIMIT 1";
        await connection.ExecuteScalarAsync<int?>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));
    }
}
