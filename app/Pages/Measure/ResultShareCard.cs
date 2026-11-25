using System.Numerics;
using Microsoft.Maui.Graphics;

namespace WaveEye.Pages;

/// <summary>
/// 결과지 공유(2026-11-24): 오늘의 측정 결과를 앱 디자인(파란 테마·카드 모양) 그대로 이미지 한 장(PNG, 1080×1350, 4:5)으로 그린다.
///   - 화면을 캡처하지 않고 캔버스에 직접 그린다(화면 크기·글자 크기 설정과 관계없이 늘 같은 모양).
///   - 들어가는 내용: 측정 일시, 심박수·호흡수와 측정 안정도, 나의 평소와 비교, 웰니스용 추정값 안내.
///     이메일·닉네임 같은 개인 정보는 넣지 않는다(다른 사람에게 보내는 이미지라서).
///   - 파일은 앱 임시 폴더(cache/share)에 만들고, 공유하거나 사진첩에 저장할 때 그 파일을 쓴다.
/// 좌표는 360×450 "디자인 단위"로 적고 3배로 키워 그린다(앱 화면의 dp와 비슷한 감각으로 고칠 수 있게).
/// </summary>
public static class ResultShareCard
{
    public const int PixelWidth = 1080, PixelHeight = 1350;
    const float S = 3f, W = 360f, H = 450f, Pad = 20f;

    /// <summary>결과지 이미지를 만들고 파일 경로를 돌려준다.</summary>
    public static string Create(MeasurementRecord record)
    {
        var dir = Path.Combine(FileSystem.CacheDirectory, "share");
        Directory.CreateDirectory(dir);
        // 지난번에 만든 결과지는 지운다(임시 폴더가 쌓이지 않게)
        foreach (var old in Directory.GetFiles(dir, "WaveEye_*.png"))
            try { File.Delete(old); } catch { }
        var path = Path.Combine(dir, $"WaveEye_{record.MeasuredAt:yyyyMMdd_HHmm}.png");
#if ANDROID
        using var ctx = new Microsoft.Maui.Graphics.Platform.PlatformBitmapExportContext(PixelWidth, PixelHeight, 1f);
        var canvas = ctx.Canvas;
        canvas.Scale(S, S);
        Draw(canvas, record, LoadLogo());
        using (var stream = File.Create(path)) ctx.WriteToStream(stream);
        return path;
#else
        throw new PlatformNotSupportedException();
#endif
    }

    /// <summary>사진첩에 저장할 때 쓰는 파일 이름(날짜·시각)</summary>
    public static string FileName(MeasurementRecord record) => $"WaveEye_결과지_{record.MeasuredAt:yyyyMMdd_HHmm}.png";

#if ANDROID
    /// <summary>앱 로고(시작 화면과 같은 이미지). 못 읽으면 로고 없이 그린다.</summary>
    static Microsoft.Maui.Graphics.IImage? LoadLogo()
    {
        try
        {
            var context = global::Android.App.Application.Context;
            int id = context.Resources!.GetIdentifier("waveeye_logo", "drawable", context.PackageName);
            if (id == 0) return null;
            using var s = context.Resources.OpenRawResource(id);
            return Microsoft.Maui.Graphics.Platform.PlatformImage.FromStream(s);
        }
        catch (Exception ex)
        {
            AppLog.Info($"share logo not loaded: {ex.Message}");
            return null;
        }
    }
#endif

    // ───────── 그리기 ─────────

