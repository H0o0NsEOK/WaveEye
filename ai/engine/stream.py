"""WaveEye 스트리밍 엔진 (초안 v0.1).

프레임을 하나씩 push(frame, t) 하면 1초마다 결과 dict 를 돌려준다.
 - HR : 최근 10초 창, 1초마다 갱신 (POS). 처음 10초는 "MEASURING".
 - RR : 10초부터 5초마다 갱신. 창은 10→15→20→30초로 늘어난다(30초에서 고정).
 - 얼굴 박스: 처음 lock_sec(5초) 동안 Haar 검출 → 중앙값으로 고정 (시뮬레이션에서 가장 좋았던 방식).
 - 안정도: 최근 5개 추정값의 퍼짐(max-min). VALID 판정은 쓰지 않는다.

analyze.py 의 _estimate / _judge / _chest_signal / _faces 가 있으면 그대로 쓰고,
없으면 같은 알고리즘의 내장 대체 함수를 쓴다.
"""
from collections import deque

import cv2
import numpy as np
from scipy.signal import butter, filtfilt, find_peaks, periodogram, sosfilt, sosfiltfilt

# ---- 설정 (analyze.DEFAULT_CONFIG 가 있으면 hr/rr 는 그것을 덮어쓴다) ----------------
CFG = {
    "proc_width": 640,        # 입력 프레임을 이 폭으로 줄여서 처리 (폭이 더 작으면 그대로)
    "lock_sec": 5.0,          # 얼굴 박스 고정까지 검출하는 시간
    "face_check_every": 5,    # 몇 프레임마다 얼굴 검출할지
    "hr_win_sec": 10.0,       # 심박 창
    "hr_update_sec": 1.0,
    # 첫 값 13초(팀 결정 11/19). 25초 시점에도 25초 창을 쓴다: 20초 창을 5초 밀어 쓸 때보다 오차가 작음
    # (VRWi 7명 평균 1.46 -> 0.93회/분, 30초 시점 0.75). 앱의 창 규칙도 같게 맞춰야 한다.
    "rr_wins_sec": [13.0, 15.0, 20.0, 25.0, 30.0],
    "rr_update_sec": 5.0,
    "hr_smooth_n": 5,         # 표시값 = 최근 N개 심박 추정값의 중앙값
    # 표시값 보호 (None = 끔). jump_bpm: 새 중앙값이 표시값과 이만큼 넘게 다르면 바로 바꾸지 않고,
    # 같은 방향으로 hold_sec 초 계속 유지될 때만 바꾼다. ratio_min: peak_ratio 가 이보다 낮은 순간의 값은 중앙값 계산에서 뺀다.
    # 11/27 엔진 전체 검증(저장된 얼굴 신호를 엔진에 그대로 넣음): ratio_min 0.3 은 UBFC 3.75 -> 3.75(변화 없음), 4TU 21개 5.93 -> 6.17(나빠짐, 값 표시 90%).
    # 영상별로는 좋아진 것(P2LC2, P3LC4)과 나빠진 것(P3LC3, P2LC1)이 섞여 있어 채택하지 않음. 그래서 기본은 끔(None).
    "hr_gate": {"jump_bpm": 15.0, "hold_sec": 5.0, "ratio_min": None},
    # 실시간 호흡은 움직임을 누적합(위치 신호)해서 쓴다. 누적합은 이미 저주파가 커지므로 peak_weight(주파수로 나눔)를
    # 또 걸면 대역 아래쪽 가장자리(분당 7~10)로 쏠린다. VRWi 4명(실제 앱 설정 0.12~0.5Hz, 8~28): 20초 오차 0.96 -> 0.36.
    # None 이면 cfg["rr"]["peak_weight"] 를 그대로 쓴다. 서버 최종 분석(누적하지 않은 신호)은 이 값과 무관.
    "rr_live_peak_weight": 0.0,
    "spread_n": 5,            # 퍼짐 계산에 쓰는 최근 추정값 개수
    "hr_spread_ok": 10.0,     # bpm. 최근 5개 심박 추정값의 최대-최소가 이 값 이하면 안정. 5→10: UBFC 6명에서 흔들림 표시 32%→18%, 틀린 창 잡는 비율 75%→57%
    "rr_spread_ok": 2.0,      # 회/분 (창 20초 이상에서만 의미)
    "counters": True,         # 심박/호흡 횟수 카운터 사용
    "waves": True,            # 화면에 그릴 파형 출력 (최근 구간, 단위 표준편차로 정규화)
    "wave_fs": 10,            # 파형 샘플링 (Hz)
    "hr_wave_sec": 6.0,       # 심박 파형 길이(초)
    "rr_wave_sec": 15.0,      # 호흡 파형 길이(초)
    # 심박 카운터: 박동 사이 최소 간격 = f x 박동 주기(스펙트럼 심박 기준). 고정 0.30초는 낮은 심박에서 2배로 세서 폐기.
    "beat": {"f": 0.7, "dist_min": 0.3, "dist_max": 1.2, "prom": 0.05, "lo": 0.7, "hi": 3.0},
    "breath": {"dist_s": 1.5, "prom": 0.3, "lo": 0.1, "hi": 0.7},     # 호흡 카운터 (VRWi 4명, 튜닝 효과 없어 기준값)
    # 심박 봉우리 선택: 가장 센 봉우리가 아니라, 최대의 frac 이상인 봉우리 중 가장 높은 주파수를 고른다.
    # 기본 꺼짐(None). UBFC 6명에서는 MAE 5.32 -> 4.42 로 좋았으나(UBFC 로 조정한 설정), 조정에 쓰지 않은 4TU 13개 영상에서
    # 오히려 나빠져서(앱 표시 기준 영상평균 9.69 -> 끄면 8.11; P2 9.7 -> 5.1, P3 18.0 -> 14.7, UBFC 3.36 -> 3.67) 끔.
    # 켜려면 {"frac": 0.7} 로 설정.
    "hr_pick": None,
    # 밝기 조건부 봉우리 선택(기본 켜짐): 얼굴이 충분히 밝을 때(얼굴 영역 평균 밝기 >= min_brightness, 0~255)만 위의 hr_pick 방식(frac)을 쓴다.
    # 어두우면 지금까지와 똑같이 가장 센 봉우리를 쓴다. hr_pick 이 이미 켜져 있으면 그쪽이 우선. None 이면 끔.
    # 근거(밝기 기준 110을 UBFC 30명 + 4TU 21개로 정하고, 새 UBFC 12명으로 확인): UBFC 42명 평균 3.69 -> 2.83, 4TU 21개 5.93 -> 5.92(어두운 영상은 변화 없음),
    # 자체 폰 영상 9개(밝기 142~170, 조정에 쓰지 않음) 25.3 -> 18.9, 나빠진 영상 없음. 한계: 폰의 어두운 장면은 아직 검증 못 함, 움직임·운동 직후는 여전히 크게 틀림.
    # 밝기는 얼굴 크롭 평균의 시간 상수 60초 이동평균(사용 중 조명이 바뀌어도 서서히 따라감).
    "hr_pick_bright": {"frac": 0.7, "min_brightness": 110.0},
    # 운동 직후 모드(기본 꺼짐 None): 사용자가 "방금 운동했다"를 직접 선택했을 때만 켠다(e.set_post_exercise(True)).
    # 스펙트럼 상위 5개 봉우리 중 floor(bpm) 미만을 빼고, 남은 것 중 가장 센 것의 frac 배 이상 중 가장 높은 것을 고른다(다 빠지면 원래 선택).
    # 이유: 운동 직후 영상에서 틀린 1등의 54%가 분당 50~70 구간에 정답과 무관하게 몰려 있었다(상관 +0.17, 호흡·움직임 추정).
    # 근거(MCD-rPPG 폰 영상, 정답=동기 PPG 심박): 개발용 20명 ±10이내 27%->51%, 하한을 고른 뒤 처음 쓰는 검증용 20명 42%->68%(오차 24.3->9.4),
    # 팀 운동 직후 3개 평균 오차 33.2->15.9. 하한 80/90/100 중 80이 이득 최대·손해 최소.
    # 위험(반드시 알 것): 가만히 있을 때 켜면 크게 나빠진다(검증용 운동 전 ±10이내 67%->28%, 팀 가만히 4개 평균오차 1.9->25.2). 심박 80 미만 값을 지운다.
    # 운동 직후라도 심박이 80 미만으로 내려간 구간은 못 맞춘다. 기본값은 반드시 꺼짐. 켜면 hr_pick_bright 보다 우선.
    "hr_post_exercise": None,           # 켤 때 값: {"floor": 80.0, "frac": 0.7}
    # 얼굴 박스 가장자리를 제외하는 비율 (0=전체, 0.15=중앙 70%, 기본). 머리카락·배경이 섞이는 것을 줄인다.
    # UBFC 6명 표시 오차 4.04 -> 3.40 (10bpm 초과 10% -> 7%), 4TU 21개 영상 평균 14.1 -> 11.7 (argmax 기준).
    # 약점: 4TU 고개 움직임 영상 1개(P1M2)는 나빠짐, 어두운 피부(P3)는 여전히 오차 큼.
    "roi_inner": 0.15,
    # 얼굴 박스 다시 잡기(심박용 얼굴 크롭만): every_frames 프레임마다 얼굴을 다시 검출해, 지금 박스 중심에서
    # 박스 너비의 dead 배 이상 벗어났을 때만 박스를 새 검출로 바꾼다. None 이면 끔. fixed_face_box 를 주면 쓰지 않는다.
    # 4TU 움직임 영상 3개 평균 21.2 -> 12.3 (P1M1 8.9->4.1, P1M3 21.4->4.2), 나머지 10개 영상은 변화 없음(얼굴이 안 움직이면 박스를 안 건드림).
    # 한계: P1M2(고개 돌림 등)는 33 -> 28 로 거의 그대로. 가슴 박스(호흡)는 처음 박스를 그대로 쓴다.
    "retrack": {"every_frames": 30, "dead": 0.15},
    # 심박 신호: POS 신호와 초록 채널 신호를 각각 대역통과·표준화해 더한다 (표시 심박 계산에만 사용, 파형·박동 카운터는 POS 그대로).
    # 어두운 피부에서 POS 는 빨강·파랑의 잡음을 키우고, 초록 채널만 쓰면 움직임·조명 변화에 약하다. 둘을 더하면 양쪽 장점을 가져온다.
    # 4TU 21개 영상 평균 10.52 -> 5.96 (P1 7.34->4.26, P2 11.36->6.03, P3 16.68->9.61), 선택에 쓰지 않은 8개 영상 10.85 -> 7.83,
    # UBFC 6명 3.67 -> 3.74 (사실상 같음). 한계: 아주 어두운 조명(P3LC1 5.2럭스+어두운 피부 18.9 -> 25.2), 큰 움직임(P1M3). False 면 기존 POS.
    "hr_fuse_green": True,
    "hr": {"band": [0.7, 3.0], "bpm_range": [40, 180], "peak_width": 0.15, "peak_ratio_min": 0.25},
    # RR 값은 실제 analyze.DEFAULT_CONFIG["rr"] 를 우선 사용 (아래 기본값은 앱 C# 설정과 같은 값: 대역 0.12~0.5Hz, 8~28, peak_weight 1.0)
    "rr": {"band": [0.12, 0.5], "bpm_range": [8, 28], "peak_width": 0.05, "peak_ratio_min": 0.25, "peak_weight": 1.0},
}


