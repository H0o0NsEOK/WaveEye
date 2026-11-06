namespace WaveEye.Api.Models.Dtos;

/// <summary>GET /health 응답. JSON으로는 { "status": ..., "database": ... }가 된다.</summary>
public record HealthResponse(string Status, string Database);