    static void Draw(ICanvas c, MeasurementRecord r, Microsoft.Maui.Graphics.IImage? logo)
    {
        // 배경: 앱 히어로 카드와 같은 연한 파랑 → 흰색
        c.SetFillPaint(new LinearGradientPaint(new[]
            {
                new PaintGradientStop(0f, C.Mint),
                new PaintGradientStop(0.55f, C.Bg),
                new PaintGradientStop(1f, Colors.White),
            }, new Point(0, 0), new Point(0.35, 1)), new RectF(0, 0, W, H));
        c.FillRectangle(0, 0, W, H);

        // 머리: 로고 + WaveEye / 오른쪽 "오늘의 리듬 결과지"
        float y = 18;
        if (logo is not null)
        {
            const float plate = 30f, size = plate / 0.66f;   // 아이콘 파일의 둥근 판이 66%를 차지(Ui.LogoMark와 같은 계산)
            c.DrawImage(logo, Pad - (size - plate) / 2, y - (size - plate) / 2, size, size);
        }
        Text(c, "WaveEye", logo is null ? Pad : Pad + 40, y, 160, 30, 19, C.Ink, true, va: VerticalAlignment.Center);
        Text(c, "오늘의 리듬 결과지", W - Pad - 160, y, 160, 30, 11, C.Body, false, HorizontalAlignment.Right, VerticalAlignment.Center);

        // 날짜 + 제목
        y = 64;
        Text(c, $"{r.MeasuredAt:yyyy.MM.dd} ({Widgets.Weekday(r.MeasuredAt)[0]}) {Widgets.Ampm(r.MeasuredAt)} 측정", Pad, y, W - Pad * 2, 18, 12, C.Teal, true);
        Text(c, "오늘의 나를 가볍게 확인했어요", Pad, y + 20, W - Pad * 2, 30, 20, C.Ink, true);

        // 심박수·호흡수 카드
        y = 122;
        float gap = 10, cw = (W - Pad * 2 - gap) / 2, ch = 138;
        Metric(c, Pad, y, cw, ch, true, r);
        Metric(c, Pad + cw + gap, y, cw, ch, false, r);

        // 나의 평소와 비교. 측정 메모(상황·컨디션)가 있으면 비교 칸을 조금 줄이고 그 아래에 "오늘의 상태" 칸을 넣는다(2026-11-25)
        if (r.HasNote)
        {
            Compare(c, Pad, 268, W - Pad * 2, 60, r);
            Note(c, Pad, 336, W - Pad * 2, 52, r);
        }
        else
        {
            Compare(c, Pad, 272, W - Pad * 2, 68, r);
            Wave(c, 352);
        }

        // 안내 + 출처
        y = 396;
        Text(c, "카메라로 측정한 웰니스용 추정값이며, 의료 진단이나 치료 판단에 사용할 수 없어요.", Pad, y, W - Pad * 2, 30, 10, C.Body, false);
        Text(c, "WaveEye · 카메라로 만나는 나의 리듬", Pad, y + 30, W - Pad * 2, 16, 10, C.Teal, true);
    }

    /// <summary>신호 장식(측정 화면의 파형 느낌, 실제 신호는 아님). 메모가 없을 때 빈자리를 채운다</summary>
    static void Wave(ICanvas c, float y)
    {
        var wave = new PathF();
        for (int i = 0; i <= 80; i++)
        {
            float x = Pad + i * (W - Pad * 2) / 80f;
            float amp = i % 9 == 0 ? 11f : 8.5f;
            float wy = y + 16 - amp * MathF.Sin(i * 0.6f);
            if (i == 0) wave.MoveTo(x, wy); else wave.LineTo(x, wy);
        }
        c.StrokeColor = C.HrLine;
        c.StrokeSize = 2.2f;
        c.StrokeLineCap = LineCap.Round;
        c.StrokeLineJoin = LineJoin.Round;
        c.DrawPath(wave);
    }

