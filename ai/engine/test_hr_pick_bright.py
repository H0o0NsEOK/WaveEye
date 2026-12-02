"""밝기 조건부 봉우리 선택: 밝으면 센 봉우리(>=70%) 중 높은 쪽, 어두우면 가장 센 봉우리, 끄면(None) 항상 가장 센 봉우리."""
import numpy as np
from stream import StreamEngine

def run(level, cfg=None, secs=25, fs=30):
    e = StreamEngine(cfg={"counters": False, "waves": False, **(cfg or {})}, fixed_face_box=(0, 0, 72, 72)); last = None
    for i in range(int(secs * fs)):
        t = i / fs
        # 88 bpm(센 것) + 107 bpm(진폭 0.9배) 이 섞인 얼굴 신호, 평균 밝기 = level
        v = level * (1 + 0.03 * (np.sin(2*np.pi*(88/60)*t) + 0.9*np.sin(2*np.pi*(107/60)*t)))
        f = np.full((72, 72, 3), v, np.float32).clip(0, 255).astype(np.uint8)
        for ev in e.push(f, t):
            h = ev.get("hr") or {}
            if h.get("bpm") is not None: last = h["bpm"]
    return last, e._bright

b, br = run(150); assert abs(br - 150) < 1 and abs(b - 107) < 4, (b, br)             # 밝음 -> 높은 쪽(107)
d, dr = run(80);  assert abs(dr - 80) < 1 and abs(d - 88) < 4, (d, dr)                # 어두움 -> 센 쪽(88)
o, _ = run(150, {"hr_pick_bright": None}); assert abs(o - 88) < 4, o                  # 끔 -> 센 쪽(88)
a, _ = run(80, {"hr_pick": {"frac": 0.7}}); assert abs(a - 107) < 4, a                # hr_pick 직접 켜면 어두워도 적용
print("test_hr_pick_bright OK", round(b, 1), round(d, 1), round(o, 1), round(a, 1))
