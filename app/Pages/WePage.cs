namespace WaveEye.Pages;

/// <summary>모든 화면의 기반. 시스템 제목 표시줄을 숨기고 피그마 배경색을 적용한다.</summary>
public abstract class WePage : ContentPage
{
    protected WePage()
    {
        BackgroundColor = C.Bg;
        NavigationPage.SetHasNavigationBar(this, false);
    }

    /// <summary>화면에 표시할 오류를 사용자 문구로 안내한다.</summary>
    protected Task Notify(string title, string message) => DisplayAlertAsync(title, message, "확인");
}
