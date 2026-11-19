"""영상 파일을 프레임 단위로 StreamEngine 에 넣어 결과를 CSV 로 저장한다 (Colab 검증용).

사용 예 (Colab, 준비 셀로 Am / POS_WANG 이 준비된 뒤):
    import importlib.util, sys
    sys.path.insert(0, "/content")            # stream.py, replay.py 를 올려 둔 곳
    from replay import replay
    from unsupervised_methods.methods.POS_WANG import POS_WANG
    rows = replay("/content/x.avi", analyze_module=Am, pos_fn=POS_WANG, max_sec=60)
"""
import csv
import cv2
from stream import StreamEngine


def replay(path, analyze_module=None, pos_fn=None, max_sec=None, out_csv=None, fixed_face_box=None):
    cap = cv2.VideoCapture(path)
    fps = cap.get(cv2.CAP_PROP_FPS) or 30.0
    eng = StreamEngine(analyze_module=analyze_module, pos_fn=pos_fn, fixed_face_box=fixed_face_box)
    rows, i = [], 0
    while True:
        ok, f = cap.read()
        if not ok:
            break
        t = i / fps
        if max_sec and t > max_sec:
            break
        for ev in eng.push(f, t):
            h, r = ev["hr"] or {}, ev["rr"] or {}
            rows.append({"t": ev["t"], "state": ev["state"],
                         "hr_state": h.get("state"), "hr": h.get("bpm"), "hr_raw": h.get("bpm_raw"), "hr_spread": h.get("spread"),
                         "rr_state": r.get("state"), "rr": r.get("per_min"), "rr_win": r.get("window_sec"),
                         "rr_spread": r.get("spread")})
        i += 1
    cap.release()
    if out_csv and rows:
        with open(out_csv, "w", newline="") as fh:
            w = csv.DictWriter(fh, fieldnames=list(rows[0])); w.writeheader(); w.writerows(rows)
    return rows, eng.finish()
