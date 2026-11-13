"""WaveEye 분석 엔진 (초안).
입력: 로컬 영상 경로 / 출력: 팀 DB(analysis_segments, measurement_summaries) 형식 dict
"""
import subprocess
import sys
import time

import cv2

def _open(path):
    cap = cv2.VideoCapture(path)
    cap.set(cv2.CAP_PROP_ORIENTATION_AUTO, 1)
    return cap

import numpy as np
from scipy.signal import butter, filtfilt, periodogram

np.mat = np.asmatrix  # rPPG-Toolbox의 POS가 쓰는 np.mat이 NumPy 2.x에서 삭제되어 연결
TOOLBOX_PATH = "/content/rPPG-Toolbox"
if TOOLBOX_PATH not in sys.path:
    sys.path.insert(0, TOOLBOX_PATH)

# 아래 임계값과 범위는 임시값입니다. 시험 영상으로 조정하세요.
DEFAULT_CONFIG = {
    "win_sec": 30.0,
    "hop_sec": 15.0,
    "min_seg_sec": 20.0,
    "face_check_every": 30,
    "face_det_ok_min": 0.5,
    "hr": {"band": (0.7, 3.0), "bpm_range": (40, 180), "peak_width": 0.15, "peak_ratio_min": 0.25},
    "rr": {"band": (0.12, 0.5), "bpm_range": (8, 28), "peak_width": 0.05, "peak_weight": 1.0, "peak_ratio_min": 0.25},
}

# hold_reason 코드 (varchar(30) 이내). 팀 합의 전 초안입니다.
HOLD_REASONS = {"ROI_LOST", "LOW_PERIODICITY", "OUT_OF_RANGE", "ANALYSIS_ERROR"}


def _merge(base, user):
    out = {k: (dict(v) if isinstance(v, dict) else v) for k, v in base.items()}
    for k, v in (user or {}).items():
        if isinstance(v, dict) and isinstance(out.get(k), dict):
            out[k].update(v)
        else:
            out[k] = v
    return out


def _git_hash(path):
    try:
        return subprocess.check_output(["git", "-C", path, "rev-parse", "--short", "HEAD"],
                                       text=True, stderr=subprocess.DEVNULL).strip()
    except Exception:
        return "unknown"


# ---------- 영상 읽기 ----------
def _faces(cascade, gs, s, W, H):
    """gs(축소 영상)에서 얼굴 후보를 찾고 비율·크기 조건을 통과한 것만 돌려준다."""
    ms = max(30, int(0.25 * gs.shape[1]))
    det = cascade.detectMultiScale(gs, scaleFactor=1.05, minNeighbors=2, minSize=(ms, ms))
    out = []
    for (x, y, w, h) in det:
        rx, ry, rw, rh = x / s, y / s, w / s, h / s
        if not (0.6 <= rw / float(rh) <= 1.5):
            continue
        if rw < W * 0.1 or rh < H * 0.1 or rw > W * 0.8 or rh > H * 0.8:
            continue
        out.append((x, y, w, h))
    return out


def _scan(path, every):
    """1차 pass: fps, 프레임 수, 얼굴 검출 결과."""
    cap = _open(path)
    if not cap.isOpened():
        return None
    fps = cap.get(cv2.CAP_PROP_FPS)
    cascade = cv2.CascadeClassifier(cv2.data.haarcascades + "haarcascade_frontalface_default.xml")
    checks, boxes = [], []
    idx, W, H = 0, None, None
    while True:
        if idx % every == 0:
            ok, f = cap.read()      # 검출할 프레임만 변환
        else:
            ok = cap.grab()         # 나머지는 디코딩만
        if not ok:
            break
        if W is None:
            H, W = f.shape[:2]      # idx=0은 항상 read이므로 f가 있음
        if idx % every == 0:
            g = cv2.cvtColor(f, cv2.COLOR_BGR2GRAY)
            s = 640.0 / W if W > 640 else 1.0
            gs = cv2.resize(g, (int(W * s), int(H * s))) if s != 1.0 else g
            # 1차: 전처리 없이 검출 (강한 측면 조명에서는 히스토그램 평탄화가 얼굴 특징을 지움)
            valid_det = _faces(cascade, gs, s, W, H)
            if not valid_det:
                # 보조: 어두운 영상 등을 위해 히스토그램 평탄화 후 재시도
                valid_det = _faces(cascade, cv2.equalizeHist(gs), s, W, H)

            if len(valid_det):
                x, y, w, h = max(valid_det, key=lambda b: b[2] * b[3])
                boxes.append([x / s, y / s, w / s, h / s])
                checks.append((idx, True))
            else:
                checks.append((idx, False))
        idx += 1
    cap.release()
    return {"fps": fps, "n_frames": idx, "W": W, "H": H, "checks": checks, "boxes": boxes}


def _clip_box(b, W, H):
    x, y, w, h = b
    x0, y0 = max(0, int(round(x))), max(0, int(round(y)))
    x1, y1 = min(W, int(round(x + w))), min(H, int(round(y + h)))
    return (x0, y0, x1 - x0, y1 - y0)


