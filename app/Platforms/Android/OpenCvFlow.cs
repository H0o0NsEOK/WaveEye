using Android.Runtime;

namespace WaveEye.Platforms.Android;

/// <summary>
/// [시험 proto/opencv-spike] OpenCV의 Farneback 움직임 계산을 C#에서 "직접 호출"한다(바인딩 없이 JNI).
///
/// 왜 이렇게 하나:
///   OpenCV 안드로이드판은 자바로 되어 있다. 보통은 자바 기능 수천 개를 C#용으로 변환(바인딩)하는데,
///   호흡 계산에 필요한 것은 4가지뿐이라(그림 상자 Mat 만들기, 숫자 넣기/꺼내기, Farneback, 라이브러리 불러오기)
///   이름으로 직접 부른다. 서버 엔진(ai/engine/analyze.py의 _chest_signal)과 같은 함수·같은 설정값을 쓴다.
///
/// 서버 엔진의 호출 (Python):
///   flow = cv2.calcOpticalFlowFarneback(prev, curr, None, 0.5, 3, 15, 3, 5, 1.2, 0)
///   sig.append(np.median(flow[..., 1]))        # 세로(y) 움직임의 중앙값
/// </summary>
public static class OpenCvFlow
{
    // OpenCV 형식 번호: CV_8UC1 = 흑백 8비트 1채널
    const int CV_8UC1 = 0;

    // 서버 엔진과 같은 Farneback 설정값
    const double PyrScale = 0.5;
    const int Levels = 3, WinSize = 15, Iterations = 3, PolyN = 5;
    const double PolySigma = 1.2;
    const int Flags = 0;

    static readonly object Gate = new();
    static bool loaded;
    static IntPtr matClass, videoClass;
    static IntPtr matCtorSize, matCtorEmpty, matPutBytes, matGetFloats, matRelease, farneback;

