using System.Numerics;

namespace WaveEye.Design;

/// <summary>
/// 피그마에 쓰인 선형(line) 아이콘을 24×24 벡터 경로로 그린다.
/// 유니코드 기호(⌂ ◎ ▤ ♡ 등)는 기기 글꼴에 없으면 네모(□)로 깨지므로 사용하지 않는다.
/// 경로 데이터는 Feather / Lucide 아이콘(MIT·ISC 라이선스)을 기반으로 한다.
/// </summary>
public static class Icons
{
    static readonly Dictionary<string, string> Data = new()
    {
        ["home"] = "M3 10 L12 3 L21 10 V20 A2 2 0 0 1 19 22 H15 V15 H9 V22 H5 A2 2 0 0 1 3 20 Z",
        ["scan"] = "M3 7 V5 A2 2 0 0 1 5 3 H7 M17 3 H19 A2 2 0 0 1 21 5 V7 M21 17 V19 A2 2 0 0 1 19 21 H17 M7 21 H5 A2 2 0 0 1 3 19 V17 M8.5 14 C9.5 15.3 10.6 16 12 16 C13.4 16 14.5 15.3 15.5 14 M9 9.5 L9 9.6 M15 9.5 L15 9.6",
        ["chart"] = "M6 20 V14 M12 20 V4 M18 20 V10",
        ["user"] = "M19 21 V19 A4 4 0 0 0 15 15 H9 A4 4 0 0 0 5 19 V21 M12 11 A4 4 0 1 0 12 3 A4 4 0 0 0 12 11 Z",
        ["heart"] = "M20.84 4.61 A5.5 5.5 0 0 0 13.06 4.61 L12 5.67 L10.94 4.61 A5.5 5.5 0 0 0 3.16 12.39 L4.22 13.45 L12 21.23 L19.78 13.45 L20.84 12.39 A5.5 5.5 0 0 0 20.84 4.61 Z",
        ["wind"] = "M9.59 4.59 A2 2 0 1 1 11 8 H2 M12.59 19.41 A2 2 0 1 0 14 16 H2 M17.73 7.73 A2.5 2.5 0 1 1 19.5 12 H2",
        ["camera"] = "M23 19 A2 2 0 0 1 21 21 H3 A2 2 0 0 1 1 19 V8 A2 2 0 0 1 3 6 H7 L9 3 H15 L17 6 H21 A2 2 0 0 1 23 8 Z M12 17 A4 4 0 1 0 12 9 A4 4 0 0 0 12 17 Z",
        ["camera-off"] = "M1 1 L23 23 M21 21 H3 A2 2 0 0 1 1 19 V8 A2 2 0 0 1 3 6 H6 M9 3 H15 L17 6 H21 A2 2 0 0 1 23 8 V17.34 M14.28 15.28 A4 4 0 1 1 8.72 9.72",
        ["chevron-left"] = "M15 18 L9 12 L15 6",
        ["chevron-right"] = "M9 18 L15 12 L9 6",
        ["eye"] = "M1 12 C3.5 7 7.4 4 12 4 C16.6 4 20.5 7 23 12 C20.5 17 16.6 20 12 20 C7.4 20 3.5 17 1 12 Z M12 15 A3 3 0 1 0 12 9 A3 3 0 0 0 12 15 Z",
        ["eye-off"] = "M17.94 17.94 A10.07 10.07 0 0 1 12 20 C7.4 20 3.5 17 1 12 C2.2 9.6 3.9 7.6 6.06 6.06 M9.9 4.24 A9.12 9.12 0 0 1 12 4 C16.6 4 20.5 7 23 12 C22.4 13.2 21.7 14.3 20.84 15.19 M14.12 14.12 A3 3 0 1 1 9.88 9.88 M1 1 L23 23",
        ["check-circle"] = "M12 22 A10 10 0 1 0 12 2 A10 10 0 0 0 12 22 Z M8.5 12 L11 14.5 L15.5 10",
        ["check"] = "M20 6 L9 17 L4 12",
        ["alert"] = "M12 22 A10 10 0 1 0 12 2 A10 10 0 0 0 12 22 Z M12 8 V12.5 M12 16 L12 16.1",
        ["info"] = "M12 22 A10 10 0 1 0 12 2 A10 10 0 0 0 12 22 Z M12 16 V11.5 M12 8 L12 8.1",
        ["lock"] = "M5 11 H19 A2 2 0 0 1 21 13 V20 A2 2 0 0 1 19 22 H5 A2 2 0 0 1 3 20 V13 A2 2 0 0 1 5 11 Z M7 11 V7 A5 5 0 0 1 17 7 V11 M12 15.5 L12 17.5",
        ["sun"] = "M12 16 A4 4 0 1 0 12 8 A4 4 0 0 0 12 16 Z M12 1.5 V3 M12 21 V22.5 M4.6 4.6 L5.7 5.7 M18.3 18.3 L19.4 19.4 M1.5 12 H3 M21 12 H22.5 M4.6 19.4 L5.7 18.3 M18.3 5.7 L19.4 4.6",
        ["sparkle"] = "M10 3 L11.8 8.2 L17 10 L11.8 11.8 L10 17 L8.2 11.8 L3 10 L8.2 8.2 Z M18.5 14.5 L19.3 16.7 L21.5 17.5 L19.3 18.3 L18.5 20.5 L17.7 18.3 L15.5 17.5 L17.7 16.7 Z",
        ["calendar"] = "M5 4 H19 A2 2 0 0 1 21 6 V20 A2 2 0 0 1 19 22 H5 A2 2 0 0 1 3 20 V6 A2 2 0 0 1 5 4 Z M16 2 V6 M8 2 V6 M3 10 H21 M8 14 L8 14.1 M12 14 L12 14.1 M16 14 L16 14.1 M8 18 L8 18.1 M12 18 L12 18.1",
        ["report"] = "M14 2 H6 A2 2 0 0 0 4 4 V20 A2 2 0 0 0 6 22 H18 A2 2 0 0 0 20 20 V8 Z M14 2 V8 H20 M8 18 V15 M12 18 V12 M16 18 V14",
        ["bookmark-plus"] = "M19 21 L12 16 L5 21 V5 A2 2 0 0 1 7 3 H17 A2 2 0 0 1 19 5 Z M12 7 V13 M9 10 H15",
        ["bookmark-check"] = "M19 21 L12 16 L5 21 V5 A2 2 0 0 1 7 3 H17 A2 2 0 0 1 19 5 Z M9 10 L11 12 L15 8",
        ["move"] = "M5 9 L2 12 L5 15 M9 5 L12 2 L15 5 M15 19 L12 22 L9 19 M19 9 L22 12 L19 15 M2 12 H22 M12 2 V22",
        ["refresh"] = "M21 4 V10 H15 M19.5 15 A8 8 0 1 1 17.66 6.34 L21 10",
        ["user-edit"] = "M11 15 H7 A4 4 0 0 0 3 19 V21 M10 11 A4 4 0 1 0 10 3 A4 4 0 0 0 10 11 Z M21.2 13.8 A1.4 1.4 0 0 0 19.2 11.8 L14 17 V19 H16 Z",
        ["book"] = "M2 4 H8 A4 4 0 0 1 12 8 V21 A3 3 0 0 0 9 18 H2 Z M22 4 H16 A4 4 0 0 0 12 8 V21 A3 3 0 0 1 15 18 H22 Z",
        ["shield"] = "M12 22 C12 22 20 18 20 12 V5 L12 2 L4 5 V12 C4 18 12 22 12 22 Z M9 12 L11 14 L15 10",
        ["message"] = "M21 11.5 A8.5 8.5 0 0 1 8.7 19.1 L3 21 L4.9 15.3 A8.5 8.5 0 1 1 21 11.5 Z",
        ["megaphone"] = "M3 10 L18 5 V19 L3 14 Z M18 9.5 A2.5 2.5 0 0 1 18 14.5 M7 15.5 L8 20 H11 L10 16.5",
        ["logout"] = "M9 21 H5 A2 2 0 0 1 3 19 V5 A2 2 0 0 1 5 3 H9 M16 17 L21 12 L16 7 M21 12 H9",
        ["login"] = "M15 3 H19 A2 2 0 0 1 21 5 V19 A2 2 0 0 1 19 21 H15 M10 17 L15 12 L10 7 M15 12 H3",
        ["video"] = "M23 7 L16 12 L23 17 Z M3 5 H14 A2 2 0 0 1 16 7 V17 A2 2 0 0 1 14 19 H3 A2 2 0 0 1 1 17 V7 A2 2 0 0 1 3 5 Z",
        ["database"] = "M12 8 C7 8 3 6.7 3 5 C3 3.3 7 2 12 2 C17 2 21 3.3 21 5 C21 6.7 17 8 12 8 Z M21 12 C21 13.7 17 15 12 15 C7 15 3 13.7 3 12 M3 5 V19 C3 20.7 7 22 12 22 C17 22 21 20.7 21 19 V5",
        ["trash"] = "M3 6 H21 M19 6 L18 20 A2 2 0 0 1 16 22 H8 A2 2 0 0 1 6 20 L5 6 M10 11 V17 M14 11 V17 M9 6 V4 A1 1 0 0 1 10 3 H14 A1 1 0 0 1 15 4 V6",
        ["signal"] = "M2 12 H5 L7.5 5 L11 19 L14 9 L16 15 L18 12 H22",
        ["trend"] = "M3 3 V21 H21 M7 15 L11 11 L14 14 L20 8",
        ["share"] = "M18 8 A3 3 0 1 0 18 2 A3 3 0 0 0 18 8 Z M6 15 A3 3 0 1 0 6 9 A3 3 0 0 0 6 15 Z M18 22 A3 3 0 1 0 18 16 A3 3 0 0 0 18 22 Z M8.59 13.51 L15.42 17.49 M15.41 6.51 L8.59 10.49",
        ["download"] = "M21 15 V19 A2 2 0 0 1 19 21 H5 A2 2 0 0 1 3 19 V15 M7 10 L12 15 L17 10 M12 15 V3",
        ["map-pin"] = "M20 10 C20 16 12 22 12 22 C12 22 4 16 4 10 A8 8 0 0 1 20 10 Z M12 13 A3 3 0 1 0 12 7 A3 3 0 0 0 12 13 Z",
        ["phone"] = "M22 16.9 V19.9 A2 2 0 0 1 19.8 21.9 A19.8 19.8 0 0 1 11.2 18.9 A19.5 19.5 0 0 1 5.2 12.9 A19.8 19.8 0 0 1 2.1 4.2 A2 2 0 0 1 4.1 2 H7.1 A2 2 0 0 1 9.1 3.7 C9.2 4.7 9.5 5.6 9.8 6.5 A2 2 0 0 1 9.4 8.6 L8.1 9.9 A16 16 0 0 0 14.1 15.9 L15.4 14.6 A2 2 0 0 1 17.5 14.2 C18.4 14.5 19.3 14.8 20.3 14.9 A2 2 0 0 1 22 16.9 Z",
        ["navigation"] = "M3 11 L22 2 L13 21 L11 13 Z",
        ["text-size"] = "M3 7 V4 H13 V7 M8 4 V20 M6 20 H10 M14 12 V10.5 H21 V12 M17.5 10.5 V20 M16 20 H19",
        ["bell"] = "M18 8 A6 6 0 0 0 6 8 C6 15 3 17 3 17 H21 C21 17 18 15 18 8 Z M13.7 21 A2 2 0 0 1 10.3 21",
    };

