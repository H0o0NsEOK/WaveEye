namespace WaveEye.Services.OnDevice;

// [시험판 proto/on-device 전용] 화면 좌표 ↔ 카메라 프레임 좌표 변환과 가슴 상자 흑백 축소.
// 안드로이드 부품을 쓰지 않는 순수 계산이라 휴대폰 밖에서도 시험할 수 있다(OpenCV 결과와 비교).

/// <summary>
/// 화면 좌표 ↔ 프레임 좌표 변환. 프레임마다 한 번 만든다(화면 크기·회전이 바뀌어도 따라감).
///   화면(px) → 바로 세운 프레임: 미리보기는 화면을 꽉 채우도록 확대·잘라내기(FillCenter) → 배율 s로 나누고 잘린 만큼 빼기.
///                                 전면 카메라 미리보기는 거울처럼 좌우가 뒤집혀 보이므로 x를 뒤집는다.
///   바로 세운 프레임 → 원래 프레임: 원래 프레임을 시계 방향으로 RotationDegrees만큼 돌리면 바로 선다 → 그 반대로 되돌린다.
/// </summary>
public sealed class FrameMapping
{
    public readonly int W, H, Rot, Wu, Hu;
    readonly double s, ox, oy;
    readonly bool mirror;

    public FrameMapping(int w, int h, int rot, double viewW, double viewH, bool mirror)
    {
        W = w; H = h; Rot = ((rot % 360) + 360) % 360; this.mirror = mirror;
        Wu = Rot % 180 == 0 ? w : h;
        Hu = Rot % 180 == 0 ? h : w;
        s = Math.Max(viewW / Wu, viewH / Hu);
        ox = (viewW - Wu * s) / 2;
        oy = (viewH - Hu * s) / 2;
    }

    public double Scale => s;

    /// <summary>화면 px → 바로 세운 프레임(좌우 반전 풀린, 녹화 영상과 같은 방향)</summary>
    public (double X, double Y) ViewToUpright(double xv, double yv)
    {
        double xu = (xv - ox) / s, yu = (yv - oy) / s;
        return (mirror ? Wu - xu : xu, yu);
    }

    /// <summary>바로 세운 프레임 점(연속 좌표) → 원래 프레임 점</summary>
    public (double X, double Y) UprightToRaw(double xu, double yu) => Rot switch
    {
        90 => (yu, H - xu),
        180 => (W - xu, H - yu),
        270 => (W - yu, xu),
        _ => (xu, yu),
    };

    /// <summary>바로 세운 프레임 픽셀(정수) → 원래 프레임 픽셀(정수)</summary>
    public (int X, int Y) UprightPixelToRaw(int xu, int yu) => Rot switch
    {
        90 => (yu, H - 1 - xu),
        180 => (W - 1 - xu, H - 1 - yu),
        270 => (W - 1 - yu, xu),
        _ => (xu, yu),
    };
}

/// <summary>
/// 바로 세운 프레임의 상자 (bx, by, bw, bh)를 흑백 96×48로 줄인다. 프레임은 RGBA(원래 센서 방향).
/// 엔진과 같은 순서: 흑백(cv2.COLOR_BGR2GRAY 계수) → 양선형 축소(cv2.resize INTER_LINEAR 좌표 규칙).
/// 결과는 위→아래 줄 순서, 줄마다 왼→오른쪽(바로 세운 화면 기준, 좌우 반전 없음).
/// </summary>
public sealed class ChestResizer
{
    const int Shift = 11, One = 1 << Shift;   // 소수 가중치를 정수로(1/2048 단위, OpenCV와 같은 정밀도)
    readonly int[] gx0 = new int[ChestImage.Width], gx1 = new int[ChestImage.Width], gfx = new int[ChestImage.Width];
    readonly int[] gy0 = new int[ChestImage.Height], gy1 = new int[ChestImage.Height], gfy = new int[ChestImage.Height];

    public byte[] Resize(byte[] frame, int rowStride, int ps, FrameMapping map, int bx, int by, int bw, int bh)
    {
        for (int i = 0; i < ChestImage.Width; i++) Axis(i, bw, ChestImage.Width, gx0, gx1, gfx);
        for (int j = 0; j < ChestImage.Height; j++) Axis(j, bh, ChestImage.Height, gy0, gy1, gfy);

        var outp = new byte[ChestImage.Size];
        for (int j = 0; j < ChestImage.Height; j++)
        {
            int ya = by + gy0[j], yb = by + gy1[j], fy = gfy[j];
            for (int i = 0; i < ChestImage.Width; i++)
            {
                int xa = bx + gx0[i], xb = bx + gx1[i], fx = gfx[i];
                long top = (long)Gray(frame, rowStride, ps, map, xa, ya) * (One - fx) + (long)Gray(frame, rowStride, ps, map, xb, ya) * fx;
                long bot = (long)Gray(frame, rowStride, ps, map, xa, yb) * (One - fx) + (long)Gray(frame, rowStride, ps, map, xb, yb) * fx;
                long v = (top * (One - fy) + bot * fy + (1L << (2 * Shift - 1))) >> (2 * Shift);
                outp[j * ChestImage.Width + i] = (byte)Math.Clamp(v, 0, 255);
            }
        }
        return outp;
    }

    // cv2.resize(INTER_LINEAR) 좌표: src = (dst + 0.5) × (원래 길이 / 줄인 길이) − 0.5, 가장자리는 잘라 붙임
    static void Axis(int dst, int srcLen, int dstLen, int[] i0, int[] i1, int[] f)
    {
        double src = (dst + 0.5) * srcLen / dstLen - 0.5;
        if (src < 0) src = 0;
        int a = Math.Min((int)Math.Floor(src), srcLen - 1);
        i0[dst] = a;
        i1[dst] = Math.Min(a + 1, srcLen - 1);
        f[dst] = (int)Math.Round((src - a) * One);
    }

    /// <summary>바로 세운 프레임 픽셀의 흑백 값. OpenCV COLOR_BGR2GRAY와 같은 정수 계산(0.299R + 0.587G + 0.114B).</summary>
    static int Gray(byte[] frame, int rowStride, int ps, FrameMapping map, int xu, int yu)
    {
        xu = Math.Clamp(xu, 0, map.Wu - 1);
        yu = Math.Clamp(yu, 0, map.Hu - 1);
        var (xr, yr) = map.UprightPixelToRaw(xu, yu);
        int o = yr * rowStride + xr * ps;
        return (frame[o] * 4899 + frame[o + 1] * 9617 + frame[o + 2] * 1868 + 8192) >> 14;
    }
}
