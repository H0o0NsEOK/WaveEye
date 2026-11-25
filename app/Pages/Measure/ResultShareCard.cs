using System.Numerics;
using Microsoft.Maui.Graphics;
using WaveEye.Analysis;

namespace WaveEye.Pages;

/// <summary>
/// 결과지 공유(2026-11-24): 오늘의 측정 결과를 앱 디자인(파란 테마·카드 모양) 그대로 이미지 한 장(PNG, 가로 1080)으로 그린다.
///   - 화면을 캡처하지 않고 캔버스에 직접 그린다(화면 크기·글자 크기 설정과 관계없이 늘 같은 모양).
///   - 들어가는 내용: 측정 일시, 심박수·호흡수와 측정 안정도, 나의 평소와 비교, 오늘의 상태(상황·컨디션), 웰니스용 추정값 안내.
///     이메일·닉네임 같은 개인 정보는 넣지 않는다(다른 사람에게 보내는 이미지라서).
///   - 파일은 앱 임시 폴더(cache/share)에 만들고, 공유하거나 사진첩에 저장할 때 그 파일을 쓴다.
///   - 2026-11-25: 주 사용자층(나이 많은 분)이 사진첩에서 확대하지 않고 읽도록 결과·상태 글자를 크게 키웠다.
///     세로 길이는 고정하지 않고 들어갈 내용(평소 비교 줄 수, 상황 칩 줄 수)에 맞춰 정한다.
/// 좌표는 가로 360 "디자인 단위"로 적고 3배로 키워 그린다(앱 화면의 dp와 비슷한 감각으로 고칠 수 있게).
/// </summary>
public static class ResultShareCard
{
    public const int PixelWidth = 1080;
    const float S = 3f, W = 360f, Pad = 18f, Inner = W - Pad * 2;

    // 글자 크기(디자인 단위, 3배 = 실제 픽셀). 안내 문구는 작게, 결과·상태는 크게
    const float FontTitle = 23, FontDate = 15, FontMetricLabel = 16, FontValue = 52, FontUnit = 16,
                FontStability = 13.5f, FontBoxTitle = 18, FontBadge = 15, FontLine = 18, FontBasis = 14,
                FontChip = 17, FontFoot = 11.5f;

    /// <summary>이 기록으로 만들 결과지의 픽셀 크기(미리 보기 칸 크기를 맞출 때)</summary>
    public static (int Width, int Height) PixelSize(MeasurementRecord record)
        => (PixelWidth, (int)MathF.Ceiling(Plan(record).Height * S));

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
        var plan = Plan(record);
        using var ctx = new Microsoft.Maui.Graphics.Platform.PlatformBitmapExportContext(PixelWidth, (int)MathF.Ceiling(plan.Height * S), 1f);
        var canvas = ctx.Canvas;
        canvas.Scale(S, S);
        Draw(canvas, record, plan, LoadLogo());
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

    // ───────── 배치 계산(그리기 전에 세로 길이를 정한다) ─────────

    /// <summary>평소 비교 한 줄: "심박 72" · "평소 70" · "비슷해요"</summary>
    sealed record CompareLine(string Now, string? Usual, string? Word, Color WordColor);

    sealed record Layout(
        float CompareY, float CompareH, bool Compared, IReadOnlyList<CompareLine> Lines, string CompareBadge, Color BadgeFg, Color BadgeBg,
        float NoteY, float NoteH, IReadOnlyList<(string Text, float X, float Y, float W)> Chips, string? ConditionBadge,
        float FootY, float Height);

    const float CardsY = 132, CardsH = 166, Gap = 12, ChipH = 38, ChipGap = 8, ChipPadX = 14;

