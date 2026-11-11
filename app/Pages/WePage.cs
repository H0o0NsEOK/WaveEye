namespace WaveEye.Pages;

/// <summary>모든 화면의 기반. 시스템 제목 표시줄을 숨기고 피그마 배경색을 적용한다.</summary>
public abstract class WePage : ContentPage
{
    protected WePage()
    {
        BackgroundColor = C.Bg;
        NavigationPage.SetHasNavigationBar(this, false);
    }

    /// <summary>화면에 표시할 안내·오류를 앱 디자인 팝업으로 보여준다.</summary>
    protected Task Notify(string title, string message) => Dialog.AlertAsync(this, title, message);

    /// <summary>팝업이 열려 있으면 뒤로 가기는 팝업 닫기(취소)로 처리한다.</summary>
    protected override bool OnBackButtonPressed() => Dialog.TryDismiss(this) || base.OnBackButtonPressed();
}
