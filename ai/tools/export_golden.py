"""정답지(골든 데이터) 추출: 휴대폰 분석 시험판에서 C#으로 옮긴 계산이 맞는지 확인하는 기준값.

하는 일 (영상마다)
  1) 분석 엔진(ai/engine/analyze.py)과 같은 순서로 계산하면서 단계별 중간값을 파일로 남긴다.
     엔진 코드는 고치지 않고, 엔진 함수를 그대로 불러 쓴다.
  2) 엔진의 analyze()도 그대로 실행해서, 1)의 결과와 한 자리도 다르지 않은지 스스로 확인한다.
  3) 영상·얼굴 이미지는 남기지 않는다. 숫자(평균 색, 신호, 결과)만 남긴다.

실행 (Colab "영상 분석 서버" 노트북의 1번 준비 셀을 먼저 실행한 뒤 새 셀에서)
  !python /content/WaveEye/ai/tools/export_golden.py --out /content/golden --zip a.mp4 b.mp4 c.mp4

  기기 이름·기준 심박수(스마트워치 등)를 함께 남기려면 --info 로 CSV를 준다:
    file,device,reference_hr,note
    a.mp4,samsung SM-S948N,72,밝은 곳 정면
    b.mp4,samsung SM-F711N,,30fps 기기

  rPPG-Toolbox가 /content/rPPG-Toolbox 가 아니면 --toolbox <경로>.

출력
  <out>/README.md               만든 방법·버전·파일 설명·자체 확인 결과
  <out>/v01/meta.json           fps, 프레임 수, 얼굴·가슴 상자, 실제 설정값, 계산 상수, 기기
  <out>/v01/rgb.csv             프레임마다 얼굴 평균 RGB (POS에 실제로 들어간 값)
  <out>/v01/face_checks.csv     얼굴 검출을 한 프레임과 결과 (구간별 얼굴 인식률 계산용)
  <out>/v01/hr_segments.json    HR 구간별 결과 (반올림 전 bpm, peak_ratio, 판정, 이유)
  <out>/v01/hr_seg0.csv ...     HR 구간별 단계 신호: POS 원신호 → 추세 제거 → POS 필터 → 추정 필터
  <out>/v01/rr_flow.csv         가슴 세로 움직임(optical flow 중앙값), 프레임 k와 k+1 사이
  <out>/v01/rr_segments.json    RR 구간별 결과
  <out>/v01/rr_seg0.csv ...     RR 구간별 단계 신호: 입력 → 추정 필터
  <out>/v01/result.json         엔진 analyze() 결과 그대로
"""
import argparse
import ast
import csv
import hashlib
import json
import math
import os
import platform
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
AI_DIR = os.path.dirname(HERE)
WORKER_FILE = os.path.join(AI_DIR, "worker", "worker.py")


# ---------- 준비 ----------
def read_segment_config():
    """분석 서버(worker.py)의 구간 설정을 파일에서 그대로 읽는다(import하지 않음 → DB 연결 등 부작용 없음).
    정답지가 실제 분석 서버와 같은 설정으로 만들어지게 하려는 것이다."""
    with open(WORKER_FILE, encoding="utf-8") as f:
        tree = ast.parse(f.read())
    for node in tree.body:
        if isinstance(node, ast.Assign) and any(getattr(t, "id", None) == "SEGMENT_CONFIG" for t in node.targets):
            return ast.literal_eval(node.value)
    sys.exit(f"{WORKER_FILE}에서 SEGMENT_CONFIG를 찾지 못했습니다.")


def load_engine(toolbox):
    if toolbox and toolbox not in sys.path:
        sys.path.insert(0, toolbox)
    if AI_DIR not in sys.path:
        sys.path.insert(0, AI_DIR)
    import cv2
    if not hasattr(cv2, "CascadeClassifier"):
        sys.exit(f"OpenCV {cv2.__version__}에는 얼굴 검출기가 없습니다. 4.x로 바꾸세요: pip install \"opencv-python-headless<5\"")
    from engine import analyze as engine
    from unsupervised_methods.methods import POS_WANG as pos_module
    from unsupervised_methods import utils as toolbox_utils
    return engine, pos_module, toolbox_utils


