using System.Security.Claims;

namespace WaveEye.Api.Auth;

/// <summary>컨트롤러에서 로그인한 사용자 정보를 꺼낼 때 쓰는 도우미.</summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Supabase 사용자 ID(auth.users.id). 토큰의 "sub" claim 값이며,
    /// DB의 user_id 컬럼과 같은 값이다. 소유권 검사는 항상 이 값으로 한다.
    /// </summary>
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var sub = user.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
        {
            throw new InvalidOperationException("토큰에 올바른 사용자 ID(sub)가 없습니다.");
        }
        return userId;
    }

    public static string? GetEmail(this ClaimsPrincipal user) => user.FindFirstValue("email");
}
