"""분석 작업자 루프 (docs/작업자_연동_가이드.md 기반).
접속 정보는 환경 변수 DATABASE_URL, SUPABASE_URL, SUPABASE_SERVICE_ROLE_KEY에서만 읽는다."""
import json
import logging
import os
import tempfile
import threading
import time

import psycopg
from psycopg.rows import dict_row
from supabase import create_client

from .adapter import AnalysisAdapter, PermanentError, TransientError

logger = logging.getLogger("WaveEyeWorker")
BUCKET = "measurement-videos"
LEASE_SECONDS = 300
HEARTBEAT_SECONDS = 60


class _Heartbeat(threading.Thread):
    """분석 중 lease를 주기적으로 연장한다 (별도 DB 연결 사용)."""
    def __init__(self, dsn, job_id, attempt):
        super().__init__(daemon=True)
        self.dsn, self.job_id, self.attempt = dsn, job_id, attempt
        self.stop_event = threading.Event()
        self.lost = threading.Event()

    def run(self):
        try:
            with psycopg.connect(self.dsn, autocommit=True, row_factory=dict_row) as conn:
                while not self.stop_event.wait(HEARTBEAT_SECONDS):
                    ok = conn.execute(
                        "SELECT public.worker_extend_lease(%s::uuid, %s::int, %s::int) AS ok",
                        (self.job_id, self.attempt, LEASE_SECONDS),
                    ).fetchone()["ok"]
                    if not ok:
                        self.lost.set()
                        return
        except Exception as e:
            logger.warning("heartbeat 오류: %s", type(e).__name__)


def _fail(conn, job_id, attempt, code, retryable):
    conn.execute(
        "SELECT public.worker_fail_job(%s::uuid, %s::int, %s, %s)",
        (job_id, attempt, code, retryable),
    )


def run_once(conn, storage, dsn):
    """작업 1개를 처리한다. 대기 작업이 없으면 False."""
    job = conn.execute(
        "SELECT * FROM public.worker_claim_job(%s::int)", (LEASE_SECONDS,)
    ).fetchone()
    if job is None:
        return False

    job_id, attempt = job["job_id"], job["attempt_count"]
    logger.info("job %s 시작 (attempt %s)", job_id, attempt)
    started = time.monotonic()
    video_file = None
    hb = _Heartbeat(dsn, job_id, attempt)
    hb.start()
    try:
        data = storage.from_(BUCKET).download(job["video_path"])
        with tempfile.NamedTemporaryFile(suffix=".mp4", delete=False) as f:
            f.write(data)
            video_file = f.name
        del data

        segments = AnalysisAdapter.run(video_file, job)

        if hb.lost.is_set():
            logger.warning("job %s: lease를 잃어 결과를 버립니다", job_id)
            return True
        elapsed_ms = int((time.monotonic() - started) * 1000)
        result = conn.execute(
            "SELECT public.worker_save_result(%s::uuid, %s::int, %s::jsonb, %s::int) AS result",
            (job_id, attempt, json.dumps(segments), elapsed_ms),
        ).fetchone()["result"]
        logger.info("job %s: %s", job_id, result)

    except PermanentError as e:
        _fail(conn, job_id, attempt, e.code, False)
        logger.info("job %s 실패(영구): %s", job_id, e.code)
    except TransientError as e:
        _fail(conn, job_id, attempt, e.code, True)
        logger.info("job %s 실패(재시도 가능): %s", job_id, e.code)
    except Exception as e:
        # 상세 메시지에 경로나 접속 정보가 섞일 수 있어 예외 종류만 남긴다
        logger.warning("job %s 오류: %s", job_id, type(e).__name__)
        _fail(conn, job_id, attempt, "WORKER_ERROR", True)
    finally:
        hb.stop_event.set()
        hb.join(timeout=5)
        if video_file and os.path.exists(video_file):
            os.remove(video_file)  # 얼굴 영상 사본은 바로 지운다
    return True


def run_worker(max_jobs=None, idle_sleep=5):
    """max_jobs를 주면 그 개수만 처리하고 멈춘다 (시험용). None이면 계속 돈다."""
    dsn = os.environ["DATABASE_URL"]
    storage = create_client(os.environ["SUPABASE_URL"],
                            os.environ["SUPABASE_SERVICE_ROLE_KEY"]).storage
    done = 0
    with psycopg.connect(dsn, autocommit=True, row_factory=dict_row) as conn:
        while max_jobs is None or done < max_jobs:
            if run_once(conn, storage, dsn):
                done += 1
            elif max_jobs is not None:
                break
            else:
                time.sleep(idle_sleep)
    return done
