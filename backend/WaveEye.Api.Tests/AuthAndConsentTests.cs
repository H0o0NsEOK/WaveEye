using System.Security.Claims;
using WaveEye.Api.Auth;
using WaveEye.Api.Clients;
using WaveEye.Api.Models;
using WaveEye.Api.Models.Entities;
using WaveEye.Api.Services;

namespace WaveEye.Api.Tests;

/// <summary>동의 규칙, 토큰의 사용자 ID, Supabase 관리 API 헤더</summary>
public class AuthAndConsentTests
{
    private static ConsentRecord Consent(string purpose) => new() { ConsentId = Guid.NewGuid(), Purpose = purpose };

    [Fact]
    public void 필수_동의_2개가_모두_있으면_측정할_수_있다()
    {
        var active = new[] { Consent(ConsentPurposes.VideoUpload), Consent(ConsentPurposes.HealthData) };
        Assert.True(ConsentService.HasRequired(active));
    }

    [Theory]
    [InlineData(ConsentPurposes.VideoUpload)]
    [InlineData(ConsentPurposes.HealthData)]
    [InlineData(ConsentPurposes.DevRetention)]  // 선택 동의만으로는 안 됨
    public void 필수_동의가_하나라도_빠지면_측정할_수_없다(string onlyPurpose)
    {
        Assert.False(ConsentService.HasRequired([Consent(onlyPurpose)]));
    }

    [Fact]
    public void 동의가_하나도_없으면_측정할_수_없다()
    {
        Assert.False(ConsentService.HasRequired([]));
    }

    [Theory]
    [InlineData("VIDEO_UPLOAD", true)]
    [InlineData("HEALTH_DATA", true)]
    [InlineData("DEV_RETENTION", true)]
    [InlineData("MARKETING", false)]
    [InlineData("video_upload", false)] // 대소문자도 정확해야 함 (DB CHECK 제약과 같게)
    public void 동의_목적_이름_검사(string purpose, bool expected)
    {
        Assert.Equal(expected, ConsentPurposes.IsValid(purpose));
    }

    [Fact]
    public void 토큰의_sub가_사용자_ID가_된다()
    {
        var id = Guid.NewGuid();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", id.ToString())], "test"));
        Assert.Equal(id, user.GetUserId());
    }

    [Fact]
    public void 토큰에_sub가_없으면_예외()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "a@b.c")], "test"));
        Assert.Throws<InvalidOperationException>(() => user.GetUserId());
    }

    [Fact]
    public void 새_형식_secret_키는_apikey_헤더만_붙인다()
    {
        // sb_secret_ 키는 JWT가 아니라서 Authorization: Bearer에 넣으면 Supabase가 거부할 수 있다.
        using var request = new HttpRequestMessage(HttpMethod.Delete, "https://example.supabase.co");
        SupabaseKeyHeaders.Apply(request, "sb_secret_testvalue");

        Assert.True(request.Headers.Contains("apikey"));
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public void 예전_형식_JWT_키는_apikey와_Bearer를_둘_다_붙인다()
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, "https://example.supabase.co");
        SupabaseKeyHeaders.Apply(request, "eyJhbGciOiJIUzI1NiJ9.test.signature");

        Assert.True(request.Headers.Contains("apikey"));
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
    }
}