def _chest_box(face, W, H):
    """얼굴 Bounding Box를 기준으로 가슴 ROI를 동적으로 산출하여 안정적으로 추적합니다."""
    x, y, w, h = face
    
    # 턱 끝부터 얼굴 높이의 2.2배까지를 가슴 영역으로 설정
    chest_y1 = int(y + h)
    chest_y2 = min(H, int(y + h * 2.2))
    
    # 어깨 넓이를 고려하여 좌우 폭을 얼굴 폭보다 조금 더 넓게(1.4배) 확장
    margin = int(w * 0.2)
    chest_x1 = max(0, int(x - margin))
    chest_x2 = min(W, int(x + w + margin))
    
    # 유효성 검사
    if chest_y2 - chest_y1 < int(h * 0.4) or chest_x2 - chest_x1 < 20:
        return None
        
    return (chest_x1, chest_y1, chest_x2 - chest_x1, chest_y2 - chest_y1)

def _extract(path, face_box, chest_box):
    """2차 pass: 얼굴 72x72 RGB, 가슴 96x48 흑백."""
    cap = _open(path)
    fx, fy, fw, fh = face_box
    face, chest = [], []
    while True:
        ok, f = cap.read()
        if not ok:
            break
        face.append(cv2.cvtColor(cv2.resize(f[fy:fy + fh, fx:fx + fw], (72, 72)), cv2.COLOR_BGR2RGB))
        if chest_box is not None:
            cx, cy, cw, ch = chest_box
            g = cv2.cvtColor(f[cy:cy + ch, cx:cx + cw], cv2.COLOR_BGR2GRAY)
            chest.append(cv2.resize(g, (96, 48)))
    cap.release()
    return np.array(face, dtype=np.uint8), chest


# ---------- 신호 계산 ----------
def _chest_signal(chest):
    """인접 프레임 Farneback optical flow의 세로 방향 중앙값 (OpenCV로 직접 구현)."""
    sig = []
    for prev, curr in zip(chest[:-1], chest[1:]):
        flow = cv2.calcOpticalFlowFarneback(prev, curr, None, 0.5, 3, 15, 3, 5, 1.2, 0)
        sig.append(np.median(flow[..., 1]))
    return np.array(sig, dtype=np.float64)


def _estimate(sig, fs, p):
    arr = np.asarray(sig, dtype=np.float64).flatten()
    lo, hi = p["band"]
    b, a = butter(3, [lo / (fs / 2), hi / (fs / 2)], btype="band")
    s = filtfilt(b, a, arr - np.mean(arr))
    f, pw = periodogram(s, fs=fs, nfft=16384)
    m = (f >= lo) & (f <= hi)
    fm, pm = f[m], pw[m]
    if pm.sum() <= 0:
        return None, 0.0
    pm = pm / np.maximum(fm, 1e-9) ** p.get("peak_weight", 0.0)
    fpk = fm[int(np.argmax(pm))]
    ratio = float(pm[np.abs(fm - fpk) <= p["peak_width"]].sum() / pm.sum())
    return float(fpk * 60.0), ratio


def _judge(bpm, ratio, p):
    if bpm is None or not np.isfinite(bpm):
        return "HOLD", "ANALYSIS_ERROR"
    if ratio < p["peak_ratio_min"]:
        return "HOLD", "LOW_PERIODICITY"
    lo, hi = p["bpm_range"]
    if not (lo <= bpm <= hi):
        return "HOLD", "OUT_OF_RANGE"
    return "VALID", None


def _seg(signal_type, s, e, status, value, reason):
    return {"signal_type": signal_type, "start_ms": int(round(s * 1000)), "end_ms": int(round(e * 1000)),
            "status": status, "value": None if value is None else round(float(value), 1),
            "signal_quality": None, "hold_reason": reason}


