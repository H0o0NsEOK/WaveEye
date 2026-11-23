"""문제 코드(issue): 이벤트와 finish() 결과에 이유가 담기는지 확인한다."""
import numpy as np
from stream import _issue, ISSUE_ORDER, StreamEngine

P = {"bpm_range": [8, 28]}
H = {"bpm_range": [40, 180]}
assert _issue(None, None, None, P) == "ANALYSIS_ERROR"
assert _issue(float("nan"), None, None, P) == "ANALYSIS_ERROR"
assert _issue(35, "OK", None, P) == "OUT_OF_RANGE"
assert _issue(35, "LOW_PERIODICITY", None, P) == "OUT_OF_RANGE"      # 범위 밖이 먼저
assert _issue(15, "LOW_PERIODICITY", True, P) == "LOW_PERIODICITY"
assert _issue(15, "OK", False, P) == "UNSTABLE"
assert _issue(15, "OK", True, P) == None
assert _issue(15, "OK", None, P) == None                              # 흔들림 판단 전이면 문제 아님
assert _issue(72, "OK", True, H) is None
assert ISSUE_ORDER[0] == "NO_FACE"

# 엔진 기록: 문제가 나온 초 수를 세고, 가장 심각한 것을 main 으로 고른다
e = StreamEngine()
e._note_issue({"hr": {"issue": "UNSTABLE"}, "rr": {"issue": "OUT_OF_RANGE"}})
e._note_issue({"hr": {"issue": "UNSTABLE"}, "rr": {"issue": "OUT_OF_RANGE"}})
f = e._final_issues()
assert f["main"] == "OUT_OF_RANGE", f
assert f["counts"]["hr"]["UNSTABLE"] == 2
e._note_issue({"hr": {"issue": None}, "rr": {"issue": None}})        # 마지막에 회복하면 main 없음
assert e._final_issues()["main"] is None
assert e._final_issues()["counts"]["rr"]["OUT_OF_RANGE"] == 2        # 횟수는 남음
print("test_issue_codes OK")
