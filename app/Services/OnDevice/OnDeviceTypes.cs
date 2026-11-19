namespace WaveEye.Services.OnDevice;

// 휴대폰 분석 카메라(Platforms/Android/FrameAnalysisCamera.cs)가 프레임마다 만드는 값과 화면 배치.
// 시험판(proto/on-device, 가을 작성)의 OnDeviceTrace.cs에서 실제 측정에 필요한 부분만 옮겼다.

/// <summary>프레임 1장에서 얻은 값: 얼굴 맞춤 원 안의 평균 색.</summary>
/// <param name="TimestampNs">카메라 센서 시각(ns). 프레임 간격 계산에 쓴다(화면 갱신 시각보다 정확).</param>
/// <param name="R">원 안 평균 빨강(0~255)</param>
/// <param name="G">원 안 평균 초록(0~255). rPPG에서 맥박 신호가 가장 잘 보이는 색</param>
/// <param name="B">원 안 평균 파랑(0~255)</param>
/// <param name="Pixels">평균에 쓴 픽셀 수(2픽셀 간격으로 샘플링)</param>
/// <param name="ProcessMs">이 프레임의 색 계산에 걸린 시간(ms)</param>
public readonly record struct RgbSample(long TimestampNs, double R, double G, double B, int Pixels, double ProcessMs)
{
    /// <summary>분석 라이브러리 입력 형식으로</summary>
    public WaveEye.Analysis.Rgb ToRgb() => new((float)R, (float)G, (float)B);
}

/// <summary>카메라 프레임 정보(개발 확인용).</summary>
/// <param name="FaceCenterUpright">얼굴 원 중심(바로 세운 프레임 기준 x, y 픽셀)</param>
/// <param name="ChestBoxUpright">가슴 상자(바로 세운 프레임 기준 x, y, 너비, 높이 픽셀). 화면 밖이면 null</param>
/// <param name="Mirrored">미리보기가 좌우 반전(거울)으로 보이는지(전면 카메라)</param>
public sealed record FrameInfo(int Width, int Height, int RotationDegrees, int RoiRadiusPx, int TargetFps,
    int[]? FaceCenterUpright = null, int[]? ChestBoxUpright = null, bool Mirrored = false);

/// <summary>
/// 화면의 얼굴 원·가슴 상자 배치(화면 단위 dp). 화면 그리기와 카메라 계산이 같은 값을 쓴다.
/// 가슴 상자는 서버 엔진(ai/engine/analyze.py _chest_box)과 같은 규칙: 얼굴 상자(원을 감싸는 정사각형) 기준
///   위 = 턱 끝(얼굴 상자 아래), 아래 = 얼굴 위에서 얼굴 높이 × 2.2, 좌우 = 얼굴 폭 양쪽으로 0.2배씩 넓힘(전체 1.4배)
/// 단, 휴대폰 화면에서는 위쪽을 ChestTopInset(dp)만큼 아래로 내린다(2026-11-19 화면 확인: 턱 끝에 바로 붙이면
/// 목·턱이 상자에 들어와 어깨·가슴을 맞추기 헷갈림). 아래 끝·좌우 폭은 엔진 규칙 그대로다.
/// 화면 점선과 카메라 계산(가슴 상자 흑백 96×48)이 같은 상자를 쓰므로 두 곳이 함께 바뀐다.
/// </summary>
public sealed record RoiLayout(double FaceRadius = 80, double TopPad = 56, double BottomPad = 24, double ChestTopInset = 24)
{
    public const double ChestBottomFaceHeights = 2.2;   // 엔진: y + h * 2.2
    public const double ChestSideMargin = 0.2;          // 엔진: margin = w * 0.2

    /// <summary>카메라 화면(무대) 높이: 위 여백 + 얼굴(2r) + 가슴(1.2 × 2r) + 아래 여백</summary>
    public double StageHeight => TopPad + FaceRadius * 2 * ChestBottomFaceHeights + BottomPad;

    public Point FaceCenter(double stageWidth) => new(stageWidth / 2, TopPad + FaceRadius);

    public Rect ChestBox(double stageWidth)
    {
        double side = FaceRadius * 2, x = stageWidth / 2 - FaceRadius, y = TopPad, margin = side * ChestSideMargin;
        double top = y + side + ChestTopInset;                    // 턱 끝에서 ChestTopInset만큼 아래
        double bottom = y + side * ChestBottomFaceHeights;        // 아래 끝은 그대로
        return new Rect(x - margin, top, side + margin * 2, bottom - top);
    }
}

/// <summary>가슴 상자 흑백 이미지 크기(엔진: cv2.resize(g, (96, 48)) → 가로 96, 세로 48).</summary>
public static class ChestImage
{
    public const int Width = 96, Height = 48, Size = Width * Height;
}