# ---------- 메인 ----------
def analyze(video_path, config=None, job_id=None):
    t0 = time.time()
    cfg = _merge(DEFAULT_CONFIG, config)
    result = {
        "job_id": job_id, "status": "FAILED", "error_code": None, "processing_ms": None,
        "models": {
            "HR": {"algorithm": "POS", "code_version": _git_hash(TOOLBOX_PATH), "weights_version": "none"},
            "RR": {"algorithm": "chest-OF-median", "code_version": "own-0.1", "weights_version": "none"},
        },
        "segments": [], "summary": [], "debug": {},
    }
    try:
        info = _scan(video_path, cfg["face_check_every"])
        if info is None or not info["fps"] or not np.isfinite(info["fps"]) or info["n_frames"] < 2:
            result["error_code"] = "VIDEO_UNREADABLE"
            return result
        fps, n, W, H = info["fps"], info["n_frames"], info["W"], info["H"]
        dur = n / fps
        result["debug"].update({"fps": fps, "frames": n, "duration_sec": round(dur, 2), "size": [W, H]})
        if dur < cfg["min_seg_sec"]:
            result["error_code"] = "VIDEO_TOO_SHORT"
            return result
        if not info["boxes"]:
            result["error_code"] = "NO_FACE"
            return result

        face_box = _clip_box(np.median(np.array(info["boxes"]), axis=0), W, H)
        chest_box = _chest_box(face_box, W, H)
        face, chest = _extract(video_path, face_box, chest_box)
        n = min(n, len(face))

        from unsupervised_methods.methods.POS_WANG import POS_WANG
        flow_sig = _chest_signal(chest) if chest_box is not None and len(chest) > 1 else None

        starts, s = [], 0.0
        while s + cfg["min_seg_sec"] <= dur + 1e-9:
            starts.append(s)
            s += cfg["hop_sec"]

        seg_dbg = []
        for s in starts:
            e = min(s + cfg["win_sec"], dur)
            i0, i1 = int(round(s * fps)), min(int(round(e * fps)), n)
            rate_list = [ok for (i, ok) in info["checks"] if i0 <= i < i1]
            det_rate = float(np.mean(rate_list)) if rate_list else 0.0

            # HR
            try:
                if det_rate < cfg["face_det_ok_min"]:
                    result["segments"].append(_seg("HR", s, e, "HOLD", None, "ROI_LOST"))
                else:
                    bvp = POS_WANG(face[i0:i1].astype(np.float32), fps)
                    bpm, ratio = _estimate(bvp, fps, cfg["hr"])
                    st, rs = _judge(bpm, ratio, cfg["hr"])
                    result["segments"].append(_seg("HR", s, e, st, bpm if st == "VALID" else None, rs))
                    seg_dbg.append({"type": "HR", "start_sec": s, "bpm": bpm, "peak_ratio": round(ratio, 3)})
            except Exception:
                result["segments"].append(_seg("HR", s, e, "HOLD", None, "ANALYSIS_ERROR"))

            # RR
            try:
                if flow_sig is None or det_rate < cfg["face_det_ok_min"]:
                    result["segments"].append(_seg("RR", s, e, "HOLD", None, "ROI_LOST"))
                else:
                    bpm, ratio = _estimate(flow_sig[i0:max(i0 + 1, i1 - 1)], fps, cfg["rr"])
                    st, rs = _judge(bpm, ratio, cfg["rr"])
                    result["segments"].append(_seg("RR", s, e, st, bpm if st == "VALID" else None, rs))
                    seg_dbg.append({"type": "RR", "start_sec": s, "bpm": bpm, "peak_ratio": round(ratio, 3)})
            except Exception:
                result["segments"].append(_seg("RR", s, e, "HOLD", None, "ANALYSIS_ERROR"))
        result["debug"]["segments"] = seg_dbg

        for sig in ("HR", "RR"):
            segs = [x for x in result["segments"] if x["signal_type"] == sig]
            vals = [x["value"] for x in segs if x["status"] == "VALID"]
            result["summary"].append({"signal_type": sig,
                                      "mean_value": round(float(np.mean(vals)), 1) if vals else None,
                                      "valid_count": len(vals), "total_count": len(segs)})
        result["status"] = "SUCCEEDED"
    except Exception as ex:
        result["status"], result["error_code"] = "FAILED", "ANALYSIS_ERROR"
        result["segments"], result["summary"] = [], []
        result["debug"]["exception"] = repr(ex)
    finally:
        errs = validate_result(result) if result["status"] == "SUCCEEDED" else []
        if errs:
            result.update({"status": "FAILED", "error_code": "INVALID_RESULT", "segments": [], "summary": []})
            result["debug"]["validation_errors"] = errs
        result["processing_ms"] = int((time.time() - t0) * 1000)
    return result


def validate_result(r):
    """DB 제약(analysis_segments, measurement_summaries)에 어긋나는 값을 저장 전에 찾는다."""
    errs, seen = [], set()
    for s in r.get("segments", []):
        k = (s.get("signal_type"), s.get("start_ms"))
        if k in seen:
            errs.append(f"중복 구간 {k}")
        seen.add(k)
        if s.get("signal_type") not in ("HR", "RR"):
            errs.append(f"signal_type {k}")
        if s.get("end_ms") is None or s.get("start_ms") is None or s["end_ms"] <= s["start_ms"]:
            errs.append(f"시각 순서 {k}")
        q = s.get("signal_quality")
        if q is not None and not 0 <= q <= 1:
            errs.append(f"signal_quality {k}")
        if s.get("status") == "VALID":
            if s.get("value") is None or s.get("hold_reason") is not None:
                errs.append(f"VALID 규칙 {k}")
        elif s.get("status") == "HOLD":
            hr = s.get("hold_reason")
            if s.get("value") is not None or not hr:
                errs.append(f"HOLD 규칙 {k}")
            elif len(hr) > 30:
                errs.append(f"hold_reason 길이 {k}")
        else:
            errs.append(f"status {k}")
    for m in r.get("summary", []):
        if not 0 <= m["valid_count"] <= m["total_count"]:
            errs.append(f"summary 개수 {m.get('signal_type')}")
    return errs