# ---- analyze.py 와 동일한 알고리즘 (대체용) --------------------------------------
def _estimate_fb(sig, fs, p):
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


def _pick_high_peak(sig, fs, p, frac):
    """스펙트럼에서 최대의 frac 이상인 봉우리 중 가장 높은 주파수(bpm). 봉우리가 없으면 None."""
    arr = np.asarray(sig, dtype=np.float64).flatten()
    lo, hi = p["band"]
    b, a = butter(3, [lo / (fs / 2), hi / (fs / 2)], btype="band")
    x = filtfilt(b, a, arr - np.mean(arr))
    f, pw = periodogram(x, fs=fs, nfft=16384)
    m = (f >= lo) & (f <= hi)
    fm, pm = f[m], pw[m]
    if pm.size < 3 or pm.max() <= 0:
        return None
    pk = [i for i in range(1, len(pm) - 1) if pm[i] > pm[i - 1] and pm[i] >= pm[i + 1] and pm[i] >= frac * pm.max()]
    return float(fm[max(pk)] * 60.0) if pk else None


def _pick_post_exercise(sig, fs, p, floor, frac, k=5):
    """운동 직후 모드: 상위 k개 봉우리 중 floor(bpm) 미만을 빼고, 남은 것 중 가장 센 것의 frac 이상인 봉우리 중 가장 높은 주파수(bpm).
    남는 봉우리가 없으면 None (호출한 쪽이 원래 선택을 쓴다)."""
    arr = np.asarray(sig, dtype=np.float64).flatten()
    lo, hi = p["band"]
    b, a = butter(3, [lo / (fs / 2), hi / (fs / 2)], btype="band")
    x = filtfilt(b, a, arr - np.mean(arr))
    f, pw = periodogram(x, fs=fs, nfft=16384)
    m = (f >= lo) & (f <= hi)
    fm, pm = f[m], pw[m]
    if pm.size < 3 or pm.max() <= 0:
        return None
    idx = [i for i in range(1, len(pm) - 1) if pm[i] > pm[i - 1] and pm[i] >= pm[i + 1]]
    idx.sort(key=lambda i: -pm[i])
    cand = [(float(fm[i] * 60.0), float(pm[i])) for i in idx[:k] if fm[i] * 60.0 >= floor]
    if not cand:
        return None
    mx = max(pw_ for _, pw_ in cand)
    return max(b_ for b_, pw_ in cand if pw_ >= frac * mx)


