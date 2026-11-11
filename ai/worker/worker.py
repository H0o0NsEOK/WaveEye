"""WaveEye 분석 작업자.

하는 일 (계속 반복):
  1) DB에 "분석할 작업 있나요?" 물어보기        → worker_claim_job
  2) 있으면 Storage에서 영상 내려받기
  3) 분석 엔진(ai/engine/analyze.py) 실행
  4) 결과 저장 또는 실패 보고                    → worker_save_result / worker_fail_job
  5) 내려받은 영상 삭제 (얼굴 영상 = 민감 정보)

실행:
  python worker.py                 계속 실행 (Ctrl+C 또는 Colab 정지 버튼으로 종료)
  python worker.py --once          작업 1개만 처리하고 종료 (없으면 바로 종료)
  python worker.py --file a.mp4    DB 없이 영상 파일 하나만 분석해 결과 출력 (엔진 시험용)

필요한 환경 변수 (비밀값 — 코드·노트북 출력·Git에 남기지 말 것):
  DATABASE_URL                DB 접속 주소 (작업자 전용 계정 waveeye_worker: 작업 함수 4개만 실행 가능)
  WORKER_EMAIL                영상 내려받기용 작업자 Auth 사용자 (영상 읽기만 가능)
  WORKER_PASSWORD             위 사용자의 비밀번호
  SUPABASE_URL                (선택) 기본값은 프로젝트 주소
  (예전 방식: WORKER_EMAIL 대신 SUPABASE_SERVICE_ROLE_KEY — 최고 권한 키라 쓰지 않는 것을 권장)

자세한 규칙은 docs/작업자_연동_가이드.md, 실행 방법은 ai/worker/README.md.
"""
import argparse
import json
import os
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

BUCKET = "measurement-videos"
DEFAULT_SUPABASE_URL = "https://zmxggaqtbqensvzjoflm.supabase.co"
# 공개용 키(앱에도 들어 있음, 비밀값 아님). 작업자 계정 로그인·영상 요청의 apikey 헤더에 쓴다.
DEFAULT_PUBLISHABLE_KEY = "sb_publishable_duc6S0Hn3nUHbs6TjHj67g_aBoI68qG"

LEASE_SECONDS = 300      # 작업을 맡아 두는 시간. 이 안에 끝내거나 연장해야 한다
HEARTBEAT_SECONDS = 60   # 분석 중 이 간격으로 "아직 하는 중"을 알린다 (lease 연장)
POLL_SECONDS = 5         # 대기 작업이 없을 때 다시 물어보는 간격
DOWNLOAD_TIMEOUT = 120

# 구간 설정 (촬영 30초 기준, 팀 결정 2026-11-10)
#   구간 20초 · 간격 5초 → 30초 영상에서 구간 3개 (0~20, 5~25, 10~30)
#   20초인 이유: 호흡은 5초에 1번꼴이라 20초는 돼야 주기를 잴 수 있다. 엔진이 HR·RR에 같은 구간을 쓴다.
#   판정 기준값(peak_ratio_min 등)은 엔진 기본값을 그대로 쓴다.
SEGMENT_CONFIG = {"win_sec": 20.0, "hop_sec": 5.0, "min_seg_sec": 20.0}

# DB의 model_versions.config로 덮어쓸 수 있는 엔진 설정 이름 (그 밖의 키는 무시)
ENGINE_CONFIG_KEYS = {"win_sec", "hop_sec", "min_seg_sec", "face_check_every", "face_det_ok_min", "hr", "rr"}

# 엔진이 "분석 불가"로 돌려주는 코드. 같은 영상은 다시 해도 결과가 같으므로 재시도하지 않는다.
ENGINE_ERROR_CODES = {"VIDEO_UNREADABLE", "VIDEO_TOO_SHORT", "NO_FACE", "ANALYSIS_ERROR", "INVALID_RESULT"}


def log(message):
    print(f"[{time.strftime('%H:%M:%S')}] {message}", flush=True)


