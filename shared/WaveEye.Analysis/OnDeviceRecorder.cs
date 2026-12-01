using System.Threading.Channels;

namespace WaveEye.Analysis;

/// <summary>
/// 휴대폰 측정(30초·1분·3분·5분) 동안 모은 것. 분석(<see cref="DeviceReport.Build"/>)의 입력.
/// </summary>
/// <param name="StartedAt">측정 시작 시각(기기 시계)</param>
/// <param name="TimestampsNs">프레임마다 카메라 센서 시각(ns)</param>
/// <param name="Rgb">프레임마다 얼굴 원 안 평균 색</param>
/// <param name="ChestMotion">프레임 k → k+1 사이 가슴 세로 움직임(길이 = 프레임 수 - 1). 계산하지 못한 쌍은 0</param>
/// <param name="ChestPresent">프레임마다 가슴 움직임을 쓸 수 있었는지(가슴 상자가 화면 안이고 계산도 성공)</param>
/// <param name="TargetFps">카메라에 요청한 초당 장 수(60, 지원하지 않는 기기는 30)</param>
public sealed record OnDeviceCaptureData(
    DateTime StartedAt, long[] TimestampsNs, Rgb[] Rgb, double[] ChestMotion, bool[] ChestPresent, int TargetFps)
{
    public int FrameCount => Rgb.Length;

    /// <summary>첫 프레임 = 0초 기준 시각(초)</summary>
    public double[] TimesSec()
    {
        var t = new double[TimestampsNs.Length];
        for (int i = 0; i < t.Length; i++) t[i] = (TimestampsNs[i] - TimestampsNs[0]) / 1e9;
        return t;
    }
}

/// <summary>
/// 측정 기록기(길이는 만들 때 정함, 기본 30초. 1·3·5분은 2026-12-01 멘토링). 카메라가 프레임을 줄 때마다 <see cref="Add"/>를 부르면
///   - 얼굴 원 평균 색과 시각을 모으고
///   - 가슴 상자 흑백 이미지(96×48)는 "바로 앞 프레임과의 움직임"만 계산해 숫자 하나로 남긴다.
///
/// 왜 녹화하면서 계산하나:
///   가슴 움직임(OpenCV Farneback)은 프레임 쌍마다 따로 계산할 수 있다. 촬영이 끝난 뒤 1,800쌍을 한꺼번에 계산하면
///   결과가 그만큼 늦게 나오고, 이미지 1,800장(약 8MB)을 30초 내내 들고 있어야 한다.
///   녹화 중에 별도 작업 스레드가 한 쌍씩 계산하면(쌍당 약 0.4ms) 촬영이 끝나는 순간 거의 다 끝나 있고,
///   메모리에는 바로 앞 이미지 1장만 남는다.
///   카메라 스레드에서 직접 계산하지 않는 이유: 카메라 쪽이 조금이라도 밀리면 프레임이 빠진다(끊김).
///
/// 스레드: Add는 카메라 분석 스레드, 계산은 내부 작업 스레드 1개, 나머지는 화면 스레드에서 불러도 된다.
/// </summary>
public sealed class OnDeviceRecorder
{
    /// <summary>두 흑백 이미지 사이의 세로 움직임 중앙값을 내는 함수(안드로이드는 OpenCV Farneback). 실패하면 예외</summary>
    private readonly Func<byte[], byte[], double> _flow;
    private readonly int _durationSeconds;
    private readonly object _gate = new();

    private Session? _session;

    public OnDeviceRecorder(Func<byte[], byte[], double> flow, int durationSeconds = 30)
    {
        _flow = flow;
        _durationSeconds = durationSeconds;
    }

    /// <summary>30초가 다 차서 스스로 멈췄을 때(카메라 스레드에서) 한 번 알린다.</summary>
    public event Action? Completed;

    public bool IsRecording { get { lock (_gate) return _session is { Recording: true }; } }