def _judge_fb(bpm, ratio, p):
    if bpm is None or not np.isfinite(bpm):
        return "HOLD", "ANALYSIS_ERROR"
    if ratio < p["peak_ratio_min"]:
        return "HOLD", "LOW_PERIODICITY"
    lo, hi = p["bpm_range"]
    if not (lo <= bpm <= hi):
        return "HOLD", "OUT_OF_RANGE"
    return "VALID", None


# 사용자에게 알릴 문제 코드. 여러 개가 겹치면 앞쪽(심각한 것)을 먼저 고른다 (안내 문구표 4장과 같은 순서).
ISSUE_ORDER = ["NO_FACE", "ANALYSIS_ERROR", "OUT_OF_RANGE", "LOW_PERIODICITY", "UNSTABLE"]


def _issue(bpm, why, stable, p):
    """이번 계산의 문제 코드. 없으면 None. (범위 밖을 리듬 약함보다 먼저 본다)"""
    if bpm is None or not np.isfinite(bpm):
        return "ANALYSIS_ERROR"
    lo, hi = p["bpm_range"]
    if not (lo <= bpm <= hi):
        return "OUT_OF_RANGE"
    if why == "LOW_PERIODICITY":
        return "LOW_PERIODICITY"
    if stable is False:
        return "UNSTABLE"
    return None


def _pos_fb(frames, fs):
    """POS (Wang 2017). frames: (N,H,W,3) RGB float. rPPG-Toolbox 가 없을 때만 사용."""
    n = frames.shape[0]
    rgb = frames.reshape(n, -1, 3).mean(axis=1)
    w = int(1.6 * fs)
    h = np.zeros(n)
    P = np.array([[0, 1, -1], [-2, 1, 1]], dtype=np.float64)
    for nn in range(w, n):
        m = nn - w
        c = rgb[m:nn].T
        cn = c / np.maximum(c.mean(axis=1, keepdims=True), 1e-9)
        s = P @ cn
        hh = s[0] + (np.std(s[0]) / max(np.std(s[1]), 1e-9)) * s[1]
        h[m:nn] += hh - hh.mean()
    return h


