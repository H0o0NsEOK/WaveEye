"""운동 직후 모드: 켜면 낮은 구간(floor 미만) 방해 봉우리를 건너뛰고 높은 쪽을 고른다. 기본은 꺼짐, 끄면 원래대로."""
import numpy as np
from stream import StreamEngine

def run(on=None, cfg=None, secs=25, fs=30, f_low=60, f_hi=120, a_hi=0.6, level=80, toggle_at=None):
    e = StreamEngine(cfg={"counters": False, "waves": False, **(cfg or {})}, fixed_face_box=(0, 0, 72, 72))
    if on: e.set_post_exercise(True)
    last = None
    for i in range(int(secs * fs)):
        t = i / fs
        if toggle_at is not None and abs(t - toggle_at) < 1 / fs / 2: e.set_post_exercise(True)
        v = level * (1 + 0.03 * (np.sin(2*np.pi*(f_low/60)*t) + a_hi*np.sin(2*np.pi*(f_hi/60)*t)))   # 60 bpm(센 방해) + 120 bpm(진폭 0.6배 -> 세기 0.36배)
        f = np.full((72, 72, 3), v, np.float32).clip(0, 255).astype(np.uint8)
        for ev in e.push(f, t):
            h = ev.get("hr") or {}
            if h.get("bpm") is not None: last = h["bpm"]
    return last

assert StreamEngine().cfg["hr_post_exercise"] is None                                    # 기본 꺼짐
off = run(); assert abs(off - 60) < 4, off                                                 # 꺼짐 -> 센 쪽(60)
on = run(on=True); assert abs(on - 120) < 4, on                                            # 켬 -> 120
e = StreamEngine(cfg={"counters": False, "waves": False}, fixed_face_box=(0, 0, 72, 72)); e.set_post_exercise(True); e.set_post_exercise(False)
assert e.cfg["hr_post_exercise"] is None                                                   # 껐다 켜기
back = run(cfg={"hr_post_exercise": None}); assert abs(back - 60) < 4, back
e2 = StreamEngine(cfg={"counters": False, "waves": False}); e2.set_post_exercise(True, floor=90.0, frac=0.5); assert e2.cfg["hr_post_exercise"] == {"floor": 90.0, "frac": 0.5}
mid = run(toggle_at=12.0); assert abs(mid - 120) < 6, mid                                  # 중간에 켜면 이후 계산부터 적용
bright_on = run(on=True, level=150); assert abs(bright_on - 120) < 4, bright_on            # 밝아도(hr_pick_bright 켜짐) 모드가 우선
print("test_hr_post_exercise OK", round(off, 1), round(on, 1), round(back, 1), round(mid, 1), round(bright_on, 1))