    /// <summary>모은 프레임 수(화면 표시용)</summary>
    public int FrameCount { get { lock (_gate) return _session?.Times.Count ?? 0; } }

    /// <summary>첫 프레임부터 지난 시간(초, 카메라 센서 시각 기준 → 화면이 잠깐 멈춰도 정확)</summary>
    public double ElapsedSeconds
    {
        get
        {
            lock (_gate)
            {
                var t = _session?.Times;
                return t is null || t.Count < 2 ? 0 : (t[^1] - t[0]) / 1e9;
            }
        }
    }

    /// <summary>새 측정 시작. 이전 기록은 버린다.</summary>
    public void Start(int targetFps)
    {
        Session? old;
        lock (_gate)
        {
            old = _session;
            _session = new Session(targetFps, DateTime.Now, _flow, _durationSeconds);
        }
        old?.Abandon();
    }

    /// <summary>측정 취소(화면을 나감 등). 계산 중이던 것도 버린다.</summary>
    public void Cancel()
    {
        Session? old;
        lock (_gate) { old = _session; _session = null; }
        old?.Abandon();
    }

    /// <summary>
    /// 카메라 프레임 1장. chestGray는 가슴 상자 흑백 96×48(위→아래 줄 순서), 상자가 화면 밖이면 null.
    /// 30초가 지나면 스스로 멈추고 <see cref="Completed"/>를 알린다.
    /// </summary>
    public void Add(long timestampNs, Rgb rgb, byte[]? chestGray)
    {
        Session? s;
        lock (_gate) s = _session;
        if (s is not null && s.Add(timestampNs, rgb, chestGray)) Completed?.Invoke();
    }

    /// <summary>
    /// 측정 중 실시간 표시용: 지금까지 모은 것 중 최근 seconds초 치를 복사해 돌려준다(기록은 계속된다).
    /// 녹화 중이 아니거나 프레임이 2장 미만이면 null. 화면 스레드가 아닌 곳에서 불러도 된다.
    /// 가슴 움직임은 작업 스레드가 쌍마다 계산 중이라 맨 끝 몇 쌍은 아직 0일 수 있다(쌍당 약 0.4ms라 보통 0~2쌍, 영향 없음).
    /// </summary>
    public OnDeviceCaptureData? SnapshotRecent(double seconds)
    {
        Session? s;
        lock (_gate) s = _session;
        return s?.SnapshotRecent(seconds);
    }

    /// <summary>
    /// 기록을 끝내고(아직 30초가 안 됐어도) 남은 가슴 움직임 계산을 기다린 뒤 모은 것을 돌려준다.
    /// 시작하지 않았거나 취소했으면 null.
    /// </summary>
    public async Task<OnDeviceCaptureData?> FinishAsync()
    {
        Session? s;
        lock (_gate) s = _session;
        return s is null ? null : await s.FinishAsync().ConfigureAwait(false);
    }

    /// <summary>측정 1회분. 취소된 측정의 늦은 계산 결과가 새 측정에 섞이지 않도록 측정마다 따로 만든다.</summary>
    private sealed class Session
    {
        private readonly object _lock = new();
        private readonly int _targetFps;
        private readonly DateTime _startedAt;
        private readonly long _limitNs;
        private readonly Func<byte[], byte[], double> _flow;
        private readonly Channel<(int Pair, byte[] Prev, byte[] Curr)> _queue =
            Channel.CreateUnbounded<(int, byte[], byte[])>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        private readonly Task _worker;
        private readonly CancellationTokenSource _abandon = new();

        public readonly List<long> Times = new(65 * 30);
        private readonly List<Rgb> _rgb = new(65 * 30);
        private readonly List<double> _motion = new(65 * 30);   // 쌍 k = 프레임 k → k+1
        private readonly List<bool> _present = new(65 * 30);    // 프레임마다 가슴 사용 가능 여부
        private byte[]? _prevChest;
        public bool Recording = true;

