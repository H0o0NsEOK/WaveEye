using Dapper;
using Npgsql;

namespace WaveEye.Api.Repositories;

/// <summary>
/// public.model_versions 테이블 조회. 모델 등록·활성화는 개발팀이 SQL로 직접 한다(API로 열지 않음).
/// </summary>
public class ModelVersionRepository(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// 지금 서비스에 쓸 HR 모델과 RR 모델의 ID를 찾는다.
    /// - HR: 활성화된 'HR' 전용 모델을 우선, 없으면 'HR_RR'(둘 다 하는 모델)
    /// - RR: 활성화된 'RR' 전용 모델을 우선, 없으면 'HR_RR'
    /// 신호 종류별 활성 모델은 DB의 부분 UNIQUE 인덱스(uq_model_versions_1)로 하나뿐임이 보장된다.
    /// 둘 중 하나라도 없으면 해당 값이 null.
    /// </summary>
    public async Task<(Guid? HrModelId, Guid? RrModelId)> GetActiveModelIdsAsync(CancellationToken ct)
    {
        // ORDER BY (signal_type = 'HR') DESC : 조건이 참(true)인 행이 먼저 오게 정렬 → 전용 모델 우선
        const string sql = """
            SELECT
              (SELECT model_id FROM public.model_versions
                WHERE is_active AND signal_type IN ('HR', 'HR_RR')
                ORDER BY (signal_type = 'HR') DESC LIMIT 1) AS hr_model_id,
              (SELECT model_id FROM public.model_versions
                WHERE is_active AND signal_type IN ('RR', 'HR_RR')
                ORDER BY (signal_type = 'RR') DESC LIMIT 1) AS rr_model_id
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleAsync<(Guid?, Guid?)>(new CommandDefinition(sql, cancellationToken: ct));
    }

    /// <summary>
    /// 이름(algorithm + code_version)으로 모델 ID를 찾는다. 없으면 null.
    /// 휴대폰 분석 모델용: 이 모델은 서버 분석에 섞이지 않도록 활성화(is_active)하지 않으므로
    /// "활성 모델"로는 찾을 수 없고 이름으로 찾는다.
    /// 같은 이름에 가중치 버전(weights_version)만 다른 행이 생기면 가장 최근 것을 쓴다.
    /// </summary>
    public async Task<Guid?> GetIdByNameAsync(string algorithm, string codeVersion, CancellationToken ct)
    {
        const string sql = """
            SELECT model_id FROM public.model_versions
             WHERE algorithm = @Algorithm AND code_version = @CodeVersion
             ORDER BY created_at DESC
             LIMIT 1
            """;

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(sql,
            new { Algorithm = algorithm, CodeVersion = codeVersion }, cancellationToken: ct));
    }
}
