"""호흡 창: 25초 시점에 25초 창을 쓰는지 확인한다."""
import numpy as np
from stream import CFG, StreamEngine
assert CFG["rr_wins_sec"] == [13.0, 15.0, 20.0, 25.0, 30.0], CFG["rr_wins_sec"]
# 합성 영상: 가슴 영역이 0.3Hz(18회/분)로 위아래 움직임
fps = 30.0; H, W = 480, 640
rng = np.random.default_rng(0)
tex = (rng.random((H + 40, W)) * 255).astype(np.uint8)
e = StreamEngine(cfg={"counters": False, "waves": False}, fixed_face_box=(240, 60, 160, 160))
wins = {}
for i in range(int(32 * fps)):
    t = i / fps
    dy = int(round(6 * np.sin(2 * np.pi * 0.3 * t)))
    g = tex[20 + dy:20 + dy + H]
    f = np.dstack([g, g, g])
    for ev in e.push(f, t):
        r = ev.get("rr") or {}
        if r.get("window_sec") is not None:
            wins[int(round(ev["t"]))] = r["window_sec"]
assert wins.get(25) == 25.0, wins
assert wins.get(20) == 20.0 and wins.get(30) == 30.0, wins
print("test_rr_win25 OK", {k: wins[k] for k in sorted(wins) if k in (15, 20, 25, 30)})