        public Session(int targetFps, DateTime startedAt, Func<byte[], byte[], double> flow, int durationSeconds)
        {
            _targetFps = targetFps;
            _startedAt = startedAt;
            _flow = flow;
            _limitNs = durationSeconds * 1_000_000_000L;
            _worker = Task.Run(ComputeLoopAsync);
        }

        /// <summary>프레임 추가. 이번 프레임으로 30초가 끝났으면 true.</summary>
        public bool Add(long timestampNs, Rgb rgb, byte[]? chest)
        {
            lock (_lock)
            {
                if (!Recording) return false;
                if (Times.Count > 0 && timestampNs - Times[0] > _limitNs)
                {
                    Recording = false;
                    _queue.Writer.TryComplete();
                    return true;
                }
                if (Times.Count > 0 && timestampNs <= Times[^1]) return false; // 같은·거꾸로 된 시각은 버림

                int index = Times.Count;
                Times.Add(timestampNs);
                _rgb.Add(rgb);
                _present.Add(chest is not null);
                if (index > 0)
                {
                    _motion.Add(0.0); // 쌍 index-1 자리. 계산이 끝나면 채운다
                    if (_prevChest is not null && chest is not null)
                        _queue.Writer.TryWrite((index - 1, _prevChest, chest));
                }
                _prevChest = chest;
                return false;
            }
        }

        /// <summary>작업 스레드: 대기열의 쌍을 하나씩 계산해 제자리에 채운다.</summary>
        private async Task ComputeLoopAsync()
        {
            try
            {
                await foreach (var (pair, prev, curr) in _queue.Reader.ReadAllAsync(_abandon.Token).ConfigureAwait(false))
                {
                    double value;
                    bool ok;
                    try
                    {
                        value = _flow(prev, curr);
                        ok = double.IsFinite(value);
                    }
                    catch (Exception)
                    {
                        value = 0; ok = false; // 이 쌍만 "가슴 없음"으로 → 구간의 절반 넘게 없으면 그 구간 호흡은 보류
                    }
                    lock (_lock)
                    {
                        if (ok) _motion[pair] = value;
                        else _present[pair + 1] = false;
                    }
                }
            }
            catch (OperationCanceledException) { } // 취소된 측정
        }

        /// <summary>최근 seconds초(마지막 프레임 시각 기준)의 프레임만 복사. 가슴 움직임은 그 프레임들 사이의 쌍.</summary>
        public OnDeviceCaptureData? SnapshotRecent(double seconds)
        {
            lock (_lock)
            {
                int n = Times.Count;
                if (!Recording || n < 2) return null;
                long from = Times[^1] - (long)(seconds * 1e9);
                int i0 = Times.BinarySearch(from);
                if (i0 < 0) i0 = ~i0;                    // from 이상인 첫 프레임
                i0 = Math.Min(i0, n - 2);
                int count = n - i0;
                return new OnDeviceCaptureData(
                    _startedAt,
                    Times.GetRange(i0, count).ToArray(),
                    _rgb.GetRange(i0, count).ToArray(),
                    _motion.GetRange(i0, count - 1).ToArray(),   // 쌍 i0 ~ n-2
                    _present.GetRange(i0, count).ToArray(),
                    _targetFps);
            }
        }

        public async Task<OnDeviceCaptureData> FinishAsync()
        {
            lock (_lock)
            {
                Recording = false;
                _queue.Writer.TryComplete();
            }
            await _worker.ConfigureAwait(false);
            lock (_lock)
            {
                return new OnDeviceCaptureData(_startedAt, Times.ToArray(), _rgb.ToArray(), _motion.ToArray(), _present.ToArray(), _targetFps);
            }
        }

        public void Abandon()
        {
            lock (_lock) { Recording = false; _queue.Writer.TryComplete(); }
            _abandon.Cancel();
        }
    }
}
