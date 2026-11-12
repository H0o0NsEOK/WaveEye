namespace WaveEye.Api.Options;

/// <summary>
/// appsettings.json / user-secrets의 "Supabase" 섹션과 연결되는 설정 클래스.
/// ServiceRoleKey는 비밀값이므로 user-secrets 또는 환경 변수로만 넣는다.
/// </summary>
public class SupabaseOptions
{
    public const string SectionName = "Supabase";

    /// <summary>예: https://&lt;프로젝트 ref&gt;.supabase.co (공개 정보라 appsettings.json에 둔다)</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>RLS를 우회하는 관리자 키. 로그·응답에 절대 남기지 않는다.</summary>
    public string ServiceRoleKey { get; set; } = string.Empty;

    /// <summary>
    /// 공개용 키(sb_publishable_...). 앱에도 들어 있는 공개 정보라 appsettings.json에 둔다.
    /// 운영 현황 웹 화면(/admin)이 Supabase 로그인을 할 때 쓴다. 이 키만으로는 RLS가 허용한 것만 할 수 있다.
    /// </summary>
    public string PublishableKey { get; set; } = string.Empty;
}
