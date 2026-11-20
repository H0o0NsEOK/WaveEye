"""실시간 호흡: 누적합 신호에는 peak_weight 를 0 으로 쓰는지 확인한다 (rr_live_peak_weight)."""
from collections import deque
import numpy as np
from stream import StreamEngine

def run(cfg=None):
    eng = StreamEngine(cfg=cfg)
    seen = {}
    orig = eng._est
    def spy(sig, fps, p):
        seen["w"] = p.get("peak_weight")
        return orig(sig, fps, p)
    eng._est = spy
    T = np.arange(0, 20, 1 / 30)
    eng.T = deque(T)
    eng.FLOW = deque(np.r_[0, np.diff(2 * np.sin(2 * np.pi * 0.25 * T))])     # 분당 15회
    r = eng._estimate_rr(15)
    return seen["w"], r["bpm"]

w, bpm = run()
assert w == 0.0, w                       # 기본: 실시간은 가중 0
assert abs(bpm - 15) < 1.0, bpm
w2, _ = run({"rr_live_peak_weight": None})
assert w2 == 1.0, w2                      # None 이면 설정(cfg["rr"])의 값을 그대로 사용
print("test_rr_live_weight OK")
