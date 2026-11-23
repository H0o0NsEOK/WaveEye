"""심박 봉우리 선택: 센 봉우리(>=70%) 중 가장 높은 주파수를 고르는지 확인한다."""
import numpy as np
from stream import _pick_high_peak, CFG
p = CFG["hr"]; fs = 30.0
t = np.arange(0, 10, 1 / fs)
# 88 bpm(센 것) + 107 bpm(진폭 0.9배=파워 0.81) -> 높은쪽 107
x = np.sin(2*np.pi*(88/60)*t) + 0.9*np.sin(2*np.pi*(107/60)*t)
assert abs(_pick_high_peak(x, fs, p, 0.7) - 107) < 3
# 107 bpm 이 진폭 0.5배뿐이면(기준 미달) 센 쪽 88 유지
x = np.sin(2*np.pi*(88/60)*t) + 0.5*np.sin(2*np.pi*(107/60)*t)
assert abs(_pick_high_peak(x, fs, p, 0.7) - 88) < 3
# 단일 봉우리
x = np.sin(2*np.pi*(55/60)*t)
assert abs(_pick_high_peak(x, fs, p, 0.7) - 55) < 3
print("test_hr_pick OK")