def check_opencv():
    """엔진이 쓰는 얼굴 검출기가 있는지 시작할 때 확인한다.
    OpenCV 5에는 CascadeClassifier가 없어 모든 분석이 ANALYSIS_ERROR가 되는데,
    이 코드는 재시도하지 않으므로 그대로 두면 들어오는 측정이 전부 실패로 확정된다.
    작업을 맡기 전에 멈춰서 측정이 대기 상태로 남게 한다."""
    try:
        import cv2
    except ImportError:
        sys.exit('OpenCV가 없습니다. 설치: pip install "opencv-python-headless<5"')
    if not hasattr(cv2, "CascadeClassifier"):
        sys.exit(
            f"OpenCV {cv2.__version__}에는 얼굴 검출기(CascadeClassifier)가 없어 분석할 수 없습니다. 4.x로 바꾼 뒤 다시 실행하세요.\n"
            "  pip uninstall -y opencv-python opencv-contrib-python opencv-python-headless\n"
            '  pip install "opencv-python-headless<5"'
        )


def load_engine():
    """분석 엔진의 analyze 함수를 가져온다.
    저장소 구조(ai/engine/analyze.py)와, 두 파일을 같은 폴더에 올린 경우를 모두 지원한다."""
    here = os.path.dirname(os.path.abspath(__file__))
    for path in (os.path.dirname(here), here):
        if path not in sys.path:
            sys.path.insert(0, path)
    try:
        from engine.analyze import analyze
    except ImportError:
        from analyze import analyze
    return analyze


def build_config(hr_config=None, rr_config=None):
    """엔진에 넘길 설정. 기본은 30초 기준 구간 설정이고, DB 모델 설정에 엔진 설정 이름이 있으면 그 값을 쓴다.
    (엔진이 HR·RR에 같은 구간을 쓰므로 구간 값은 HR 모델 설정이 우선)"""
    config = dict(SEGMENT_CONFIG)
    for source in (rr_config, hr_config):
        if isinstance(source, dict):
            config.update({k: v for k, v in source.items() if k in ENGINE_CONFIG_KEYS})
    return config


def supabase_url():
    return os.environ.get("SUPABASE_URL", DEFAULT_SUPABASE_URL).rstrip("/")


def uses_worker_account():
    """작업자 전용 계정(2026-11-11~)이 설정돼 있으면 True. 없으면 예전 service_role 키 방식."""
    return bool(os.environ.get("WORKER_EMAIL") and os.environ.get("WORKER_PASSWORD"))


_token = {"value": None, "expires_at": 0.0}


def worker_token():
    """작업자 전용 Auth 사용자로 로그인해 access token을 받는다(약 1시간 유효, 만료 2분 전에 새로 받음).
    이 토큰은 Storage 정책 video_select_worker 덕분에 영상 "읽기"만 할 수 있다. 토큰·비밀번호는 출력하지 않는다."""
    if _token["value"] and time.time() < _token["expires_at"] - 120:
        return _token["value"]
    body = json.dumps({"email": os.environ["WORKER_EMAIL"], "password": os.environ["WORKER_PASSWORD"]}).encode()
    request = urllib.request.Request(
        f"{supabase_url()}/auth/v1/token?grant_type=password", data=body, method="POST",
        headers={"apikey": os.environ.get("SUPABASE_PUBLISHABLE_KEY", DEFAULT_PUBLISHABLE_KEY),
                 "Content-Type": "application/json", "User-Agent": "WaveEye-Worker/1.0"})
    with urllib.request.urlopen(request, timeout=30) as response:
        data = json.load(response)
    _token["value"] = data["access_token"]
    _token["expires_at"] = time.time() + int(data.get("expires_in", 3600))
    return _token["value"]


def storage_headers():
    """영상 내려받기 요청에 붙일 인증 헤더."""
    if uses_worker_account():
        return {"apikey": os.environ.get("SUPABASE_PUBLISHABLE_KEY", DEFAULT_PUBLISHABLE_KEY),
                "Authorization": f"Bearer {worker_token()}", "User-Agent": "WaveEye-Worker/1.0"}
    key = os.environ["SUPABASE_SERVICE_ROLE_KEY"]   # 예전 방식(최고 권한 키) — 작업자 계정으로 옮긴 뒤에는 쓰지 않는다
    headers = {"apikey": key, "User-Agent": "WaveEye-Worker/1.0"}
    if not key.startswith("sb_secret_"):          # 예전 JWT 형식 키는 Bearer도 함께 보낸다
        headers["Authorization"] = f"Bearer {key}"
    return headers