def git_hash(path):
    try:
        return subprocess.check_output(["git", "-C", path, "rev-parse", "--short", "HEAD"],
                                       text=True, stderr=subprocess.DEVNULL).strip()
    except Exception:
        return "unknown"


def sha256_12(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()[:12]


def read_info(path):
    if not path:
        return {}
    with open(path, encoding="utf-8-sig", newline="") as f:
        return {os.path.basename(r["file"].strip()): r for r in csv.DictReader(f) if r.get("file")}


# ---------- 숫자 쓰기 ----------
def num(x):
    """반올림 없이 그대로 다시 읽을 수 있는 가장 짧은 표기(파이썬 repr). None/NaN은 빈칸."""
    if x is None:
        return ""
    x = float(x)
    return "" if not math.isfinite(x) else repr(x)


def jnum(x):
    if x is None:
        return None
    x = float(x)
    return x if math.isfinite(x) else None


def write_csv(path, header, rows):
    with open(path, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(header)
        w.writerows(rows)


def write_json(path, data):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write("\n")


# ---------- 단계별 계산 (엔진·Toolbox와 같은 순서, 끝에서 원래 함수 결과와 비교) ----------
def pos_stages(np, utils, rgb, fps):
    """rPPG-Toolbox POS_WANG을 단계별로: 원신호 H → 추세 제거(detrend, λ=100) → 1차 대역 필터(0.75~3Hz).
    코드는 POS_WANG.py와 같다(창 1.6초, 창 [m, n)은 n번째 프레임을 포함하지 않는 것까지 그대로)."""
    win_sec = 1.6
    n_frames = rgb.shape[0]
    h_raw = np.zeros((1, n_frames))
    l = math.ceil(win_sec * fps)
    for n in range(n_frames):
        m = n - l
        if m >= 0:
            cn = np.true_divide(rgb[m:n, :], np.mean(rgb[m:n, :], axis=0))
            cn = np.asmatrix(cn).H
            s = np.matmul(np.array([[0, 1, -1], [-2, 1, 1]]), cn)
            h = s[0, :] + (np.std(s[0, :]) / np.std(s[1, :])) * s[1, :]
            mean_h = np.mean(h)
            for k in range(h.shape[1]):
                h[0, k] = h[0, k] - mean_h
            h_raw[0, m:n] = h_raw[0, m:n] + (h[0])
    detrended = utils.detrend(np.asmatrix(h_raw).H, 100)
    detrended = np.asarray(np.transpose(detrended))[0]
    from scipy import signal
    b, a = signal.butter(1, [0.75 / fps * 2, 3 / fps * 2], btype="bandpass")
    bvp = signal.filtfilt(b, a, detrended.astype(np.double))
    return {"raw": h_raw[0].copy(), "detrended": detrended, "bvp": bvp,
            "window_frames": l, "filter_b": b.tolist(), "filter_a": a.tolist()}


def estimate_stages(np, sig, fs, p):
    """엔진 _estimate를 단계별로: 평균 빼기 → 3차 대역 필터(filtfilt) → periodogram(nfft=16384) → 대역 안 최고점."""
    from scipy.signal import butter, filtfilt, periodogram
    arr = np.asarray(sig, dtype=np.float64).flatten()
    lo, hi = p["band"]
    b, a = butter(3, [lo / (fs / 2), hi / (fs / 2)], btype="band")
    centered = arr - np.mean(arr)
    filtered = filtfilt(b, a, centered)
    f, pw = periodogram(filtered, fs=fs, nfft=16384)
    m = (f >= lo) & (f <= hi)
    fm, pm = f[m], pw[m]
    out = {"filtered": filtered, "filter_b": b.tolist(), "filter_a": a.tolist(),
           "peak_freq_hz": None, "bpm": None, "peak_ratio": 0.0,
           "band_power_sum": float(pm.sum()), "freq_resolution_hz": float(f[1] - f[0]) if len(f) > 1 else None}
    if pm.sum() <= 0:
        return out
    # engine-0.2(PR #28): 힘을 주파수^peak_weight로 나눈 뒤 최고점·비율을 계산한다(설정에 없으면 0 → 그대로)
    pm = pm / np.maximum(fm, 1e-9) ** p.get("peak_weight", 0.0)
    fpk = fm[int(np.argmax(pm))]
    out["peak_freq_hz"] = float(fpk)
    out["bpm"] = float(fpk * 60.0)
    out["peak_ratio"] = float(pm[np.abs(fm - fpk) <= p["peak_width"]].sum() / pm.sum())
    return out


# ---------- 영상 1개 ----------
def export_video(engine, pos_module, utils, np, path, out_dir, cfg, info_row, checks):
    """checks: 자체 확인 결과를 쌓는 목록 (문장, 통과 여부)"""
    os.makedirs(out_dir, exist_ok=True)
    meta = {
        "source_sha256_12": sha256_12(path),
        "device": (info_row or {}).get("device") or None,
        "reference_hr": jnum((info_row or {}).get("reference_hr") or None),
        "note": (info_row or {}).get("note") or None,
        "config": cfg,
        "constants": {
            "face_crop_resize": [72, 72],
            "face_color_order": "RGB",
            "rgb_mean_dtype": "float32 (POS_WANG이 face.astype(np.float32)로 계산)",
            "pos_window_sec": 1.6,
            "pos_window_rule": "l = ceil(1.6 * fps), 프레임 n에서 창 [n-l, n) (n 미포함)",
            "detrend_lambda": 100,
            "pos_filter": "butter 1차 bandpass 0.75~3.0 Hz, filtfilt",
            "estimate_filter": "butter 3차 bandpass (hr.band / rr.band), filtfilt, 입력에서 평균을 먼저 뺌",
            "periodogram": "scipy.signal.periodogram(nfft=16384, window=boxcar, detrend=constant, scaling=density)",
            "peak_weighting": "대역 안 힘을 max(f, 1e-9)^peak_weight로 나눈 뒤 최고점·peak_ratio 계산 (config의 hr/rr peak_weight, 없으면 0)",
            "band_power_sum": "가중 전 대역 안 힘의 합",
            "chest_resize_gray": [96, 48],
            "chest_flow": "cv2.calcOpticalFlowFarneback(prev, curr, None, 0.5, 3, 15, 3, 5, 1.2, 0) 세로 성분 중앙값",
            "segment_frames": "i0 = round(start*fps), i1 = min(round(end*fps), n_used)",
            "rr_segment_input": "rr_flow[i0 : max(i0+1, i1-1)]",
            "summary_mean": "VALID 구간 value(소수 1자리 반올림 후)의 평균을 다시 소수 1자리 반올림",
        },
    }

    # 1) 영상 읽기·얼굴 찾기 (엔진 함수 그대로)
    info = engine._scan(path, cfg["face_check_every"])
    error = None
    if info is None or not info["fps"] or not np.isfinite(info["fps"]) or info["n_frames"] < 2:
        error = "VIDEO_UNREADABLE"
    else:
        fps, n, W, H = info["fps"], info["n_frames"], info["W"], info["H"]
        dur = n / fps
        meta.update({"fps": fps, "n_frames": n, "width": W, "height": H, "duration_sec": dur})
        write_csv(os.path.join(out_dir, "face_checks.csv"), ["frame", "detected"],
                  [[i, 1 if ok else 0] for (i, ok) in info["checks"]])
        if dur < cfg["min_seg_sec"]:
            error = "VIDEO_TOO_SHORT"
        elif not info["boxes"]:
            error = "NO_FACE"

    # 엔진 결과 그대로 (비교 기준)
    result = engine.analyze(path, config=cfg)
    write_json(os.path.join(out_dir, "result.json"), result)

    if error:
        meta["error_code"] = error
        write_json(os.path.join(out_dir, "meta.json"), meta)
        checks.append((f"{os.path.basename(out_dir)}: 엔진도 같은 실패 코드({error})", result.get("error_code") == error))
        return meta, result

    face_box = engine._clip_box(np.median(np.array(info["boxes"]), axis=0), W, H)
    chest_box = engine._chest_box(face_box, W, H)
    face, chest = engine._extract(path, face_box, chest_box)
    n_used = min(n, len(face))
    meta.update({"n_used": n_used, "face_box_xywh": list(face_box),
                 "chest_box_xywh": list(chest_box) if chest_box is not None else None,
                 "face_checks": {"checked": len(info["checks"]), "detected": int(sum(ok for _, ok in info["checks"]))}})

    # 2) 프레임마다 얼굴 평균 RGB (POS_WANG 안의 _process_video와 같은 계산, 같은 float32)
    rgb_all = pos_module._process_video(face[:n_used].astype(np.float32))
    write_csv(os.path.join(out_dir, "rgb.csv"), ["frame", "t_sec", "r", "g", "b"],
              [[i, num(i / fps), num(c[0]), num(c[1]), num(c[2])] for i, c in enumerate(rgb_all)])

    # 3) 가슴 움직임 신호 (엔진 함수 그대로)
    flow = engine._chest_signal(chest) if chest_box is not None and len(chest) > 1 else None
    if flow is not None:
        write_csv(os.path.join(out_dir, "rr_flow.csv"), ["frame", "flow"], [[i, num(v)] for i, v in enumerate(flow)])

    # 4) 구간별 계산 (엔진 analyze()의 반복문과 같은 순서·같은 경계)
    starts, s = [], 0.0
    while s + cfg["min_seg_sec"] <= dur + 1e-9:
        starts.append(s)
        s += cfg["hop_sec"]

    hr_segs, rr_segs, mine = [], [], []
    for k, s in enumerate(starts):
        e = min(s + cfg["win_sec"], dur)
        i0, i1 = int(round(s * fps)), min(int(round(e * fps)), n_used)
        rate_list = [ok for (i, ok) in info["checks"] if i0 <= i < i1]
        det_rate = float(np.mean(rate_list)) if rate_list else 0.0
        base = {"index": k, "start_sec": s, "end_sec": e, "start_ms": int(round(s * 1000)), "end_ms": int(round(e * 1000)),
                "i0": i0, "i1": i1, "face_det_rate": det_rate}

        # HR
        hr = dict(base)
        if det_rate < cfg["face_det_ok_min"]:
            hr.update({"status": "HOLD", "hold_reason": "ROI_LOST", "bpm_raw": None, "value": None})
        else:
            try:
                seg_rgb = rgb_all[i0:i1]
                same_rgb = np.array_equal(pos_module._process_video(face[i0:i1].astype(np.float32)), seg_rgb)
                st = pos_stages(np, utils, seg_rgb, fps)
                bvp_engine = pos_module.POS_WANG(face[i0:i1].astype(np.float32), fps)
                est = estimate_stages(np, st["bvp"], fps, cfg["hr"])
                bpm_e, ratio_e = engine._estimate(bvp_engine, fps, cfg["hr"])
                status, reason = engine._judge(est["bpm"], est["peak_ratio"], cfg["hr"])
                hr.update({"status": status, "hold_reason": reason, "bpm_raw": est["bpm"],
                           "value": round(est["bpm"], 1) if status == "VALID" else None,
                           "peak_freq_hz": est["peak_freq_hz"], "peak_ratio": est["peak_ratio"],
                           "band_power_sum": est["band_power_sum"], "freq_resolution_hz": est["freq_resolution_hz"],
                           "pos_window_frames": st["window_frames"],
                           "pos_filter_b": st["filter_b"], "pos_filter_a": st["filter_a"],
                           "estimate_filter_b": est["filter_b"], "estimate_filter_a": est["filter_a"],
                           "csv": f"hr_seg{k}.csv"})
                write_csv(os.path.join(out_dir, f"hr_seg{k}.csv"),
                          ["frame", "pos_raw", "detrended", "bvp", "filtered"],
                          [[i0 + j, num(st["raw"][j]), num(st["detrended"][j]), num(st["bvp"][j]), num(est["filtered"][j])]
                           for j in range(len(st["bvp"]))])
                checks.append((f"{os.path.basename(out_dir)} HR 구간{k}: 구간 평균 색 = 전체 평균 색의 일부", bool(same_rgb)))
                checks.append((f"{os.path.basename(out_dir)} HR 구간{k}: POS 단계 계산 = POS_WANG 결과",
                               bool(np.array_equal(st["bvp"], bvp_engine))))
                checks.append((f"{os.path.basename(out_dir)} HR 구간{k}: bpm·peak_ratio = 엔진 _estimate",
                               est["bpm"] == bpm_e and est["peak_ratio"] == ratio_e))
            except Exception as ex:  # 엔진과 같이: 이 구간만 "계산 오류"로 두고 계속
                hr.update({"status": "HOLD", "hold_reason": "ANALYSIS_ERROR", "bpm_raw": None, "value": None, "error": repr(ex)})
        hr_segs.append(hr)
        mine.append(("HR", k, hr["status"], hr["hold_reason"], hr["value"]))

        # RR
        rr = dict(base)
        if flow is None or det_rate < cfg["face_det_ok_min"]:
            rr.update({"status": "HOLD", "hold_reason": "ROI_LOST", "bpm_raw": None, "value": None})
        else:
            try:
                j0, j1 = i0, max(i0 + 1, i1 - 1)
                seg = flow[j0:j1]
                est = estimate_stages(np, seg, fps, cfg["rr"])
                bpm_e, ratio_e = engine._estimate(seg, fps, cfg["rr"])
                status, reason = engine._judge(est["bpm"], est["peak_ratio"], cfg["rr"])
                rr.update({"status": status, "hold_reason": reason, "bpm_raw": est["bpm"],
                           "value": round(est["bpm"], 1) if status == "VALID" else None,
                           "flow_from": j0, "flow_to": j1,
                           "peak_freq_hz": est["peak_freq_hz"], "peak_ratio": est["peak_ratio"],
                           "band_power_sum": est["band_power_sum"], "freq_resolution_hz": est["freq_resolution_hz"],
                           "estimate_filter_b": est["filter_b"], "estimate_filter_a": est["filter_a"],
                           "csv": f"rr_seg{k}.csv"})
                write_csv(os.path.join(out_dir, f"rr_seg{k}.csv"), ["flow_index", "input", "filtered"],
                          [[j0 + j, num(seg[j]), num(est["filtered"][j])] for j in range(len(seg))])
                checks.append((f"{os.path.basename(out_dir)} RR 구간{k}: bpm·peak_ratio = 엔진 _estimate",
                               est["bpm"] == bpm_e and est["peak_ratio"] == ratio_e))
            except Exception as ex:
                rr.update({"status": "HOLD", "hold_reason": "ANALYSIS_ERROR", "bpm_raw": None, "value": None, "error": repr(ex)})
        rr_segs.append(rr)
        mine.append(("RR", k, rr["status"], rr["hold_reason"], rr["value"]))

    write_json(os.path.join(out_dir, "hr_segments.json"), hr_segs)
    write_json(os.path.join(out_dir, "rr_segments.json"), rr_segs)
    write_json(os.path.join(out_dir, "meta.json"), meta)

    # 5) 엔진 analyze() 결과와 비교 (판정·이유·저장되는 값이 모두 같아야 한다)
    engine_segs = [(x["signal_type"], x["status"], x["hold_reason"], x["value"]) for x in result.get("segments", [])]
    my_segs = [(t, st, rs, v) for (t, _, st, rs, v) in sorted(mine, key=lambda z: (z[1], z[0] != "HR"))]
    checks.append((f"{os.path.basename(out_dir)}: 구간 판정·값 = 엔진 analyze() 결과", engine_segs == my_segs))
    return meta, result


# ---------- README ----------
def write_readme(out, rows, checks, versions, cfg):
    ok_all = all(ok for _, ok in checks)
    lines = [
        "# WaveEye 정답지 (휴대폰 분석 시험판용)",
        "",
        "분석 엔진(`ai/engine/analyze.py`)이 계산하는 단계별 중간값입니다. C#으로 옮긴 계산이 같은 결과를 내는지 확인하는 기준으로 씁니다.",
        "영상·얼굴 이미지는 들어 있지 않습니다(숫자만).",
        "",
        "## 만든 환경",
        "",
        "| 항목 | 값 |",
        "|---|---|",
    ]
    lines += [f"| {k} | `{v}` |" for k, v in versions.items()]
    lines += [
        f"| 구간 설정 (worker.py SEGMENT_CONFIG) | `win_sec={cfg['win_sec']}, hop_sec={cfg['hop_sec']}, min_seg_sec={cfg['min_seg_sec']}` |",
        "",
        "## 영상 목록",
        "",
        "| 폴더 | 기기 | fps | 길이(초) | HR 유효 | RR 유효 | HR 평균 | RR 평균 | 기준 심박 | 메모 |",
        "|---|---|---|---|---|---|---|---|---|---|",
    ]
    for vid, meta, result in rows:
        summ = {x["signal_type"]: x for x in result.get("summary", [])}
        hr, rr = summ.get("HR", {}), summ.get("RR", {})
        lines.append("| {} | {} | {} | {} | {} | {} | {} | {} | {} | {} |".format(
            vid, meta.get("device") or "-",
            round(meta["fps"], 2) if meta.get("fps") else "-",
            round(meta["duration_sec"], 1) if meta.get("duration_sec") else "-",
            f"{hr.get('valid_count', 0)}/{hr.get('total_count', 0)}" if hr else meta.get("error_code", "-"),
            f"{rr.get('valid_count', 0)}/{rr.get('total_count', 0)}" if rr else "-",
            hr.get("mean_value") if hr.get("mean_value") is not None else "-",
            rr.get("mean_value") if rr.get("mean_value") is not None else "-",
            meta.get("reference_hr") if meta.get("reference_hr") is not None else "-",
            meta.get("note") or ""))
    lines += [
        "",
        "## 자체 확인",
        "",
        "단계별로 다시 계산한 값이 엔진 함수의 결과와 **완전히 같은지**(소수점 끝자리까지) 확인했습니다.",
        "",
        f"**결과: {'모두 통과' if ok_all else '일부 실패 — 아래 표 확인'}** ({sum(ok for _, ok in checks)}/{len(checks)})",
        "",
        "| 확인 | 결과 |",
        "|---|---|",
    ]
    lines += [f"| {name} | {'통과' if ok else '**실패**'} |" for name, ok in checks]
    lines += [
        "",
        "## 파일 설명 (영상 폴더마다)",
        "",
        "| 파일 | 내용 |",
        "|---|---|",
        "| `meta.json` | fps, 프레임 수(`n_frames`, 실제로 쓴 `n_used`), 크기, 길이, 얼굴·가슴 상자(x, y, w, h), 실제 설정값, 계산 상수(`constants`), 기기·기준 심박수 |",
        "| `rgb.csv` | `frame, t_sec, r, g, b`: 프레임마다 얼굴 평균 색. 얼굴 상자를 72×72로 줄인 뒤의 평균, RGB 순서, float32 정밀도. **C# 계산의 입력** |",
        "| `face_checks.csv` | `frame, detected`: 얼굴 검출을 한 프레임(`face_check_every`마다)과 결과. 구간의 얼굴 인식률 = 구간 [i0, i1) 안 detected 평균 |",
        "| `hr_segments.json` | HR 구간마다: 시간·프레임 경계, 얼굴 인식률, 반올림 전 bpm(`bpm_raw`), 최고점 주파수, peak_ratio, 판정, 이유, 저장 값(`value`, 소수 1자리), 필터 계수 |",
        "| `hr_segK.csv` | `frame, pos_raw, detrended, bvp, filtered`: POS 원신호 → 추세 제거(λ=100) → POS 1차 필터(=POS_WANG 출력) → 추정용 3차 필터(평균 뺀 뒤) |",
        "| `rr_flow.csv` | `frame, flow`: 프레임 k와 k+1 사이 가슴 세로 움직임 중앙값 (길이 = 프레임 수 - 1) |",
        "| `rr_segments.json` | RR 구간마다 결과 (`flow_from`~`flow_to`가 입력 범위) |",
        "| `rr_segK.csv` | `flow_index, input, filtered`: 추정 필터 전후 |",
        "| `result.json` | 엔진 `analyze()` 결과 그대로 (segments, summary, debug) |",
        "",
        "## C#으로 옮길 때 참고",
        "",
        "- 숫자는 반올림하지 않은 값입니다(파이썬 repr: 다시 읽으면 같은 값).",
        "- `rgb.csv`는 float32 값이고 그 뒤 계산은 float64가 섞입니다. C#에서 double로만 계산하면 아주 작은 차이(대략 1e-6 수준)가 날 수 있으므로 테스트는 허용 오차를 둡니다.",
        "- 추세 제거(detrend)는 엔진이 (프레임 수 × 프레임 수) 역행렬을 씁니다. 같은 식을 띠 행렬 풀이로 바꾸면 휴대폰에서 훨씬 빠르고 결과도 거의 같습니다.",
        "- 최고점 찾기는 periodogram(nfft=16384)의 대역 안 최댓값입니다. 주파수 간격은 `freq_resolution_hz`(= fps / 16384)입니다.",
    ]
    with open(os.path.join(out, "README.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    return ok_all


def main():
    ap = argparse.ArgumentParser(description="WaveEye 정답지(골든 데이터) 추출")
    ap.add_argument("videos", nargs="+", help="영상 파일들 (mp4/mov)")
    ap.add_argument("--out", required=True, help="결과 폴더 (없으면 만듦, 이미 있으면 덮어씀)")
    ap.add_argument("--info", help="file,device,reference_hr,note 열을 가진 CSV (선택)")
    ap.add_argument("--toolbox", default="/content/rPPG-Toolbox", help="rPPG-Toolbox 경로")
    ap.add_argument("--zip", action="store_true", help="결과 폴더를 <out>.zip으로도 묶기")
    args = ap.parse_args()

    for v in args.videos:
        if not os.path.isfile(v):
            sys.exit(f"영상 파일이 없습니다: {v}")

    engine, pos_module, utils = load_engine(args.toolbox)
    import numpy as np
    import scipy
    import cv2

    cfg = engine._merge(engine.DEFAULT_CONFIG, read_segment_config())
    versions = {
        "엔진 커밋 (WaveEye)": git_hash(AI_DIR),
        "rPPG-Toolbox 커밋": git_hash(args.toolbox),
        "Python": platform.python_version(),
        "NumPy": np.__version__,
        "SciPy": scipy.__version__,
        "OpenCV": cv2.__version__,
    }

    if os.path.isdir(args.out):
        shutil.rmtree(args.out)
    os.makedirs(args.out)
    info = read_info(args.info)

    rows, checks = [], []
    for idx, video in enumerate(args.videos, start=1):
        vid = f"v{idx:02d}"
        print(f"[{vid}] {os.path.basename(video)} 분석 중...", flush=True)
        meta, result = export_video(engine, pos_module, utils, np, video, os.path.join(args.out, vid),
                                    cfg, info.get(os.path.basename(video)), checks)
        rows.append((vid, meta, result))
        summ = {x["signal_type"]: x for x in result.get("summary", [])}
        if meta.get("error_code"):
            print(f"[{vid}] 분석 불가: {meta['error_code']}")
        else:
            print(f"[{vid}] fps {meta['fps']:.2f} · {meta['duration_sec']:.1f}초 · "
                  f"HR {summ['HR']['mean_value']} ({summ['HR']['valid_count']}/{summ['HR']['total_count']}) · "
                  f"RR {summ['RR']['mean_value']} ({summ['RR']['valid_count']}/{summ['RR']['total_count']})")

    ok_all = write_readme(args.out, rows, checks, versions, cfg)
    print(f"\n자체 확인: {sum(ok for _, ok in checks)}/{len(checks)} 통과" + ("" if ok_all else "  ← 실패 항목은 README.md 확인"))
    for name, ok in checks:
        if not ok:
            print(f"  실패: {name}")

    # 어느 폴더가 어느 영상인지는 화면에만 보여 준다(파일 이름에 이름·날짜 같은 개인 정보가 있을 수 있어 파일에는 남기지 않음)
    print("\n폴더 ↔ 영상")
    for idx, video in enumerate(args.videos, start=1):
        print(f"  v{idx:02d} = {os.path.basename(video)}")

    if args.zip:
        archive = shutil.make_archive(args.out.rstrip("/\\"), "zip", args.out)
        print(f"\n압축 파일: {archive}")
    sys.exit(0 if ok_all else 1)


if __name__ == "__main__":
    main()
