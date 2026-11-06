namespace WaveEye.Api.Models.Dtos;

/// <summary>GET /me 응답. 토큰에서 읽은 로그인 사용자 정보.</summary>
public record MeResponse(Guid UserId, string? Email);