def _peak_idx(sig, fs, p, dist_s=None):
    """앞에서부터만 필터링(되감기 없음)한 신호의 피크 위치. 매초 전체를 다시 구하므로 앞 구간 결과는 거의 바뀌지 않는다."""
    x = np.asarray(sig, dtype=np.float64)
    if len(x) < 30:
        return np.array([], dtype=int)
    sos = butter(2, [p["lo"] / (fs / 2), p["hi"] / (fs / 2)], btype="band", output="sos")
    y = sosfilt(sos, x - np.mean(x))
    sd = np.std(y)
    if sd < 1e-9:
        return np.array([], dtype=int)
    d = p["dist_s"] if dist_s is None else dist_s
    pk, _ = find_peaks(y, distance=max(1, int(d * fs)), prominence=p["prom"] * sd)
    return pk


def _count_peaks(sig, fs, p, dist_s=None):
    return len(_peak_idx(sig, fs, p, dist_s))


def _wave_out(y, T, sec, out_fs, std_sec=10.0, causal_end=True):
    """필터링된 신호 y(시각 T)에서 마지막 sec 초를 out_fs 격자(0.1초의 배수)로 뽑아 표준편차 1 기준으로 정규화한다."""
    t_end = float(T[-1])
    lo = max(float(T[0]), t_end - sec)
    tq = np.arange(np.ceil(lo * out_fs), np.floor(t_end * out_fs) + 1) / out_fs
    if len(tq) < 2:
        return None
    m = T >= t_end - std_sec
    sd = float(np.std(y[m])) if m.sum() > 3 else float(np.std(y))
    v = np.clip(np.interp(tq, T, y) / max(sd, 1e-9), -3.0, 3.0)
    return {"fs": out_fs, "t_end": round(float(tq[-1]), 2), "v": [round(float(x), 2) for x in v]}


def _flow_step_fb(prev, cur):
    """연속한 두 가슴 프레임(흑백) 사이 세로 광류의 중앙값."""
    flow = cv2.calcOpticalFlowFarneback(prev, cur, None, 0.5, 3, 15, 3, 5, 1.2, 0)
    return float(np.median(flow[..., 1]))


def _chest_box_fb(face, W, H):
    x, y, w, h = face
    y1, y2 = int(y + h), min(H, int(y + h * 2.2))
    m = int(w * 0.2)
    x1, x2 = max(0, int(x - m)), min(W, int(x + w + m))
    if y2 - y1 < int(h * 0.4) or x2 - x1 < 20:
        return None
    return (x1, y1, x2 - x1, y2 - y1)


def _clip(b, W, H):
    x, y, w, h = b
    x0, y0 = max(0, int(round(x))), max(0, int(round(y)))
    x1, y1 = min(W, int(round(x + w))), min(H, int(round(y + h)))
    return (x0, y0, x1 - x0, y1 - y0)


class HrDisplay:
    """화면에 보일 심박 값을 만든다: (선택) 낮은 신뢰도 제외 -> 최근 N개 중앙값 -> (선택) 점프 제한.
    update(sec, bpm_raw, ratio) -> dict(bpm, med, held, excluded). 앱(C#)에 옮길 때 이 클래스와 같은 규칙을 쓴다."""
    def __init__(self, smooth_n=5, jump_bpm=None, hold_sec=5.0, ratio_min=None):
        self.n, self.jump, self.hold, self.rmin = smooth_n, jump_bpm, hold_sec, ratio_min
        self.hist, self.shown = [], None
        self.pend_dir, self.pend_since = 0, None

    def update(self, sec, bpm, ratio):
        excluded = self.rmin is not None and ratio is not None and ratio < self.rmin
        if not excluded:
            self.hist.append(float(bpm))
        if not self.hist:
            return {"bpm": None, "med": None, "held": False, "excluded": excluded}
        med = float(np.median(self.hist[-self.n:]))
        held = False
        if self.shown is None or self.jump is None or abs(med - self.shown) <= self.jump:
            self.shown = med; self.pend_dir, self.pend_since = 0, None
        else:
            d = 1 if med > self.shown else -1
            if d != self.pend_dir:
                self.pend_dir, self.pend_since = d, sec
            if sec - self.pend_since >= self.hold:
                self.shown = med; self.pend_dir, self.pend_since = 0, None
            else:
                held = True
        return {"bpm": self.shown, "med": med, "held": held, "excluded": excluded}


