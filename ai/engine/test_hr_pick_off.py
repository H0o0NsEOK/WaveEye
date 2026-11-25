"""hr_pick 기본 꺼짐: 기본 설정은 가장 센 봉우리를 그대로 쓰고, 켜면 높은 봉우리를 고른다."""
import numpy as np
from stream import CFG, _estimate_fb, _pick_high_peak
assert CFG["hr_pick"] is None, CFG["hr_pick"]
p = CFG["hr"]; fs = 30.0
t = np.arange(0, 10, 1 / fs)
x = np.sin(2*np.pi*(88/60)*t) + 0.9*np.sin(2*np.pi*(107/60)*t)
bpm, _ = _estimate_fb(x, fs, p)
assert abs(bpm - 88) < 3, bpm                                   # 기본: 센 봉우리(88)
assert abs(_pick_high_peak(x, fs, p, 0.7) - 107) < 3            # 켰을 때만 107
print("test_hr_pick_off OK")
