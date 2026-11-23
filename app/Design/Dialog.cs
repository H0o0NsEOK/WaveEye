using System.Runtime.CompilerServices;
using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Design;

/// <summary>팝업 성격. Danger = 되돌릴 수 없는 동작(탈퇴, 기록 버리기 등): 빨간 아이콘·빨간 확인 버튼.</summary>
public enum DialogTone { Info, Danger }

/// <summary>
/// 앱 디자인으로 그린 팝업(안드로이드 기본 회색 알림창 대체).
/// - 모양: 모서리 둥근(24) 흰 카드 + 아이콘 배지 + 굵은 제목 + 본문 + 앱 버튼. 로그아웃 확인 시트와 같은 구성.
/// - 방식: 지금 화면의 바탕(Grid) 위에 반투명 막과 카드를 겹쳐 그린다.
///   별도 화면(모달)으로 띄우지 않으므로, 측정 화면처럼 "화면이 가려지면 측정을 멈추는" 동작이 실행되지 않는다.
/// - 안드로이드 뒤로 가기 = 취소(WePage와 각 화면의 OnBackButtonPressed에서 TryDismiss 호출).
/// </summary>
public static class Dialog
{
    sealed class Session
    {
        public required Grid Root;
        public required View Overlay;
        public required TaskCompletionSource<string?> Result;
        public string? CancelValue;
    }

    static readonly ConditionalWeakTable<Page, List<Session>> Open = new();

    /// <summary>안내 팝업(버튼 1개).</summary>
    public static Task AlertAsync(Page page, string title, string message, string button = "확인", DialogTone tone = DialogTone.Info)
        => ShowAsync(page, title, message, tone, button, null, Array.Empty<string>(), button);

    /// <summary>확인 팝업(버튼 2개). accept를 누르면 true.</summary>
    public static async Task<bool> ConfirmAsync(Page page, string title, string message, string accept, string cancel, DialogTone tone = DialogTone.Info)
        => await ShowAsync(page, title, message, tone, accept, cancel, Array.Empty<string>(), cancel) == accept;

    /// <summary>
    /// 선택 팝업. 위에서부터 [keep(강조 버튼)] [options...]. 누른 버튼의 문구를 돌려준다.
    /// 뒤로 가기로 닫으면 keep을 돌려준다(아무것도 바꾸지 않는 선택).
    /// </summary>
    public static Task<string?> ChooseAsync(Page page, string title, string? message, string keep, params string[] options)
        => ShowAsync(page, title, message, DialogTone.Info, keep, null, options, keep);

    /// <summary>
    /// 선택 팝업(뒤로 가기 = 아무것도 고르지 않음). 위에서부터 [primary(강조 버튼)] [options...].
    /// 누른 버튼의 문구를 돌려주고, 뒤로 가기로 닫으면 null(예: "저장하지 않았어요" 팝업에서 그 화면에 머무르기).
    /// </summary>
    public static Task<string?> ChooseOrDismissAsync(Page page, string title, string? message, string primary, params string[] options)
        => ShowAsync(page, title, message, DialogTone.Info, primary, null, options, null);

    /// <summary>열린 팝업이 있으면 취소로 닫고 true. 안드로이드 뒤로 가기 처리용.</summary>
    public static bool TryDismiss(Page page)
    {
        page = Resolve(page);
        if (!Open.TryGetValue(page, out var list) || list.Count == 0) return false;
        Close(page, list[^1], list[^1].CancelValue);
        return true;
    }

    static Task<string?> ShowAsync(Page page, string title, string? message, DialogTone tone,
                                   string primary, string? secondary, IReadOnlyList<string> options, string? cancelValue)
    {
        page = Resolve(page);
        // 화면 바탕이 Grid가 아니면(예외적인 경우) 시스템 기본 알림창으로 대신한다
        if ((page as ContentPage)?.Content is not Grid root) return FallbackAsync(page, title, message, primary, secondary, options);

        var session = new Session { Root = root, Overlay = null!, Result = new TaskCompletionSource<string?>(), CancelValue = cancelValue };
        session.Overlay = Build(title, message, tone, primary, secondary, options, value => Close(page, session, value));

        Grid.SetRow(session.Overlay, 0);
        Grid.SetColumn(session.Overlay, 0);
        Grid.SetRowSpan(session.Overlay, Math.Max(1, root.RowDefinitions.Count));
        Grid.SetColumnSpan(session.Overlay, Math.Max(1, root.ColumnDefinitions.Count));
        root.Add(session.Overlay);
        Open.GetOrCreateValue(page).Add(session);
        return session.Result.Task;
    }