    /// <summary>"오늘의 상태": 왼쪽 위 제목, 오른쪽 위 컨디션 배지, 아래 줄에 고른 상황(저장된 측정 메모 그대로)</summary>
    static void Note(ICanvas c, float x, float y, float w, float h, MeasurementRecord r)
    {
        Card(c, x, y, w, h, 16, Colors.White, C.Line);
        Icon(c, "bookmark-check", x + 14, y + 10, 16, C.Teal);
        Text(c, "오늘의 상태", x + 36, y + 7, 120, 22, 12, C.Ink, true, va: VerticalAlignment.Center);

        if (r.Condition is { } cond and >= WaveEye.Analysis.MeasurementNote.ConditionMin and <= WaveEye.Analysis.MeasurementNote.ConditionMax)
        {
            string badge = $"컨디션 {WaveEye.Analysis.MeasurementNote.ConditionLabel(cond)}";
            float bw = badge.Length * 9.6f + 16;
            c.FillColor = C.Mint;
            c.FillRoundedRectangle(x + w - 12 - bw, y + 8, bw, 20, 10);
            Text(c, badge, x + w - 12 - bw, y + 8, bw, 20, 10, C.Teal, true, HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        var tags = WaveEye.Analysis.MeasurementNote.Normalize(r.Tags).Select(WaveEye.Analysis.MeasurementNote.TagLabel).ToList();
        Text(c, tags.Count > 0 ? "상황 · " + string.Join(" · ", tags) : "상황 · 고르지 않음",
             x + 14, y + 31, w - 28, 16, 10.5f, tags.Count > 0 ? C.Ink : C.Body, false);
    }

    static void Metric(ICanvas c, float x, float y, float w, float h, bool heart, MeasurementRecord r)
    {
        Card(c, x, y, w, h, 18, Colors.White, C.Line);
        var color = heart ? C.Teal : C.RrBlue;
        Icon(c, heart ? "heart" : "wind", x + 12, y + 14, 18, color);
        Text(c, heart ? "심박수 · HR" : "호흡수 · RR", x + 36, y + 12, w - 44, 22, 12, C.Ink, true, va: VerticalAlignment.Center);

        double? value = heart ? r.HrBpm : r.RrPerMin;
        if (value is { } v)
        {
            string number = v.ToString("0");
            Text(c, number, x + 12, y + 42, w - 24, 46, 40, C.Ink, true);
            float nw = number.Length * 23f;   // 숫자 폭(대략) 뒤에 단위
            Text(c, heart ? "BPM" : "회/분", x + 14 + nw, y + 66, 60, 18, 11, C.Body, false);
        }
        else
        {
            Text(c, "판단 보류", x + 12, y + 52, w - 24, 30, 20, C.Amber, true);
        }

        var (valid, total) = Widgets.Counts(r, heart);
        float sy = y + 98;
        if (value.HasValue && total > 0)
        {
            var level = Widgets.Level(valid, total);
            var sc = level == Widgets.Stability.Low ? C.Amber : C.Teal;
            float dx = x + 12;
            c.StrokeSize = 1.2f;
            for (int i = 0; i < Math.Min(total, 6); i++)
            {
                c.StrokeColor = sc;
                if (i < valid) { c.FillColor = sc; c.FillCircle(dx + 3.5f, sy + 7, 3.5f); }
                c.DrawCircle(dx + 3.5f, sy + 7, 3.5f);
                dx += 10;
            }
            string word = level switch { Widgets.Stability.High => "높음", Widgets.Stability.Medium => "보통", _ => "낮음" };
            Text(c, $"{Widgets.StabilityTitle} {word}", dx + 3, sy, w - (dx - x) - 8, 14, 10, sc, true, va: VerticalAlignment.Center);
            Text(c, $"구간 {total}개 중 {valid}개 유효", x + 12, sy + 17, w - 24, 14, 10, C.Body, false);
        }
        else if (value.HasValue)
        {
            Dot(c, x + 12, sy + 7, C.Teal);
            Text(c, "측정 완료", x + 20, sy, w - 30, 14, 10, C.Teal, true, va: VerticalAlignment.Center);
        }
        else
        {
            Dot(c, x + 12, sy + 7, C.Amber);
            Text(c, "신호 부족", x + 20, sy, w - 30, 14, 10, C.Amber, true, va: VerticalAlignment.Center);
        }
    }

    /// <summary>"나의 평소와 비교" 한 줄 요약(결과 화면 카드의 줄인 판)</summary>
    static void Compare(ICanvas c, float x, float y, float w, float h, MeasurementRecord r)
    {
        Card(c, x, y, w, h, 16, Colors.White, C.Line);
        Icon(c, "trend", x + 14, y + 13, 16, C.Teal);
        Text(c, "나의 평소와 비교", x + 36, y + 10, 160, 22, 12, C.Ink, true, va: VerticalAlignment.Center);

        WaveEye.Analysis.RateContextResult? ctx = null;
        try { ctx = Widgets.Context(r); } catch (Exception ex) { AppLog.Info($"share context failed: {ex.Message}"); }

        var signals = ctx is null ? new List<WaveEye.Analysis.SignalContext>()
            : new[] { ctx.Hr, ctx.Rr }.Where(s => s.Value is not null).ToList();
        bool compared = signals.Any(s => s.Compare != WaveEye.Analysis.UsualCompare.NotEnough);
        if (!compared)
        {
            Text(c, $"최근 {WaveEye.Analysis.RateContext.WindowDays}일 기록이 {WaveEye.Analysis.RateContext.MinHistory}번 쌓이면 평소와 비교해 드려요",
                 x + 14, y + 38, w - 28, 18, 10, C.Body, false);
            return;
        }

        // 배지: 높은 값이 있으면 주황, 낮은 값이 있으면 파랑, 모두 비슷하면 기본
        string badge; Color fg, bg;
        if (signals.Any(s => s.Compare == WaveEye.Analysis.UsualCompare.Higher)) { badge = "평소보다 높은 값이 있어요"; fg = C.Amber; bg = C.AmberBg; }
        else if (signals.Any(s => s.Compare == WaveEye.Analysis.UsualCompare.Lower)) { badge = "평소보다 낮은 값이 있어요"; fg = C.RrBlue; bg = C.InfoBg; }
        else { badge = "평소와 비슷해요"; fg = C.Teal; bg = C.Mint; }
        float bw = badge.Length * 9.6f + 16;
        c.FillColor = bg;
        c.FillRoundedRectangle(x + w - 12 - bw, y + 11, bw, 20, 10);
        Text(c, badge, x + w - 12 - bw, y + 11, bw, 20, 10, fg, true, HorizontalAlignment.Center, VerticalAlignment.Center);

        var parts = signals.Select(s => s.Usual is { } u
            ? $"{(s == ctx!.Hr ? "심박" : "호흡")} {s.Value} (평소 {u})"
            : $"{(s == ctx!.Hr ? "심박" : "호흡")} {s.Value}");
        Text(c, $"최근 {WaveEye.Analysis.RateContext.WindowDays}일 기준 · " + string.Join(" · ", parts), x + 14, y + 40, w - 28, 18, 10, C.Body, false);
    }

    // ───────── 도우미 ─────────

    static void Card(ICanvas c, float x, float y, float w, float h, float radius, Color fill, Color stroke)
    {
        c.FillColor = fill;
        c.FillRoundedRectangle(x, y, w, h, radius);
        c.StrokeColor = stroke;
        c.StrokeSize = 1;
        c.DrawRoundedRectangle(x, y, w, h, radius);
    }

    static void Dot(ICanvas c, float x, float cy, Color color)
    {
        c.FillColor = color;
        c.FillCircle(x + 3, cy, 3);
    }

    static void Icon(ICanvas c, string name, float x, float y, float size, Color color)
    {
        var path = PathBuilder.Build(Icons.Raw(name));
        path.Transform(Matrix3x2.CreateScale(size / 24f) * Matrix3x2.CreateTranslation(x, y));
        c.StrokeColor = color;
        c.StrokeSize = 2f * size / 24f;
        c.StrokeLineCap = LineCap.Round;
        c.StrokeLineJoin = LineJoin.Round;
        c.DrawPath(path);
    }

    static void Text(ICanvas c, string text, float x, float y, float w, float h, float size, Color color, bool bold,
                     HorizontalAlignment ha = HorizontalAlignment.Left, VerticalAlignment va = VerticalAlignment.Top)
    {
        c.Font = bold ? Microsoft.Maui.Graphics.Font.DefaultBold : Microsoft.Maui.Graphics.Font.Default;
        c.FontSize = size;
        c.FontColor = color;
        c.DrawString(text, x, y, w, h, ha, va, TextFlow.OverflowBounds);
    }
}