class StreamEngine:
    def __init__(self, cfg=None, analyze_module=None, pos_fn=None, fixed_face_box=None):
        """
        analyze_module : ai/engine/analyze.py 를 import 한 모듈 (선택). 있으면 그 함수 사용.
        pos_fn         : POS_WANG(frames_float32, fps) -> bvp. 없으면 내장 POS.
        fixed_face_box : (x,y,w,h) 를 주면 검출 없이 바로 고정 (테스트용, 처리 폭 기준 좌표).
        """
        self.cfg = {**CFG, **(cfg or {})}
        Am = analyze_module
        if Am is not None and hasattr(Am, "DEFAULT_CONFIG"):
            for k in ("hr", "rr"):
                if k in Am.DEFAULT_CONFIG:
                    self.cfg[k] = {**self.cfg[k], **Am.DEFAULT_CONFIG[k]}
        self._est = getattr(Am, "_estimate", _estimate_fb)
        self._jdg = getattr(Am, "_judge", _judge_fb)
        self._pos = pos_fn or _pos_fb
        self._fixed = fixed_face_box
        self._cascade = None
        self.reset()

    # ------------------------------------------------------------------ 상태
    def set_post_exercise(self, on=True, floor=80.0, frac=0.7):
        """운동 직후 모드를 켜고 끈다(사용자가 선택했을 때만 켠다). 켜진 뒤 다음 심박 계산부터 적용된다. 끄면 원래 선택(hr_pick_bright 등)으로 돌아간다."""
        self.cfg["hr_post_exercise"] = {"floor": float(floor), "frac": float(frac)} if on else None

    def reset(self):
        self.t0 = None
        self.state = "LOCKING"          # LOCKING -> RUNNING (또는 NO_FACE)
        self.face_box = None
        self.chest_box = None
        self.boxes = []
        self.lock_buf = []              # 고정 전 프레임: (t, 축소 프레임)
        self.n_frames = 0
        self.T = deque()                # 시각
        self.FACE = deque()             # 72x72 RGB
        self.FLOW = deque()             # 프레임 사이 세로 광류 중앙값 (T 와 같은 길이, 첫 값 0)
        self._prev_chest = None
        self._bright, self._bright_t = None, None   # 얼굴 평균 밝기(이동평균)와 그 시각
        self._rt_n = 0
        self._flushing = False
        self._next_emit = 1.0
        self._next_rr = None
        self.hr_hist, self.rr_hist = [], []
        self.issue_last = {"hr": None, "rr": None}       # 가장 최근 문제 코드
        self.issue_counts = {"hr": {}, "rr": {}}         # 측정 중 문제가 나온 초 수 (로그·분석용)
        g = self.cfg.get("hr_gate") or {}
        self.hr_disp = HrDisplay(self.cfg["hr_smooth_n"], g.get("jump_bpm"), g.get("hold_sec", 5.0), g.get("ratio_min"))
        self.hr_all = []
        self.rr_last = None
        self.run_start = None           # 박스 고정된 시점의 t (측정 시작)
        self.nominal_fs = None
        self._all_face, self._all_flow, self._all_t = [], [], []   # 측정 시작부터 전부 (카운터용, 측정은 60초 안쪽 가정)
        self.beats, self.breaths = 0, 0
        self._beat_from_t = None

    # ------------------------------------------------------------------ 입력
    def push(self, frame_bgr, t):
        """프레임 1장 입력. t: 초 단위 시각(단조 증가). 1초가 지났으면 결과 dict 리스트를 반환."""
        if self.t0 is None:
            self.t0 = t
        t = t - self.t0
        f = self._shrink(frame_bgr)
        self.n_frames += 1
        out = []

        if self.state == "RUNNING":
            self._ingest(f, t)
        else:
            self._lock_step(f, t)

        while t + 1e-9 >= self._next_emit:
            out.append(self._emit(self._next_emit, t))
            self._next_emit += self.cfg["hr_update_sec"]
        return out

    def _note_issue(self, ev):
        """이번 초의 문제 코드를 기록한다 (마지막 값, 초 단위 횟수)."""
        for k in ("hr", "rr"):
            iss = (ev.get(k) or {}).get("issue")
            self.issue_last[k] = iss
            if iss:
                self.issue_counts[k][iss] = self.issue_counts[k].get(iss, 0) + 1

    def finish(self):
        """측정 종료 시 요약 (잠정: HR = 10초 이후 추정값의 중앙값, RR = 마지막 값)."""
        hr = float(np.median(self.hr_all)) if self.hr_all else None   # 잠정: 10초 이후 원시 추정값의 중앙값
        return {"hr_bpm": None if hr is None else round(hr, 1),
                "rr_per_min": None if self.rr_last is None else round(self.rr_last["value"], 1),
                "rr_window_sec": None if self.rr_last is None else self.rr_last["win"],
                "issues": self._final_issues(),
                "face_box": self.face_box, "frames": self.n_frames,
                "wave": self._final_waves()}

    def _final_issues(self):
        """결과 화면용: main = 마지막 상태에서 가장 심각한 문제 하나(없으면 None). counts 는 초 단위 횟수(로그·분석용)."""
        last = [v for v in self.issue_last.values() if v]
        main = min(last, key=ISSUE_ORDER.index) if last else None
        return {"main": main, "last": dict(self.issue_last), "counts": {k: dict(v) for k, v in self.issue_counts.items()}}

    # ------------------------------------------------------------------ 내부
    def _shrink(self, f):
        W = f.shape[1]
        pw = self.cfg["proc_width"]
        if W > pw:
            s = pw / W
            f = cv2.resize(f, (pw, int(round(f.shape[0] * s))), interpolation=cv2.INTER_AREA)
        return f

    def _detect(self, f):
        if self._cascade is None:
            self._cascade = cv2.CascadeClassifier(cv2.data.haarcascades + "haarcascade_frontalface_default.xml")
            if self._cascade.empty():
                raise RuntimeError("Haar 얼굴 검출 파일을 찾지 못했습니다 (cv2.data.haarcascades). opencv-python 4.x 필요")
        g = cv2.cvtColor(f, cv2.COLOR_BGR2GRAY)
        det = self._cascade.detectMultiScale(g, 1.1, 5, minSize=(60, 60))
        if len(det) == 0:
            det = self._cascade.detectMultiScale(cv2.equalizeHist(g), 1.1, 5, minSize=(60, 60))
        if len(det) == 0:
            return None
        return max(det, key=lambda b: b[2] * b[3])

    def _lock_step(self, f, t):
        if self._fixed is not None:
            self._set_box(self._fixed, f.shape[1], f.shape[0])
            self.state, self.run_start = "RUNNING", t
            self._ingest(f, t)
            return
        self.lock_buf.append((t, f))
        if self.n_frames % self.cfg["face_check_every"] == 0:
            b = self._detect(f)
            if b is not None:
                self.boxes.append(list(map(float, b)))
        if t >= self.cfg["lock_sec"]:
            if self.boxes:
                H, W = f.shape[:2]
                self._set_box(np.median(np.array(self.boxes), axis=0), W, H)
                self._flush_lock(t)
            else:
                self.state = "NO_FACE"      # 계속 시도 (lock_buf 는 최근 lock_sec 만 유지)
                while self.lock_buf and self.lock_buf[0][0] < t - self.cfg["lock_sec"]:
                    self.lock_buf.pop(0)

    def _set_box(self, b, W, H):
        self.face_box = _clip(b, W, H)
        self.chest_box = _chest_box_fb(self.face_box, W, H)

    def _flush_lock(self, t):
        """고정 전에 쌓아 둔 프레임(현재 프레임 포함)을 새 박스로 처리한다."""
        self.state = "RUNNING"
        buf, self.lock_buf = self.lock_buf, []
        self.run_start = buf[0][0] if buf else t
        self._flushing = True               # 고정 전에 쌓아 둔 프레임은 새 박스로만 처리(다시 잡기 없음)
        for (tt, ff) in buf:
            self._ingest(ff, tt)
        self._flushing = False

    def _retrack(self, f):
        """얼굴을 다시 검출해 크게 벗어났을 때만 심박용 얼굴 박스를 바꾼다 (가슴 박스는 그대로)."""
        rt = self.cfg.get("retrack")
        if not rt or self._fixed is not None or self._flushing:
            return
        self._rt_n += 1
        if self._rt_n % rt["every_frames"] != 0:
            return
        d = self._detect(f)
        if d is None:
            return
        x, y, w, h = self.face_box
        shift = float(np.hypot(d[0] + d[2] / 2 - (x + w / 2), d[1] + d[3] / 2 - (y + h / 2)) / max(w, 1))
        if shift >= rt["dead"]:
            self.face_box = _clip(d, f.shape[1], f.shape[0])

    def _ingest(self, f, t):
        self._retrack(f)
        fx, fy, fw, fh = self.face_box
        m = self.cfg.get("roi_inner", 0.0)  # 0=박스 전체, 0.15=가장자리 15%씩 제외(중앙 70%)
        ix, iy = int(fw * m), int(fh * m)
        face = cv2.cvtColor(cv2.resize(f[fy + iy:fy + fh - iy, fx + ix:fx + fw - ix], (72, 72)), cv2.COLOR_BGR2RGB)
        step = 0.0
        if self.chest_box is not None:
            cx, cy, cw, ch = self.chest_box
            g = cv2.resize(cv2.cvtColor(f[cy:cy + ch, cx:cx + cw], cv2.COLOR_BGR2GRAY), (96, 48))
            if self._prev_chest is not None:
                step = _flow_step_fb(self._prev_chest, g)
            self._prev_chest = g
        b = float(face.mean())
        if self._bright is None:
            self._bright = b
        else:
            self._bright += (b - self._bright) * min(1.0, max(t - self._bright_t, 0.0) / 60.0)
        self._bright_t = t
        self.T.append(t)
        self.FACE.append(face)
        self.FLOW.append(step)
        if self.cfg["counters"] or self.cfg["waves"]:
            self._all_face.append(face); self._all_flow.append(step); self._all_t.append(t)
        keep = max(self.cfg["rr_wins_sec"]) + 2.0
        while self.T and self.T[0] < t - keep:
            self.T.popleft(); self.FACE.popleft(); self.FLOW.popleft()

    def _window(self, sec):
        """최근 sec 초 구간의 (face, flow_step, fps)."""
        T = np.asarray(self.T)
        if len(T) < 3:
            return None
        i0 = int(np.searchsorted(T, T[-1] - sec))
        n = len(T) - i0
        if n < 3:
            return None
        fps = (n - 1) / max(T[-1] - T[i0], 1e-6)
        return i0, fps

    def _fuse_green(self, bvp, face, fps):
        """POS 신호(bvp)와 얼굴 평균 초록 채널을 각각 대역통과·표준화해 더한다."""
        lo, hi = self.cfg["hr"]["band"]
        n = face.shape[0]
        g = face.reshape(n, -1, 3).mean(axis=1)[:, 1]
        g = g / max(float(g.mean()), 1e-9) - 1.0
        b, a = butter(3, [lo / (fps / 2), hi / (fps / 2)], btype="band")
        def z(x):
            x = filtfilt(b, a, np.asarray(x, dtype=np.float64))
            return (x - x.mean()) / max(float(x.std()), 1e-9)
        return z(bvp) + z(g)

    def _estimate_hr(self):
        w = self._window(self.cfg["hr_win_sec"])
        if w is None:
            return None
        i0, fps = w
        face = np.asarray(list(self.FACE)[i0:], dtype=np.float32)
        bvp = self._pos(face, fps)
        if self.cfg.get("hr_fuse_green"):
            bvp = self._fuse_green(bvp, face, fps)
        bpm, ratio = self._est(bvp, fps, self.cfg["hr"])
        pe = self.cfg.get("hr_post_exercise")
        if pe and bpm is not None and np.isfinite(bpm):
            hb = _pick_post_exercise(bvp, fps, self.cfg["hr"], pe["floor"], pe["frac"])
            if hb is not None:
                bpm = hb                 # 운동 직후 모드가 우선. 주기성(ratio) 판단은 가장 센 봉우리 기준 그대로 둔다
        else:
            pick = self.cfg.get("hr_pick")
            pb = self.cfg.get("hr_pick_bright")
            if not pick and pb and self._bright is not None and self._bright >= pb["min_brightness"]:
                pick = {"frac": pb["frac"]}
            if pick and bpm is not None and np.isfinite(bpm):
                hb = _pick_high_peak(bvp, fps, self.cfg["hr"], pick["frac"])
                if hb is not None:
                    bpm = hb                 # 주기성(ratio) 판단은 가장 센 봉우리 기준 그대로 둔다
        st, why = self._jdg(bpm, ratio, self.cfg["hr"])
        return {"bpm": bpm, "ratio": ratio, "status": st, "why": why}

    def _estimate_rr(self, sec):
        w = self._window(sec)
        if w is None:
            return None
        i0, fps = w
        flow = np.asarray(list(self.FLOW)[i0 + 1:], dtype=np.float64)   # 첫 값(0)은 제외
        sig = np.cumsum(flow)           # 세로 이동량 누적 → 가슴 위치 신호
        p = dict(self.cfg["rr"])
        if self.cfg.get("rr_live_peak_weight") is not None:
            p["peak_weight"] = self.cfg["rr_live_peak_weight"]       # 누적합 신호용 (위 설정 설명 참고)
        bpm, ratio = self._est(sig, fps, p)
        st, why = self._jdg(bpm, ratio, p)
        return {"bpm": bpm, "ratio": ratio, "status": st, "why": why}

    def _update_signals(self, ev):
        """측정 시작부터의 신호로 카운터와 파형을 갱신한다 (매초 처음부터 다시 계산)."""
        n = len(self._all_t)
        if n < 30:
            return
        T = np.asarray(self._all_t)
        fs = (n - 1) / max(T[-1] - T[0], 1e-6)
        c = self.cfg
        need_bvp = c["waves"] or (c["counters"] and bool(self.hr_hist))
        bvp = None
        if need_bvp and n >= int(2.0 * fs):
            try:
                bvp = self._pos(np.asarray(self._all_face, dtype=np.float32), fs)
            except Exception:
                bvp = None
        pos = None
        try:
            pos = np.cumsum(np.asarray(self._all_flow[1:], dtype=np.float64))     # 가슴 위치 신호 (T[1:] 와 대응)
        except Exception:
            pass
        if c["counters"]:
            # 심박 카운터: 첫 심박 값이 나온 뒤부터, 그 값으로 정한 최소 간격으로 센다
            if self.hr_hist and bvp is not None:
                try:
                    if self._beat_from_t is None:
                        self._beat_from_t = float(T[-1])
                    S = float(np.median(self.hr_hist[-c["hr_smooth_n"]:]))
                    p = c["beat"]
                    dist = min(p["dist_max"], max(p["dist_min"], p["f"] * 60.0 / S))
                    pk = _peak_idx(bvp, fs, p, dist)
                    self.beats = max(self.beats, int(np.sum(T[pk] >= self._beat_from_t)))
                except Exception:
                    pass
            if pos is not None:
                try:
                    self.breaths = max(self.breaths, _count_peaks(pos, fs, c["breath"]))
                except Exception:
                    pass
            ev["beats"], ev["breaths"] = int(self.beats), int(self.breaths)
        if c["waves"]:
            wv = {}
            try:
                if bvp is not None:
                    p = c["beat"]
                    sos = butter(2, [p["lo"] / (fs / 2), p["hi"] / (fs / 2)], btype="band", output="sos")
                    wv["hr"] = _wave_out(sosfilt(sos, bvp - np.mean(bvp)), T, c["hr_wave_sec"], c["wave_fs"])
                if pos is not None and len(pos) > 30:
                    p = c["breath"]
                    sos = butter(2, [p["lo"] / (fs / 2), p["hi"] / (fs / 2)], btype="band", output="sos")
                    wv["rr"] = _wave_out(sosfilt(sos, pos - np.mean(pos)), T[1:], c["rr_wave_sec"], c["wave_fs"])
            except Exception:
                pass
            ev["wave"] = wv or None

    def _final_waves(self):
        """측정 전체 파형 (결과 화면용). 되감기 필터로 지연 없이 부드럽게."""
        n = len(self._all_t)
        c = self.cfg
        if not c["waves"] or n < 60:
            return None
        T = np.asarray(self._all_t)
        fs = (n - 1) / max(T[-1] - T[0], 1e-6)
        out = {}
        try:
            bvp = self._pos(np.asarray(self._all_face, dtype=np.float32), fs)
            p = c["beat"]
            sos = butter(2, [p["lo"] / (fs / 2), p["hi"] / (fs / 2)], btype="band", output="sos")
            out["hr"] = _wave_out(sosfiltfilt(sos, bvp - np.mean(bvp)), T, T[-1] - T[0], c["wave_fs"], std_sec=1e9)
        except Exception:
            pass
        try:
            pos = np.cumsum(np.asarray(self._all_flow[1:], dtype=np.float64))
            p = c["breath"]
            sos = butter(2, [p["lo"] / (fs / 2), p["hi"] / (fs / 2)], btype="band", output="sos")
            out["rr"] = _wave_out(sosfiltfilt(sos, pos - np.mean(pos)), T[1:], T[-1] - T[0], c["wave_fs"], std_sec=1e9)
        except Exception:
            pass
        return out or None

    @staticmethod
    def _spread(vals, n):
        v = vals[-n:]
        return None if len(v) < n else float(max(v) - min(v))

    def _emit(self, sec, t_now):
        ev = {"t": sec, "state": self.state, "hr": None, "rr": None, "beats": 0, "breaths": 0, "wave": None}
        c = self.cfg
        if self.state != "RUNNING":
            nf = self.state == "NO_FACE"
            ev.update(hr={"state": "NO_FACE" if nf else "MEASURING", "ready_in": max(0.0, c["hr_win_sec"] - sec), "issue": "NO_FACE" if nf else None},
                      rr={"state": "NO_FACE" if nf else "MEASURING", "ready_in": max(0.0, c["rr_wins_sec"][0] - sec), "issue": "NO_FACE" if nf else None})
            self._note_issue(ev)
            return ev
        elapsed = t_now - self.run_start if self.run_start is not None else 0.0

        # ---- HR: 10초 채워지면 1초마다
        if elapsed + 1e-6 < c["hr_win_sec"] - 0.5:
            ev["hr"] = {"state": "MEASURING", "ready_in": round(max(0.0, c["hr_win_sec"] - elapsed), 1)}
        else:
            r = self._estimate_hr()
            if r is None or r["bpm"] is None:
                ev["hr"] = {"state": "HOLD", "reason": "ANALYSIS_ERROR", "issue": "ANALYSIS_ERROR"}
            else:
                d = self.hr_disp.update(sec, r["bpm"], r["ratio"])
                self.hr_all.append(r["bpm"])
                if not d["excluded"]:
                    self.hr_hist.append(r["bpm"])
                if d["bpm"] is None:
                    ev["hr"] = {"state": "HOLD", "reason": "LOW_PERIODICITY", "issue": "LOW_PERIODICITY"}
                else:
                    sp = self._spread(self.hr_hist, c["spread_n"])
                    ev["hr"] = {"state": "LIVE", "bpm": round(d["bpm"], 1), "bpm_med": round(d["med"], 1), "bpm_raw": round(r["bpm"], 1),
                                "peak_ratio": round(r["ratio"], 3), "held": d["held"], "excluded": d["excluded"],
                                "engine_status": r["status"], "why": r["why"], "spread": None if sp is None else round(sp, 1),
                                "stable": None if sp is None else sp <= c["hr_spread_ok"]}
                    ev["hr"]["issue"] = _issue(r["bpm"], r["why"], ev["hr"]["stable"], c["hr"])

        # ---- RR: 13초 첫 값, 15초, 이후 5초마다, 창은 가능한 가장 긴 것
        if elapsed + 1e-6 < c["rr_wins_sec"][0] - 0.5:
            ev["rr"] = {"state": "MEASURING", "ready_in": round(max(0.0, c["rr_wins_sec"][0] - elapsed), 1)}
        else:
            first = self._next_rr is None
            if first:
                self._next_rr = sec
            if sec + 1e-9 >= self._next_rr:
                # 13초 첫 값 → 15초 → 이후 5초마다 (20, 25, 30)
                self._next_rr = sec + (2.0 if first else c["rr_update_sec"])
                wins = [w for w in c["rr_wins_sec"] if w <= elapsed + 0.5]
                win = max(wins)
                r = self._estimate_rr(win)
                if r and r["bpm"] is not None:
                    self.rr_hist.append(r["bpm"])
                    self.rr_last = {"value": r["bpm"], "win": win, "ratio": r["ratio"], "t": sec, "why": r["why"]}
            if self.rr_last is None:
                ev["rr"] = {"state": "HOLD", "reason": "ANALYSIS_ERROR", "issue": "ANALYSIS_ERROR"}
            else:
                win = self.rr_last["win"]
                st = "APPROX" if win < 20 else ("ESTIMATING" if win < c["rr_wins_sec"][-1] else "FINAL")
                sp = self._spread(self.rr_hist, 3) if win >= 20 else None
                ev["rr"] = {"state": st, "per_min": round(self.rr_last["value"], 1), "window_sec": win,
                            "peak_ratio": round(self.rr_last["ratio"], 3),
                            "spread": None if sp is None else round(sp, 1),
                            "stable": None if sp is None else sp <= c["rr_spread_ok"], "why": self.rr_last["why"]}
                ev["rr"]["issue"] = _issue(self.rr_last["value"], self.rr_last["why"], ev["rr"]["stable"], c["rr"])
        self._note_issue(ev)
        if c["counters"] or c["waves"]:
            self._update_signals(ev)
        return ev