    static Layout Plan(MeasurementRecord r)
    {
        // ── 나의 평소와 비교
        RateContextResult? ctx = null;
        try { ctx = Widgets.Context(r); } catch (Exception ex) { AppLog.Info($"share context failed: {ex.Message}"); }
        var signals = ctx is null ? new List<(SignalContext S, string Name)>()
            : new (SignalContext S, string Name)[] { (ctx.Hr, "심박"), (ctx.Rr, "호흡") }.Where(s => s.S.Value is not null).ToList();
        bool compared = signals.Any(s => s.S.Compare != UsualCompare.NotEnough);

        var lines = new List<CompareLine>();
        foreach (var (s, name) in signals)
        {
            var (word, color) = s.Compare switch
            {
                UsualCompare.Similar => ("비슷해요", C.Teal),
                UsualCompare.Higher => ("높아요", C.Amber),
                UsualCompare.Lower => ("낮아요", C.RrBlue),
                _ => ((string?)null, C.Body),
            };
            lines.Add(new CompareLine($"{name} {s.Value}", s.Usual is { } u ? $"평소 {u}" : null, word, color));
        }
        string badge; Color fg, bg;
        if (signals.Any(s => s.S.Compare == UsualCompare.Higher)) { badge = "평소보다 높아요"; fg = C.Amber; bg = C.AmberBg; }
        else if (signals.Any(s => s.S.Compare == UsualCompare.Lower)) { badge = "평소보다 낮아요"; fg = C.RrBlue; bg = C.InfoBg; }
        else { badge = "평소와 비슷해요"; fg = C.Teal; bg = C.Mint; }

        float compareY = CardsY + CardsH + Gap;
        // 제목 줄(14~44) + "최근 7일 기준"(52~70) + 신호마다 30
        float compareH = compared ? 80 + lines.Count * 30 + 6 : 112;

        // ── 오늘의 상태: 상황 칩을 가로로 한 줄씩 늘어놓고, 넘치면 다음 줄
        float noteY = compareY + compareH + Gap, noteH = 0;
        var chips = new List<(string, float, float, float)>();
        string? condition = r.Condition is { } c and >= MeasurementNote.ConditionMin and <= MeasurementNote.ConditionMax
            ? $"컨디션 {MeasurementNote.ConditionLabel(c)}" : null;
        if (r.HasNote)
        {
            float cx = Pad + 14, cy = noteY + 54, right = Pad + Inner - 14;
            foreach (var code in MeasurementNote.Normalize(r.Tags))
            {
                string label = MeasurementNote.TagLabel(code);
                float w = TextWidth(label, FontChip) + ChipPadX * 2;
                if (cx + w > right && cx > Pad + 14) { cx = Pad + 14; cy += ChipH + ChipGap; }
                chips.Add((label, cx, cy, w));
                cx += w + ChipGap;
            }
            noteH = chips.Count > 0 ? (cy + ChipH - noteY) + 16 : 92;
        }

        float footY = (r.HasNote ? noteY + noteH : compareY + compareH) + 18;
        return new Layout(compareY, compareH, compared, lines, badge, fg, bg, noteY, noteH, chips, condition, footY, footY + 58);
    }

    /// <summary>글자 폭 어림값(한글 1글자 ≈ 글자 크기, 숫자·영문 0.6, 띄어쓰기 0.3). 칩·배지 칸 크기를 정할 때 쓴다</summary>
    static float TextWidth(string text, float size)
    {
        float w = 0;
        foreach (var ch in text)
            w += ch == ' ' ? 0.3f : ch >= 0xAC00 && ch <= 0xD7A3 ? 1.0f : ch is '·' ? 0.5f : 0.6f;
        return w * size;
    }

    // ───────── 그리기 ─────────

