"""roi_inner: 얼굴 박스 가장자리를 제외하고 중앙만 쓴다 (기본 0.15 = 중앙 70%)."""
import numpy as np
from stream import CFG, StreamEngine

assert CFG["roi_inner"] == 0.15, CFG["roi_inner"]

def last_face(m):
    # 박스 가장자리는 255(흰색), 안쪽은 100 으로 채운 프레임. 가장자리 값이 섞이면 평균이 올라간다.
    f = np.full((480, 640, 3), 0, np.uint8)
    x, y, w, h = 200, 100, 200, 200
    f[y:y + h, x:x + w] = 255
    f[y + 40:y + h - 40, x + 40:x + w - 40] = 100      # 안쪽 60% 는 100
    e = StreamEngine(cfg={"roi_inner": m, "counters": False, "waves": False}, fixed_face_box=(x, y, w, h))
    for i in range(3):
        e.push(f, i / 30.0)
    return float(np.asarray(e.FACE[-1], np.float32).mean())

full, inner = last_face(0.0), last_face(0.15)
assert inner < full, (inner, full)           # 가장자리(밝은 부분)가 줄어들어야 한다
assert abs(last_face(0.2) - 100.0) < 1.0     # 20% 이상 제외하면 안쪽 값만 남는다
print("test_roi_inner OK", round(full, 1), round(inner, 1))
