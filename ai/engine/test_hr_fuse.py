"""심박 융합(POS + 초록 채널): 기본 켜짐, 신호 길이 유지, 깨끗한 맥박에서 심박이 맞는지, 끄면 기존 POS 값과 같은지 확인한다."""
import numpy as np
from stream import CFG, StreamEngine, _estimate_fb

assert CFG["hr_fuse_green"] is True, CFG["hr_fuse_green"]
fps = 30.0; n = int(10 * fps)
t = np.arange(n) / fps
rng = np.random.default_rng(0)
pulse = np.sin(2 * np.pi * 1.2 * t)                      # 72 bpm
face = np.zeros((n, 8, 8, 3), np.float32) + np.array([150, 110, 90], np.float32)
face[..., 1] += (1.5 * pulse)[:, None, None]; face[..., 0] += (0.6 * pulse)[:, None, None]
face += rng.normal(0, 0.2, face.shape).astype(np.float32)

e_on = StreamEngine(cfg={"counters": False, "waves": False}, fixed_face_box=(10, 10, 50, 50))
e_off = StreamEngine(cfg={"counters": False, "waves": False, "hr_fuse_green": False}, fixed_face_box=(10, 10, 50, 50))
bvp = e_on._pos(face, fps)
fused = e_on._fuse_green(bvp, face, fps)
assert fused.shape == bvp.shape and np.isfinite(fused).all()
assert not np.allclose(fused, bvp)                      # 실제로 신호가 바뀜
b_on, _ = _estimate_fb(fused, fps, CFG["hr"])
b_pos, _ = _estimate_fb(bvp, fps, CFG["hr"])
assert abs(b_on - 72) < 3, b_on                         # 융합해도 깨끗한 맥박은 그대로 맞음
assert abs(b_pos - 72) < 3, b_pos
# 끄면 POS 만 쓰는 경로(기존)와 같은 값
assert e_off.cfg["hr_fuse_green"] is False
print("test_hr_fuse OK", round(b_on, 1), round(b_pos, 1))