    static void Draw(ICanvas c, MeasurementRecord r, Layout p, Microsoft.Maui.Graphics.IImage? logo)
    {
        float H = p.Height;
        // 배경: 앱 히어로 카드와 같은 연한 파랑 → 흰색
        c.SetFillPaint(new LinearGradientPaint(new[]
            {
                new PaintGradientStop(0f, C.Mint),
                new PaintGradientStop(0.5f, C.Bg),
                new PaintGradientStop(1f, Colors.White),
            }, new Point(0, 0), new Point(0.35, 1)), new RectF(0, 0, W, H));
        c.FillRectangle(0, 0, W, H);

        // 머리: 로고 + WaveEye / 오른쪽 "오늘의 리듬 결과지"
        float y = 18;
        if (logo is not null)
        {
            const float plate = 32f, size = plate / 0.66f;   // 아이콘 파일의 둥근 판이 66%를 차지(Ui.LogoMark와 같은 계산)
            c.DrawImage(logo, Pad - (size - plate) / 2, y - (size - plate) / 2, size, size);
        }
        Text(c, "WaveEye", logo is null ? Pad : Pad + 42, y, 160, 32, 20, C.Ink, true, va: VerticalAlignment.Center);
        Text(c, "오늘의 리듬 결과지", W - Pad - 160, y, 160, 32, 13, C.Body, true, HorizontalAlignment.Right, VerticalAlignment.Center);

        // 날짜 + 제목
        y = 64;
        Text(c, $"{r.MeasuredAt:yyyy.MM.dd} ({Widgets.Weekday(r.MeasuredAt)[0]}) {Widgets.Ampm(r.MeasuredAt)} 측정", Pad, y, Inner, 22, FontDate, C.Teal, true);
        Text(c, "오늘의 나를 가볍게 확인했어요", Pad, y + 26, Inner, 34, FontTitle, C.Ink, true);

        // 심박수·호흡수 카드
        float cw = (Inner - 10) / 2;
        Metric(c, Pad, CardsY, cw, CardsH, true, r);
        Metric(c, Pad + cw + 10, CardsY, cw, CardsH, false, r);

        Compare(c, p);
        if (r.HasNote) Note(c, p);

        // 안내 + 출처(작게)
        Text(c, "카메라로 측정한 웰니스용 추정값이며, 의료 진단이나 치료 판단에 사용할 수 없어요.", Pad, p.FootY, Inner, 34, FontFoot, C.Body, false);
        Text(c, "WaveEye · 카메라로 만나는 나의 리듬", Pad, p.FootY + 36, Inner, 18, 12, C.Teal, true);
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
        Icon(c, heart ? "heart" : "wind", x + 12, y + 15, 20, color);
        Text(c, heart ? "심박수" : "호흡수", x + 38, y + 13, w - 46, 24, FontMetricLabel, C.Ink, true, va: VerticalAlignment.Center);

        double? value = heart ? r.HrBpm : r.RrPerMin;
        if (value is { } v)
        {
            string number = v.ToString("0");
            Text(c, number, x + 12, y + 44, w - 24, 60, FontValue, C.Ink, true);
            float nw = TextWidth(number, FontValue) + 6;   // 숫자 뒤에 단위
            Text(c, heart ? "BPM" : "회/분", x + 12 + nw, y + 76, 70, 22, FontUnit, C.Body, true);
        }
        else
        {
            Text(c, "판단 보류", x + 12, y + 56, w - 24, 34, 24, C.Amber, true);
        }

        var (valid, total) = Widgets.Counts(r, heart);
        float sy = y + 116;
        if (value.HasValue && total > 0)
        {
            var level = Widgets.Level(valid, total);
            var sc = level == Widgets.Stability.Low ? C.Amber : C.Teal;
            float dx = x + 12;
            c.StrokeSize = 1.4f;
            for (int i = 0; i < Math.Min(total, 6); i++)
            {
                c.StrokeColor = sc;
                if (i < valid) { c.FillColor = sc; c.FillCircle(dx + 4.5f, sy + 9, 4.5f); }
                c.DrawCircle(dx + 4.5f, sy + 9, 4.5f);
                dx += 12;
            }
            string word = level switch { Widgets.Stability.High => "높음", Widgets.Stability.Medium => "보통", _ => "낮음" };
            Text(c, $"안정도 {word}", dx + 4, sy, w - (dx - x) - 8, 18, FontStability, sc, true, va: VerticalAlignment.Center);
            Text(c, $"구간 {total}개 중 {valid}개 유효", x + 12, sy + 22, w - 24, 18, 12, C.Body, false);
        }
        else
        {
            var col = value.HasValue ? C.Teal : C.Amber;
            c.FillColor = col;
            c.FillCircle(x + 16, sy + 9, 4);
            Text(c, value.HasValue ? "측정 완료" : "신호 부족", x + 26, sy, w - 34, 18, FontStability, col, true, va: VerticalAlignment.Center);
        }
    }

