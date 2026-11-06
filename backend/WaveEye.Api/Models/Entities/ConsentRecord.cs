namespace WaveEye.Api.Models.Entities;

/// <summary>
/// public.consent_records 테이블의 행 1개.
/// 속성 이름은 컬럼 이름의 PascalCase 형태다(consent_id → ConsentId). Dapper가 자동으로 짝짓는다.
/// </summary>
public class ConsentRecord
{
    public Guid ConsentId { get; set; }
    public Guid UserId { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public string TextVersion { get; set; } = string.Empty;

    /// <summary>timestamptz는 UTC 기준 DateTime으로 읽힌다.</summary>
    public DateTime ConsentedAt { get; set; }

    /// <summary>NULL이면 아직 유효한 동의, 값이 있으면 철회된 동의.</summary>
    public DateTime? WithdrawnAt { get; set; }
}