    /// <summary>
    /// 선형 아이콘을 만든다. size는 화면 단위(dp), stroke는 24 기준 선 굵기.
    /// (2026-11-19) 예전에는 Shapes.Path에 24 기준 경로를 넣고 RenderTransform으로 줄였는데, 안드로이드에서
    /// 줄이기 "전" 크기로 잘린 뒤 가운데를 기준으로 줄어들어, 24보다 작은 아이콘(체크 16·안내 13·버튼 22)이
    /// 한쪽으로 치우치거나 가장자리 선이 잘렸다. 지금은 캔버스에 직접 그려 항상 정해진 칸 가운데에 온다.
    /// </summary>
    public static IconView Get(string name, double size, Color color, double stroke = 2) => new(Data[name], size, color, stroke);

    public static void Tint(View? icon, Color color)
    {
        if (icon is IconView v) v.Stroke = color;
    }

    public static IEnumerable<string> Names => Data.Keys;
    public static string Raw(string name) => Data[name];
}

/// <summary>
/// 아이콘 한 개. 24×24 기준 경로를 size×size 칸에 맞춰 캔버스에 직접 그린다(가운데 정렬, 잘림 없음).
/// 칸이 size보다 크게 배치되어도 가운데에 그린다.
/// </summary>
public sealed class IconView : GraphicsView, IDrawable
{
    readonly PathF path;
    readonly float size, stroke;
    Color strokeColor;

    public IconView(string data, double size, Color color, double stroke)
    {
        this.size = (float)size;
        // 경로 자체를 size 크기로 줄여 둔다(캔버스 Scale을 쓰지 않아 선 굵기가 기기마다 달라지지 않는다)
        path = PathBuilder.Build(data);
        path.Transform(Matrix3x2.CreateScale(this.size / 24f));
        this.stroke = (float)stroke;
        strokeColor = color;
        Drawable = this;
        WidthRequest = size;
        HeightRequest = size;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.Center;
        BackgroundColor = Colors.Transparent;
        InputTransparent = true;
    }

    /// <summary>선 색(탭 선택 등으로 바꿀 때)</summary>
    public Color Stroke
    {
        get => strokeColor;
        set { strokeColor = value; Invalidate(); }
    }

    public void Draw(ICanvas canvas, RectF r)
    {
        canvas.SaveState();
        canvas.Translate(r.Left + (r.Width - size) / 2f, r.Top + (r.Height - size) / 2f);
        canvas.StrokeColor = strokeColor;
        canvas.StrokeSize = stroke * size / 24f;     // 24 기준 굵기를 아이콘 크기에 맞춰(예전과 같은 굵기)
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(path);
        canvas.RestoreState();
    }
}
