"""심박 안정 기준(hr_spread_ok=10): 최근 5개 추정값의 차이가 10 이하면 stable, 넘으면 흔들림(UNSTABLE)."""
from stream import CFG, StreamEngine, _issue
assert CFG["hr_spread_ok"] == 10.0, CFG["hr_spread_ok"]
sp = StreamEngine._spread
assert sp([100, 104, 108, 101, 106], 5) <= CFG["hr_spread_ok"]          # 차이 8 -> 안정
assert sp([100, 104, 112, 101, 106], 5) > CFG["hr_spread_ok"]           # 차이 12 -> 흔들림
P = CFG["hr"]
assert _issue(105, "OK", sp([100, 104, 108, 101, 106], 5) <= CFG["hr_spread_ok"], P) is None
assert _issue(105, "OK", sp([100, 104, 112, 101, 106], 5) <= CFG["hr_spread_ok"], P) == "UNSTABLE"
print("test_hr_spread OK")