    /// <summary>"나의 평소와 비교": 제목 + 오른쪽 배지, 아래에 "최근 7일 기준"과 신호마다 한 줄(지금 값 · 평소 값 · 비슷/높/낮)</summary>
    static void Compare(ICanvas c, Layout p)
    {
        float x = Pad, y = p.CompareY, w = Inner;
        Card(c, x, y, w, p.CompareH, 18, Colors.White, C.Line);
        Text(c, "나의 평소와 비교", x + 16, y + 14, 170, 30, FontBoxTitle, C.Ink, true, va: VerticalAlignment.Center);

        if (!p.Compared)
        {
            Text(c, $"최근 {RateContext.WindowDays}일 기록이 {RateContext.MinHistory}번 쌓이면 평소와 비교해 드려요",
                 x + 16, y + 54, w - 32, 48, 16, C.Ink, false);
            return;
        }

        Badge(c, p.CompareBadge, x + w - 14, y + 15, p.BadgeFg, p.BadgeBg);
        Text(c, $"최근 {RateContext.WindowDays}일 기준", x + 16, y + 52, w - 32, 20, FontBasis, C.Teal, true);

        float ly = y + 78;
        foreach (var line in p.Lines)
        {
            Text(c, line.Now, x + 16, ly, 100, 26, FontLine, C.Ink, true, va: VerticalAlignment.Center);
            if (line.Usual is { } u) Text(c, u, x + 112, ly, 110, 26, FontLine - 1, C.Body, true, va: VerticalAlignment.Center);
            if (line.Word is { } word) Text(c, word, x + w - 16 - 90, ly, 90, 26, FontLine - 1, line.WordColor, true, HorizontalAlignment.Right, VerticalAlignment.Center);
            ly += 30;
        }
    }

    /// <summary>"오늘의 상태": 제목 + 오른쪽 컨디션 배지, 아래에 고른 상황을 가로로 늘어놓은 칩(넘치면 다음 줄)</summary>
    static void Note(ICanvas c, Layout p)
    {
        float x = Pad, y = p.NoteY, w = Inner;
        Card(c, x, y, w, p.NoteH, 18, Colors.White, C.Line);
        Text(c, "오늘의 상태", x + 16, y + 14, 150, 30, FontBoxTitle, C.Ink, true, va: VerticalAlignment.Center);
        if (p.ConditionBadge is { } cond) Badge(c, cond, x + w - 14, y + 15, C.Teal, C.Mint);

        if (p.Chips.Count == 0)
        {
            Text(c, "고른 상황은 없어요", x + 16, y + 54, w - 32, 24, 16, C.Body, false);
            return;
        }
        foreach (var (text, cx, cy, cw) in p.Chips)
        {
            c.FillColor = C.Bg;
            c.FillRoundedRectangle(cx, cy, cw, ChipH, 12);
            c.StrokeColor = C.Line;
            c.StrokeSize = 1;
            c.DrawRoundedRectangle(cx, cy, cw, ChipH, 12);
            Text(c, text, cx, cy, cw, ChipH, FontChip, C.Ink, true, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
    }

    // ───────── 도우미 ─────────

    /// <summary>오른쪽 끝(right)에 맞춘 둥근 배지</summary>
    static void Badge(ICanvas c, string text, float right, float y, Color fg, Color bg)
    {
        float w = TextWidth(text, FontBadge) + 24, h = 28;
        c.FillColor = bg;
        c.FillRoundedRectangle(right - w, y, w, h, 14);
        Text(c, text, right - w, y, w, h, FontBadge, fg, true, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    static void Card(ICanvas c, float x, float y, float w, float h, float radius, Color fill, Color stroke)
    {
        c.FillColor = fill;
        c.FillRoundedRectangle(x, y, w, h, radius);
        c.StrokeColor = stroke;
        c.StrokeSize = 1;
        c.DrawRoundedRectangle(x, y, w, h, radius);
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
