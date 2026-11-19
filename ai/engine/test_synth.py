import numpy as np, cv2, time, json
from stream import StreamEngine
rng = np.random.default_rng(0)
W, H, fps, dur = 640, 480, 30, 35
HR_HZ, RR_HZ = 1.2, 0.25          # 72 bpm, 15 /min
face = (240, 60, 160, 160)
tex = cv2.GaussianBlur(rng.random((H + 60, W)).astype(np.float32), (0, 0), 3)
tex = (tex - tex.min()) / (tex.max() - tex.min())
def frame(i):
    t = i / fps
    base = np.full((H, W, 3), 110, np.float32)
    base += 60 * tex[30:30 + H, :, None]                    # 배경 질감
    # 가슴 질감: 위아래로 이동
    shift = int(round(8 * np.sin(2 * np.pi * RR_HZ * t)))
    ch = 90 + 90 * tex[30 + 190 + shift:30 + 190 + shift + 200, 220:420]
    base[220:420, 220:420] = ch[..., None]
    x, y, w, h = face
    sn = np.sin(2 * np.pi * HR_HZ * t)
    base[y:y + h, x:x + w] = np.array([150, 120, 110]) * np.array([1 + 0.002 * sn, 1 + 0.010 * sn, 1 + 0.004 * sn])
    base += rng.normal(0, 0.8, base.shape)
    return np.clip(base, 0, 255).astype(np.uint8)
eng = StreamEngine(fixed_face_box=face)
t0 = time.time(); evs = []
for i in range(fps * dur):
    evs += eng.push(frame(i), i / fps)
print("처리 시간 %.1fs / 영상 %ds" % (time.time() - t0, dur))
for e in evs:
    if e["t"] in (1, 5, 9, 10, 11, 15, 20, 25, 30, 34):
        print(e["t"], "심박", e["hr"].get("bpm"), "| 호흡", e["rr"].get("per_min"), "| 박동수", e["beats"], "| 호흡수", e["breaths"])
print(eng.finish())
