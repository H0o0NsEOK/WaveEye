"""얼굴 박스 다시 잡기: 크게 움직이면 따라가고, 가만히 있으면(검출이 몇 픽셀 흔들려도) 박스를 바꾸지 않는다."""
import numpy as np
from stream import CFG, StreamEngine

assert CFG["retrack"] == {"every_frames": 30, "dead": 0.15}, CFG["retrack"]
H, W, fps = 360, 480, 30.0

def frame(cx):
    f = np.full((H, W, 3), 30, np.uint8)
    f[100:220, cx:cx + 120] = 200
    return f

def det_factory(jitter=0):
    rng = np.random.default_rng(1)
    def det(g):
        m = g.mean(2) > 150
        ys, xs = np.where(m)
        if len(xs) == 0:
            return None
        j = int(rng.integers(-jitter, jitter + 1)) if jitter else 0
        return (xs.min() + j, ys.min(), xs.max() - xs.min(), ys.max() - ys.min())
    return det

def run(move, jitter=0, fixed=None):
    e = StreamEngine(cfg={"counters": False, "waves": False}, fixed_face_box=fixed)
    e._detect = det_factory(jitter)
    for i in range(int(14 * fps)):
        t = i / fps
        cx = 150 + (80 if (move and t > 8.0) else 0)
        e.push(frame(cx), t)
    return e.face_box

b0 = run(False)
assert abs(b0[0] - 150) <= 3, b0                       # 처음 잡은 위치
b_still = run(False, jitter=4)
assert abs(b_still[0] - b0[0]) <= 5, (b_still, b0)     # 검출이 흔들려도(너비 대비 4%) 박스 유지
b_move = run(True)
assert abs(b_move[0] - 230) <= 4, b_move               # 80픽셀(너비 대비 67%) 움직이면 따라감
b_fixed = run(True, fixed=(150, 100, 120, 120))
assert b_fixed[0] == 150, b_fixed                      # fixed_face_box 는 다시 잡지 않음
print("test_retrack OK", b0[:2], b_still[:2], b_move[:2], b_fixed[:2])