    /// <summary>앱 전체 틀(NavigationPage)이나 창의 페이지가 넘어오면, 지금 보이는 화면을 찾아 그 위에 띄운다.</summary>
    static Page Resolve(Page page)
    {
        while (true)
        {
            if (page is NavigationPage nav && nav.CurrentPage is { } current) { page = current; continue; }
            if (page.Navigation.ModalStack.LastOrDefault() is { } modal && !ReferenceEquals(modal, page)) { page = modal; continue; }
            return page;
        }
    }

    static void Close(Page page, Session session, string? value)
    {
        if (session.Result.Task.IsCompleted) return;
        session.Root.Remove(session.Overlay);
        if (Open.TryGetValue(page, out var list)) list.Remove(session);
        session.Result.TrySetResult(value);
    }

    static View Build(string title, string? message, DialogTone tone, string primary, string? secondary,
                      IReadOnlyList<string> options, Action<string?> close)
    {
        bool danger = tone == DialogTone.Danger;
        var badge = danger
            ? Ui.IconBadge("alert", 44, 22, C.Error, C.ErrorBg, 14)
            : Ui.IconBadge("info", 44, 22, C.Teal, C.Mint, 14);
        badge.HorizontalOptions = LayoutOptions.Start;

        var body = new VerticalStackLayout { Spacing = 0 };
        body.Add(badge);
        body.Add(Ui.Gap(16));
        body.Add(Ui.Title(title, 20));
        if (!string.IsNullOrWhiteSpace(message))
        {
            body.Add(Ui.Gap(8));
            body.Add(Ui.Text(message, 14, C.Body, false, 1.5));
        }
        body.Add(Ui.Gap(24));

        var buttons = new VerticalStackLayout { Spacing = 10 };
        var main = new ActionButton(primary, true, null, 50).OnClick(() => close(primary));
        if (danger) main.AsDanger();
        buttons.Add(main);
        foreach (var option in options)
        {
            var text = option;
            buttons.Add(new ActionButton(text, false, null, 50).OnClick(() => close(text)));
        }
        if (secondary is not null) buttons.Add(new ActionButton(secondary, false, null, 50).OnClick(() => close(secondary)));
        body.Add(buttons);

        var card = new Border
        {
            Content = body,
            BackgroundColor = C.Surface,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 24 },   // 모든 팝업은 모서리를 둥글게
            Padding = new Thickness(24, 24, 24, 20),
            MaximumWidthRequest = 420,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
        };
        SemanticProperties.SetHeadingLevel(card, SemanticHeadingLevel.Level1);

        var overlay = new Grid
        {
            BackgroundColor = C.Scrim,
            Padding = new Thickness(Space.Side),
            ZIndex = 1000,
            Children = { card },
        };
        // 막 위를 눌러도 뒤 화면이 눌리지 않도록 터치를 받아 둔다(막을 눌러 닫지는 않음: 실수로 닫히는 것 방지)
        overlay.GestureRecognizers.Add(new TapGestureRecognizer());
        return overlay;
    }

    static async Task<string?> FallbackAsync(Page page, string title, string? message, string primary, string? secondary, IReadOnlyList<string> options)
    {
        if (options.Count > 0) return await page.DisplayActionSheetAsync(title, primary, null, options.ToArray());
        if (secondary is null) { await page.DisplayAlertAsync(title, message ?? string.Empty, primary); return primary; }
        return await page.DisplayAlertAsync(title, message ?? string.Empty, primary, secondary) ? primary : secondary;
    }
}