def download_video(video_path, dest_file):
    """비공개 버킷에서 영상을 내려받는다. 키·토큰은 헤더로만 보내고 어디에도 출력하지 않는다."""
    url = f"{supabase_url()}/storage/v1/object/{BUCKET}/{urllib.parse.quote(video_path)}"
    request = urllib.request.Request(url, headers=storage_headers())
    with urllib.request.urlopen(request, timeout=DOWNLOAD_TIMEOUT) as response, open(dest_file, "wb") as out:
        while True:
            chunk = response.read(1024 * 1024)
            if not chunk:
                break
            out.write(chunk)
    return os.path.getsize(dest_file)


def summarize(result):
    """로그용 한 줄 요약: HR 72.3 (3/3) · RR 15.0 (2/3)"""
    parts = []
    for s in result.get("summary", []):
        mean = "-" if s["mean_value"] is None else s["mean_value"]
        parts.append(f"{s['signal_type']} {mean} ({s['valid_count']}/{s['total_count']})")
    return " · ".join(parts) or "구간 없음"


class Heartbeat:
    """분석하는 동안 별도 연결로 lease를 연장한다.
    연장이 거절되면(다른 작업자에게 넘어감) lost가 True가 된다."""

    def __init__(self, job_id, attempt):
        self.job_id, self.attempt = job_id, attempt
        self.lost = False
        self._stop = threading.Event()
        self._thread = threading.Thread(target=self._run, daemon=True)

    def __enter__(self):
        self._thread.start()
        return self

    def __exit__(self, *_):
        self._stop.set()
        self._thread.join(timeout=10)

    def _run(self):
        import psycopg
        while not self._stop.wait(HEARTBEAT_SECONDS):
            try:
                with psycopg.connect(os.environ["DATABASE_URL"], autocommit=True) as conn:
                    ok = conn.execute(
                        "SELECT public.worker_extend_lease(%s::uuid, %s::int, %s::int)",
                        (self.job_id, self.attempt, LEASE_SECONDS)).fetchone()[0]
                if not ok:
                    self.lost = True
                    return
            except Exception as ex:  # 연장 한 번 실패는 넘어간다 (다음 주기에 다시 시도)
                log(f"lease 연장 실패: {type(ex).__name__}")


def fail_job(conn, job_id, attempt, code, retryable):
    """retryable=True면 3회까지 다시 대기열로, False면 바로 최종 실패(앱에 code가 실패 이유로 전달됨)."""
    conn.execute("SELECT public.worker_fail_job(%s::uuid, %s::int, %s::varchar, %s::boolean)",
                 (job_id, attempt, code, retryable))


def run_once(conn, analyze):
    """작업 1개를 처리한다. 처리할 작업이 없으면 False."""
    job = conn.execute("SELECT * FROM public.worker_claim_job(%s::int)", (LEASE_SECONDS,)).fetchone()
    if job is None:
        return False

    job_id, attempt = job["job_id"], job["attempt_count"]
    log(f"작업 시작 {job_id} (시도 {attempt}회차, 측정 {job['measurement_id']})")
    video_file = None
    try:
        with tempfile.NamedTemporaryFile(suffix=".mp4", delete=False) as f:
            video_file = f.name
        try:
            size = download_video(job["video_path"], video_file)
        except (urllib.error.URLError, TimeoutError, OSError) as ex:
            status = getattr(ex, "code", None)
            log(f"영상 다운로드 실패: {type(ex).__name__} {status or ''}")
            # 404 = 영상이 이미 지워짐(다시 해도 없음). 그 밖에는 일시적 문제로 보고 재시도한다.
            fail_job(conn, job_id, attempt, "VIDEO_NOT_FOUND" if status == 404 else "DOWNLOAD_FAILED", status != 404)
            return True
        log(f"영상 {size / 1024 / 1024:.1f}MB 다운로드, 분석 중…")

        config = build_config(job["hr_config"], job["rr_config"])
        with Heartbeat(job_id, attempt) as heartbeat:
            result = analyze(video_file, config=config, job_id=str(job_id))
        if heartbeat.lost:
            log("lease를 잃음(다른 작업자에게 넘어감) → 결과 버림")
            return True

        if result.get("status") != "SUCCEEDED":
            code = result.get("error_code") or "ANALYSIS_ERROR"
            log(f"분석 불가: {code} {result.get('debug', {}).get('exception', '')}")
            fail_job(conn, job_id, attempt, code, False)
            return True

        saved = conn.execute(
            "SELECT public.worker_save_result(%s::uuid, %s::int, %s::jsonb, %s::int)",
            (job_id, attempt, json.dumps(result["segments"], allow_nan=False), result.get("processing_ms")),
        ).fetchone()
        outcome = next(iter(saved.values()))
        log(f"결과 {outcome}: {summarize(result)} · {result.get('processing_ms', 0) / 1000:.1f}초")
    except Exception as ex:
        # 예상하지 못한 문제(DB 규칙 위반 등). 상세 메시지에는 접속 정보가 섞일 수 있어 종류만 남긴다.
        log(f"작업 실패: {type(ex).__name__}")
        try:
            fail_job(conn, job_id, attempt, "WORKER_ERROR", True)
        except Exception:
            pass  # 연결이 끊긴 경우: lease가 끝나면 자동으로 다시 대기열에 들어간다
        raise
    finally:
        if video_file and os.path.exists(video_file):
            os.remove(video_file)
    return True


