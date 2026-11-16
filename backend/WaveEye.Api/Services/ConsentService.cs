using WaveEye.Api.Models;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Repositories;

namespace WaveEye.Api.Services;

/// <summary>동의 관련 업무 규칙. SQL은 ConsentRepository에 맡긴다.</summary>
public class ConsentService(ConsentRepository consentRepository)
{
    /// <summary>현재 유효한 동의 목록(목적별 최신 1건)</summary>
    public Task<IReadOnlyList<ConsentRecord>> GetActiveAsync(Guid userId, CancellationToken ct) =>
        consentRepository.GetActiveAsync(userId, ct);

    /// <summary>필수 동의(VIDEO_UPLOAD, HEALTH_DATA)가 모두 유효한지. 측정 생성 전에 반드시 확인한다.</summary>
    public static bool HasRequired(IEnumerable<ConsentRecord> activeConsents)
    {
        var purposes = activeConsents.Select(c => c.Purpose).ToHashSet();
        return ConsentPurposes.Required.All(purposes.Contains);
    }

    /// <summary>건강정보 처리(HEALTH_DATA) 동의가 유효한지. 휴대폰 분석 측정은 이것만 있으면 된다(영상을 올리지 않음).</summary>
    public static bool HasHealthData(IEnumerable<ConsentRecord> activeConsents) =>
        activeConsents.Any(c => c.Purpose == ConsentPurposes.HealthData);

    public async Task<bool> HasRequiredAsync(Guid userId, CancellationToken ct) =>
        HasRequired(await consentRepository.GetActiveAsync(userId, ct));

    /// <summary>
    /// 동의를 기록한다.
    /// 같은 목적·같은 문구 버전의 유효한 동의가 이미 있으면 새로 만들지 않고 그것을 돌려준다
    /// (앱이 같은 요청을 두 번 보내도 행이 중복으로 쌓이지 않게).
    /// 문구 버전이 바뀌었다면(약관 개정) 새 행을 추가한다. 이전 행은 이력으로 남는다.
    /// </summary>
    public async Task<(ConsentRecord Record, bool Created)> GiveAsync(
        Guid userId, string purpose, string textVersion, CancellationToken ct)
    {
        var existing = await consentRepository.FindActiveAsync(userId, purpose, textVersion, ct);
        if (existing is not null)
        {
            return (existing, false);
        }

        var inserted = await consentRepository.InsertAsync(userId, purpose, textVersion, ct);
        return (inserted, true);
    }

    /// <summary>동의를 철회한다. 철회할 유효한 동의가 없었으면 false.</summary>
    public async Task<bool> WithdrawAsync(Guid userId, string purpose, CancellationToken ct)
    {
        var withdrawn = await consentRepository.WithdrawAsync(userId, purpose, ct);

        // DEV_RETENTION 철회 시 보관 중인 영상 삭제(설계 규칙)는 VideoCleanupWorker가 맡는다.
        // 철회된 동의에 연결된 영상(consent_records.withdrawn_at IS NOT NULL)을 다음 주기(기본 1분 안)에 찾아 지운다.

        return withdrawn > 0;
    }
}
