"""엔진 결과를 팀 가이드(worker_save_result) 형식으로 바꾸는 층."""
import logging

try:
    from .analyze import analyze as run_raw_analysis, validate_result
except ImportError:  # 패키지 밖에서 실행할 때
    from analyze import analyze as run_raw_analysis, validate_result

logger = logging.getLogger("WaveEyeAdapter")


class PermanentError(Exception):
    """다시 해도 안 되는 실패 (영상 손상, 얼굴 없음 등)"""
    def __init__(self, code):
        super().__init__(code)
        self.code = code


class TransientError(Exception):
    """다시 하면 될 수도 있는 실패"""
    def __init__(self, code):
        super().__init__(code)
        self.code = code


# 엔진 오류 코드 -> (팀에 보고할 코드, 재시도 여부). 코드 목록은 팀 합의 전 초안입니다.
ENGINE_ERROR_MAP = {
    "VIDEO_UNREADABLE": ("VIDEO_UNREADABLE", False),
    "VIDEO_TOO_SHORT": ("VIDEO_TOO_SHORT", False),
    "NO_FACE": ("FACE_NOT_DETECTED", False),
    "INVALID_RESULT": ("INVALID_RESULT", False),
    "ANALYSIS_ERROR": ("ANALYSIS_ERROR", True),
}


def _config_from_job(job):
    """job의 hr_config/rr_config에서 구간 설정만 꺼낸다 (키 이름은 추정, 팀 확정 필요)."""
    cfg = {}
    for key in ("hr_config", "rr_config"):
        c = job.get(key)
        if isinstance(c, dict):
            for k in ("win_sec", "hop_sec", "min_seg_sec"):
                if k in c:
                    cfg[k] = float(c[k])
    return cfg or None


def _clean(seg):
    v = seg.get("value")
    return {
        "signal_type": seg["signal_type"],
        "start_ms": int(seg["start_ms"]),
        "end_ms": int(seg["end_ms"]),
        "value": None if v is None else round(float(v), 2),
        "status": seg["status"],
        "signal_quality": seg.get("signal_quality"),
        "hold_reason": seg.get("hold_reason"),
    }


class AnalysisAdapter:
    @staticmethod
    def run(video_file, job):
        """구간 결과 목록(segments)을 돌려준다. 실패하면 예외를 던진다."""
        raw = run_raw_analysis(video_file, config=_config_from_job(job),
                               job_id=str(job.get("job_id")))
        if raw.get("status") != "SUCCEEDED":
            code = raw.get("error_code") or "ANALYSIS_ERROR"
            mapped, retry = ENGINE_ERROR_MAP.get(code, ("ANALYSIS_ERROR", True))
            raise (TransientError if retry else PermanentError)(mapped)

        segments = [_clean(s) for s in raw.get("segments", [])]
        if not segments:
            raise PermanentError("NO_SEGMENTS")
        errs = validate_result({"segments": segments, "summary": []})
        if errs:
            logger.warning("결과 검증 실패 %d건", len(errs))
            raise PermanentError("INVALID_RESULT")
        return segments
