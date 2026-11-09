namespace WaveEye.Services;

/// <summary>화면 전환 도우미. 모든 화면은 NavigationPage 위에서 시스템 제목 표시줄 없이 동작한다.</summary>
public static class Nav
{
    static Page Root => Application.Current!.Windows[0].Page!;
    static INavigation N => Root.Navigation;

    public static Task Push(Page page) => N.PushAsync(page, true);
    public static Task Pop() => N.NavigationStack.Count > 1 ? N.PopAsync(true) : Task.CompletedTask;
    public static Task PopToRoot() => N.PopToRootAsync(true);

    /// <summary>현재 화면을 새 화면으로 바꾼다(뒤로 가기 시 이전 화면이 남지 않음).</summary>
    public static async Task Replace(Page page)
    {
        var stack = N.NavigationStack;
        var current = stack.Count > 0 ? stack[^1] : null;
        await N.PushAsync(page, true);
        if (current != null && N.NavigationStack.Contains(current) && N.NavigationStack.Count > 1) N.RemovePage(current);
    }

    /// <summary>앱의 시작 지점을 바꾼다(로그인 완료, 로그아웃 등).</summary>
    public static void SetRoot(Page page)
    {
        var nav = new NavigationPage(page) { BarBackgroundColor = C.Bg, BarTextColor = C.Ink, BackgroundColor = C.Bg };
        Application.Current!.Windows[0].Page = nav;
    }

    public static Page? Current => N.NavigationStack.LastOrDefault();
}
