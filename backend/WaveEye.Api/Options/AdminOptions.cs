namespace WaveEye.Api.Options;

/// <summary>
/// "Admin" 설정. 운영 현황(/admin)을 볼 수 있는 관리자 계정 목록.
/// 값은 appsettings.json에 넣지 않고 user-secrets(Admin:UserIds) 또는 환경 변수(Admin__UserIds)로 넣는다.
/// </summary>
public class AdminOptions
{
    public const string SectionName = "Admin";

    /// <summary>
    /// 관리자 사용자 ID(Supabase Auth의 사용자 ID = 토큰의 sub). 여러 명이면 쉼표로 구분한다.
    /// 예: "11111111-2222-3333-4444-555555555555,aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"
    /// 비어 있으면 아무도 볼 수 없다(설정을 빠뜨려도 열리지 않게 하는 안전한 기본값).
    /// 이메일이 아니라 ID로 정하는 이유: ID는 바뀌지 않고 다른 사람이 같은 값을 가질 수 없다.
    /// </summary>
    public string UserIds { get; set; } = string.Empty;

    /// <summary>쉼표로 구분된 문자열을 ID 집합으로 바꾼다. 형식이 틀린 값은 건너뛴다.</summary>
    public IReadOnlySet<Guid> GetUserIdSet()
    {
        var set = new HashSet<Guid>();
        foreach (var part in UserIds.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (Guid.TryParse(part, out var id))
            {
                set.Add(id);
            }
        }
        return set;
    }
}
