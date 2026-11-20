using System.ComponentModel.DataAnnotations;
using WaveEye.Api.Models.Entities;

namespace WaveEye.Api.Models.Dtos;

/// <summary>
/// POST /consents 요청 본문. 예: { "purpose": "VIDEO_UPLOAD", "textVersion": "2026-11-04" }
/// 아래 속성(Attribute)의 조건을 어기면 [ApiController]가 자동으로 400을 돌려준다.
/// </summary>
public class CreateConsentRequest
{
    [Required]
    [RegularExpression("^(VIDEO_UPLOAD|HEALTH_DATA|DEV_RETENTION|AI_SUMMARY)$",
        ErrorMessage = "purpose는 VIDEO_UPLOAD, HEALTH_DATA, DEV_RETENTION, AI_SUMMARY 중 하나여야 합니다.")]
    public string Purpose { get; set; } = string.Empty;

    /// <summary>사용자가 동의한 약관 문구의 버전 (DB 컬럼 varchar(20))</summary>
    [Required]
    [StringLength(20, MinimumLength = 1)]
    public string TextVersion { get; set; } = string.Empty;
}

/// <summary>동의 1건 응답</summary>
public record ConsentResponse(Guid ConsentId, string Purpose, string TextVersion, DateTime ConsentedAt)
{
    public static ConsentResponse From(ConsentRecord record) =>
        new(record.ConsentId, record.Purpose, record.TextVersion, record.ConsentedAt);
}

/// <summary>
/// GET /consents 응답.
/// RequiredSatisfied가 true여야 측정(영상 업로드)을 시작할 수 있다.
/// </summary>
public record ConsentStatusResponse(bool RequiredSatisfied, IReadOnlyList<ConsentResponse> Active);
