namespace WaveEye.Services;

/// <summary>
/// 로그인 상태에 따른 화면 전환과 공통 오류 처리.
/// - 로그인 전: NavigationPage(WelcomePage) → 로그인·회원가입 화면
/// - 로그인 후: AppShell(MainPage 홈) → 기존 화면 흐름
/// 로그인/로그아웃 시 "뒤로 가기"로 이전 계정 화면이 보이지 않도록 화면 묶음 자체(창의 Page)를 바꾼다.
/// </summary>
public static class AppNav
{
    public static Page CreateStartPage() => AuthService.IsSignedIn ? new AppShell() : CreateLoginRoot();

    public static void ShowMain() => SetRoot(new AppShell());
    public static void ShowLogin() => SetRoot(CreateLoginRoot());

    static Page CreateLoginRoot() => new NavigationPage(new WelcomePage()) { BarBackgroundColor = Ui.Bg, BarTextColor = Ui.Ink };

    static void SetRoot(Page page) => MainThread.BeginInvokeOnMainThread(() =>
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null) window.Page = page;
    });

    /// <summary>
    /// API 오류를 사용자에게 알린다. 로그인이 만료됐으면(401) 로그인 화면으로 보낸다.
    /// 처리했으면 true. (호출한 쪽은 그냥 return 하면 된다)
    /// </summary>
    public static async Task<bool> HandleErrorAsync(Page page, Exception ex, string title = "문제가 생겼어요")
    {
        if (ex is ApiException { StatusCode: 401 } api)
        {
            await page.DisplayAlertAsync("다시 로그인해 주세요", api.Message, "확인");
            AuthService.ClearSession();
            ShowLogin();
            return true;
        }
        await page.DisplayAlertAsync(title, ex is ApiException a ? a.Message : $"예상하지 못한 오류예요: {ex.Message}", "확인");
        return true;
    }

    /// <summary>UTC 시각 → 기기 시간대(한국) 표시</summary>
    public static string Local(DateTime utc, string format = "yyyy.MM.dd HH:mm") =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString(format);

    public static string Num(decimal? v, string format = "0") => v is null ? "-" : v.Value.ToString(format);
}