def run_forever(analyze, once=False):
    import psycopg
    from psycopg.rows import dict_row

    log("작업자 시작. 대기 작업을 확인합니다." + ("" if once else " (종료: Ctrl+C 또는 정지 버튼)"))
    while True:
        try:
            # autocommit=True: 함수 호출 1번 = 트랜잭션 1개
            with psycopg.connect(os.environ["DATABASE_URL"], autocommit=True, row_factory=dict_row) as conn:
                while True:
                    worked = run_once(conn, analyze)
                    if once:
                        if not worked:
                            log("대기 중인 작업이 없습니다.")
                        return
                    if not worked:
                        time.sleep(POLL_SECONDS)
        except KeyboardInterrupt:
            log("작업자 종료")
            return
        except Exception as ex:
            if once:
                raise
            log(f"오류로 10초 뒤 다시 연결합니다: {type(ex).__name__}")
            time.sleep(10)


def analyze_file(analyze, path):
    """DB 없이 영상 파일 하나를 분석해 저장될 내용을 출력한다."""
    result = analyze(path, config=build_config(), job_id=None)
    print(json.dumps(result, ensure_ascii=False, indent=2, default=str))
    log(f"{result.get('status')} {result.get('error_code') or ''} {summarize(result)}")


def main():
    parser = argparse.ArgumentParser(description="WaveEye 분석 작업자")
    parser.add_argument("--once", action="store_true", help="작업 1개만 처리하고 종료")
    parser.add_argument("--file", help="DB 없이 영상 파일 하나만 분석해 결과 출력")
    args = parser.parse_args()

    check_opencv()
    analyze = load_engine()
    if args.file:
        analyze_file(analyze, args.file)
        return

    if not os.environ.get("DATABASE_URL"):
        sys.exit("환경 변수가 없습니다: DATABASE_URL (ai/worker/README.md 참고)")
    if uses_worker_account():
        # 비밀번호가 틀렸으면 작업을 맡기 전에 바로 알린다(맡은 뒤 실패하면 재시도 기회만 소모된다)
        try:
            worker_token()
        except urllib.error.HTTPError as ex:
            sys.exit(f"작업자 계정 로그인 실패(HTTP {ex.code}). WORKER_EMAIL·WORKER_PASSWORD를 확인하세요.")
        log("영상 내려받기: 작업자 전용 계정 사용")
    elif os.environ.get("SUPABASE_SERVICE_ROLE_KEY"):
        log("영상 내려받기: service_role 키 사용(예전 방식, 작업자 전용 계정으로 바꾸는 것을 권장)")
    else:
        sys.exit("환경 변수가 없습니다: WORKER_EMAIL·WORKER_PASSWORD (ai/worker/README.md 참고)")
    run_forever(analyze, once=args.once)


if __name__ == "__main__":
    main()
