"""심박 표시값 점프 제한(HrDisplay) 확인. 앱(C#) 반영 시 같은 입력이면 같은 화면값이 나와야 한다."""
from stream import HrDisplay

def run(raw):
    h = HrDisplay(5, 15.0, 5.0, None)
    return [round(h.update(10 + i, v, 0.5)["bpm"]) for i, v in enumerate(raw)]

A = run([72] * 8 + [131] * 4 + [72] * 8)       # 순간 튐: 화면은 계속 72
assert A == [72] * 20, A
B = run([72] * 8 + [100] * 12)                 # 진짜로 오름: 5초 늦게 100
assert B == [72] * 15 + [100] * 5, B
C = run([100] * 8 + [60] * 12)                 # 진짜로 내림: 5초 늦게 60
assert C == [100] * 15 + [60] * 5, C
print("test_hr_gate OK")