    /// <summary>OpenCV 네이티브 라이브러리(libopencv_java4.so)를 불러오고, 부를 함수들을 찾아 둔다(처음 한 번).</summary>
    public static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (loaded) return;
            LoadNativeLibrary();
            matClass = JNIEnv.NewGlobalRef(JNIEnv.FindClass("org/opencv/core/Mat"));
            videoClass = JNIEnv.NewGlobalRef(JNIEnv.FindClass("org/opencv/video/Video"));
            matCtorSize = JNIEnv.GetMethodID(matClass, "<init>", "(III)V");       // new Mat(rows, cols, type)
            matCtorEmpty = JNIEnv.GetMethodID(matClass, "<init>", "()V");         // new Mat()
            matPutBytes = JNIEnv.GetMethodID(matClass, "put", "(II[B)I");         // mat.put(row, col, byte[])
            matGetFloats = JNIEnv.GetMethodID(matClass, "get", "(II[F)I");        // mat.get(row, col, float[])
            matRelease = JNIEnv.GetMethodID(matClass, "release", "()V");
            farneback = JNIEnv.GetStaticMethodID(videoClass, "calcOpticalFlowFarneback",
                "(Lorg/opencv/core/Mat;Lorg/opencv/core/Mat;Lorg/opencv/core/Mat;DIIIIDI)V");
            loaded = true;
        }
    }

    /// <summary>
    /// libopencv_java4.so 불러오기.
    /// C# 작업 스레드에서 System.loadLibrary를 바로 부르면, 안드로이드가 "누가 불렀는지"(호출한 자바 클래스)를 몰라
    /// 앱 라이브러리 폴더를 뒤지지 않고 "not found"가 난다(2026-11-13 폰에서 확인).
    /// 그래서 ① OpenCV에 들어 있는 자바 도우미 OpenCVLoader.initLocal()을 부른다(앱 안의 자바 코드라 앱 폴더에서 찾음).
    /// ② 그게 안 되면 앱 라이브러리 폴더의 전체 경로로 직접 불러온다(OpenCV가 쓰는 libc++_shared를 먼저).
    /// </summary>
    static void LoadNativeLibrary()
    {
        try
        {
            var loader = JNIEnv.FindClass("org/opencv/android/OpenCVLoader");
            var initLocal = JNIEnv.GetStaticMethodID(loader, "initLocal", "()Z");
            if (JNIEnv.CallStaticBooleanMethod(loader, initLocal)) return;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("WaveEye/opencv", $"OpenCVLoader.initLocal 실패 → 경로로 직접 불러옴: {ex.Message}");
        }
        string dir = global::Android.App.Application.Context.ApplicationInfo!.NativeLibraryDir!;
        Java.Lang.JavaSystem.Load(Path.Combine(dir, "libc++_shared.so"));
        Java.Lang.JavaSystem.Load(Path.Combine(dir, "libopencv_java4.so"));
    }

    /// <summary>
    /// 두 흑백 프레임(같은 크기, 행 순서로 펼친 byte 배열) 사이의 Farneback 움직임을 계산하고,
    /// 세로 움직임의 중앙값을 돌려준다(서버 엔진 _chest_signal과 같은 값). flowY를 주면 세로 움직임 전체도 채운다.
    /// </summary>
    public static float MedianVerticalFlow(byte[] prev, byte[] curr, int width, int height, float[]? flowY = null)
    {
        EnsureLoaded();
        int n = width * height;
        if (prev.Length != n || curr.Length != n) throw new ArgumentException("프레임 크기가 맞지 않습니다.");

        IntPtr prevMat = IntPtr.Zero, currMat = IntPtr.Zero, flowMat = IntPtr.Zero, prevArr = IntPtr.Zero, currArr = IntPtr.Zero, outArr = IntPtr.Zero;
        try
        {
            prevMat = JNIEnv.NewObject(matClass, matCtorSize, new JValue(height), new JValue(width), new JValue(CV_8UC1));
            currMat = JNIEnv.NewObject(matClass, matCtorSize, new JValue(height), new JValue(width), new JValue(CV_8UC1));
            flowMat = JNIEnv.NewObject(matClass, matCtorEmpty);

            prevArr = JNIEnv.NewArray(prev);
            currArr = JNIEnv.NewArray(curr);
            JNIEnv.CallIntMethod(prevMat, matPutBytes, new JValue(0), new JValue(0), new JValue(prevArr));
            JNIEnv.CallIntMethod(currMat, matPutBytes, new JValue(0), new JValue(0), new JValue(currArr));

            JNIEnv.CallStaticVoidMethod(videoClass, farneback,
                new JValue(prevMat), new JValue(currMat), new JValue(flowMat),
                new JValue(PyrScale), new JValue(Levels), new JValue(WinSize), new JValue(Iterations),
                new JValue(PolyN), new JValue(PolySigma), new JValue(Flags));

            // 결과: 점마다 (가로, 세로) 움직임 2개 → float 2n개
            var flow = new float[2 * n];
            outArr = JNIEnv.NewArray(flow);
            JNIEnv.CallIntMethod(flowMat, matGetFloats, new JValue(0), new JValue(0), new JValue(outArr));
            JNIEnv.CopyArray(outArr, flow);

            var ys = flowY is { Length: var len } && len == n ? flowY : new float[n];
            for (int i = 0; i < n; i++) ys[i] = flow[2 * i + 1];
            return Median(ys);
        }
        finally
        {
            foreach (var mat in new[] { prevMat, currMat, flowMat })
            {
                if (mat != IntPtr.Zero)
                {
                    JNIEnv.CallVoidMethod(mat, matRelease);
                    JNIEnv.DeleteLocalRef(mat);
                }
            }
            foreach (var arr in new[] { prevArr, currArr, outArr })
                if (arr != IntPtr.Zero) JNIEnv.DeleteLocalRef(arr);
        }
    }

    /// <summary>np.median(float32 배열)과 같게: 정렬 후 가운데, 짝수 개면 가운데 두 값의 평균(float 계산)</summary>
    static float Median(float[] values)
    {
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        int n = sorted.Length;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2f;
    }
}
