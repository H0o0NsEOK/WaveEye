using MShapes = Microsoft.Maui.Controls.Shapes;

namespace WaveEye.Pages;

/// <summary>
/// 큰 글씨 모드 스위치(2026-11-26). 은행 앱의 "큰 글씨" 보기처럼 홈 머리말에 바로 보이게 두고,
/// 마이페이지 → 화면 설정에도 같은 스위치를 둔다. 누르면 MainTabsPage.ApplyLargeText로 화면을 새로 그린다.
/// 스위치 자체의 글자는 모드와 관계없이 같은 크기(켜도 홈 머리말 자리가 넘치지 않게).
/// </summary>
public static class LargeTextSwitch
{
    /// <summary>홈 머리말(로고 오른쪽)의 알약 모양 스위치: "큰 글씨" + 켜짐/꺼짐 표시</summary>
    public static View HomePill()
    {
        bool on = LargeText.On;
        var label = new Label
        {
            Text = "큰 글씨",
            FontSize = 14,
            FontAttributes = FontAttributes.Bold,
            TextColor = on ? C.Teal : C.Ink,
            VerticalOptions = LayoutOptions.Center,
        };
        var row = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { label, Track(on) } };
        var pill = new Border
        {
            HeightRequest = 44,
            Padding = new Thickness(12, 0, 8, 0),
            BackgroundColor = on ? C.Mint : C.Surface,
            Stroke = on ? C.Teal : C.Line,
            StrokeThickness = on ? 1.2 : 1,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 22 },
            VerticalOptions = LayoutOptions.Center,
            Content = row,
        };
        Describe(pill, on);
        Ui.OnTap(pill, () => MainTabsPage.ApplyLargeText(!on));
        return pill;
    }

    /// <summary>마이페이지 → 화면 설정 줄: 아이콘 + 제목·설명 + 스위치(줄 전체를 눌러도 바뀜)</summary>
    public static View SettingRow()
    {
        bool on = LargeText.On;
        var text = Ui.V(4,
            Ui.Text("큰 글씨 모드", 16, C.Ink, true),
            Ui.Text(on ? "켜져 있어요. 앱의 글자를 크게 보여 드려요" : "앱의 글자를 크게 보여 드려요", 12, C.Body));
        text.VerticalOptions = LayoutOptions.Center;
        var track = Track(on);
        track.VerticalOptions = LayoutOptions.Center;
        var row = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) },
            ColumnSpacing = 16,
            Padding = new Thickness(0, 14),
            BackgroundColor = Colors.Transparent,
        };
        row.Add(Icons.Get("text-size", 26, C.Teal), 0, 0);
        row.Add(text, 1, 0);
        row.Add(track, 2, 0);
        Describe(row, on);
        Ui.OnTap(row, () => MainTabsPage.ApplyLargeText(!on));
        return row;
    }

    /// <summary>켜짐/꺼짐 스위치 모양(누르는 곳은 바깥 상자)</summary>
    static Border Track(bool on)
    {
        var knob = new MShapes.Ellipse
        {
            WidthRequest = 20, HeightRequest = 20, Fill = Colors.White,
            HorizontalOptions = on ? LayoutOptions.End : LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
        };
        return new Border
        {
            WidthRequest = 44, HeightRequest = 26,
            Padding = 3,
            BackgroundColor = on ? C.Teal : C.Hint,
            StrokeThickness = 0,
            StrokeShape = new MShapes.RoundRectangle { CornerRadius = 13 },
            Content = knob,
        };
    }

    static void Describe(View view, bool on)
    {
        SemanticProperties.SetDescription(view, on ? "큰 글씨 모드 켜짐" : "큰 글씨 모드 꺼짐");
        SemanticProperties.SetHint(view, on ? "누르면 글자를 원래 크기로 보여 줘요" : "누르면 글자를 크게 보여 줘요");
    }
}
