-- ------------------------------------------------------------------
-- 분석 작업자(AI) 전용 DB 함수 4개  ·  2026-11-06
-- (Supabase 대시보드 → SQL Editor → 새 쿼리 창에서 1번만 실행. 다시 실행해도 안전: CREATE OR REPLACE)
--
-- 왜 함수로 만드나:
--   작업자는 API 없이 DB에 직접 접속한다. 작업자 코드가 테이블을 직접 INSERT/UPDATE하면
--   "결과 저장 전 삭제 여부 확인", "한 트랜잭션 저장", "최대 3회 재시도" 같은 규칙을
--   Python 쪽에서도 똑같이 구현해야 하고, 백엔드와 어긋나기 쉽다.
--   규칙을 DB 함수 안에 넣으면 작업자는 함수만 부르면 되고, 규칙은 한 곳(DB)에만 있다.
--
-- 작업자 흐름:
--   1) SELECT * FROM public.worker_claim_job(300);                  -- 작업 1개 받기 (없으면 0행)
--   2) (영상 다운로드 → 분석. 오래 걸리면 중간중간)
--      SELECT public.worker_extend_lease(job_id, attempt_count, 300); -- "아직 하는 중" 알리기
--   3) 성공: SELECT public.worker_save_result(job_id, attempt_count, segments_json, processing_ms);
--      실패: SELECT public.worker_fail_job(job_id, attempt_count, 'ERROR_CODE', true/false);
--
-- attempt_count를 계속 넘기는 이유 (중요):
--   작업자 A가 너무 오래 걸려 lease가 끝나면, 작업자 B가 같은 작업을 다시 가져간다(attempt_count +1).
--   그 뒤 A가 늦게 결과를 보내면 B의 작업을 덮어쓰게 된다. 그래서 "내가 받았을 때의 attempt_count"가
--   지금 값과 같을 때만 저장·연장·실패 처리를 허용한다. 다르면 'LEASE_LOST'를 돌려준다.
--
-- 권한: 사용자(anon, authenticated)는 호출 불가. Supabase는 public 스키마 함수를
--   REST API(/rest/v1/rpc/...)로 노출하므로 반드시 EXECUTE를 회수한다.
-- ------------------------------------------------------------------


-- 1) 작업 받기 ---------------------------------------------------------
--   - 재시도 3번을 다 쓰고 lease까지 끝난 RUNNING 작업은 최종 실패로 정리한다
--     (claim_next_job은 attempt_count < 3만 가져가므로 그냥 두면 영원히 RUNNING으로 남는다)
--   - claim_next_job으로 작업 1개를 원자적으로 확보한다 (FOR UPDATE SKIP LOCKED)
--   - 서비스 작업이면 측정 상태를 ANALYZING으로 바꾼다
--   - 분석에 필요한 정보(영상 경로, FPS, 모델 설정)를 함께 돌려준다
CREATE OR REPLACE FUNCTION public.worker_claim_job(p_lease_seconds integer DEFAULT 300)
RETURNS TABLE (
  job_id          uuid,
  attempt_count   smallint,
  purpose         varchar,
  measurement_id  uuid,
  video_path      varchar,
  duration_sec    numeric,
  fps             numeric,
  width           smallint,
  height          smallint,
  hr_model_id     uuid,
  hr_algorithm    varchar,
  hr_config       jsonb,
  rr_model_id     uuid,
  rr_algorithm    varchar,
  rr_config       jsonb
)
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = ''
AS $$
#variable_conflict use_column
DECLARE
  v_job public.analysis_jobs;
BEGIN
  -- (1) 기회를 다 쓴 채 멈춘 작업 → FAILED, 서비스 작업이면 측정도 FAILED
  WITH dead AS (
    UPDATE public.analysis_jobs j
       SET status = 'FAILED', error_code = 'LEASE_EXPIRED', finished_at = now(), lease_expires_at = NULL
     WHERE j.status = 'RUNNING' AND j.lease_expires_at < now() AND j.attempt_count >= 3
    RETURNING j.measurement_id, j.purpose
  )
  UPDATE public.measurements m
     SET status = 'FAILED'
    FROM dead d
   WHERE m.measurement_id = d.measurement_id
     AND d.purpose = 'SERVICE'
     AND m.status IN ('UPLOADED', 'ANALYZING');

  -- (2) 작업 1개 확보
  SELECT * INTO v_job FROM public.claim_next_job(p_lease_seconds) LIMIT 1;
  IF v_job.job_id IS NULL THEN
    RETURN; -- 대기 중인 작업 없음 → 0행
  END IF;

  -- (3) 서비스 작업이면 측정을 '분석 중'으로
  IF v_job.purpose = 'SERVICE' THEN
    UPDATE public.measurements m
       SET status = 'ANALYZING'
     WHERE m.measurement_id = v_job.measurement_id
       AND m.status = 'UPLOADED';
  END IF;

  -- (4) 분석에 필요한 정보 돌려주기
  RETURN QUERY
  SELECT v_job.job_id, v_job.attempt_count, v_job.purpose,
         m.measurement_id, m.video_path, m.duration_sec, m.fps, m.width, m.height,
         hr.model_id, hr.algorithm, hr.config,
         rr.model_id, rr.algorithm, rr.config
    FROM public.measurements m
    JOIN public.model_versions hr ON hr.model_id = v_job.hr_model_id
    JOIN public.model_versions rr ON rr.model_id = v_job.rr_model_id
   WHERE m.measurement_id = v_job.measurement_id;
END;
$$;


-- 2) lease 연장 ("아직 작업 중") -----------------------------------------
--   true = 연장됨 / false = 이미 다른 작업자에게 넘어갔거나 끝난 작업 → 분석을 멈춰야 함
CREATE OR REPLACE FUNCTION public.worker_extend_lease(
  p_job_id uuid, p_attempt integer, p_lease_seconds integer DEFAULT 300)
RETURNS boolean
LANGUAGE sql
SECURITY INVOKER
SET search_path = ''
AS $$
  WITH u AS (
    UPDATE public.analysis_jobs j
       SET lease_expires_at = now() + make_interval(secs => p_lease_seconds)
     WHERE j.job_id = p_job_id
       AND j.status = 'RUNNING'
       AND j.attempt_count = p_attempt
    RETURNING 1
  )
  SELECT EXISTS (SELECT 1 FROM u);
$$;


-- 3) 결과 저장 (한 트랜잭션) -------------------------------------------
--   p_segments 형식(JSON 배열):
--   [ {"signal_type":"HR","start_ms":0,"end_ms":10000,"value":72.5,"status":"VALID","signal_quality":0.91,"hold_reason":null},
--     {"signal_type":"HR","start_ms":5000,"end_ms":15000,"value":null,"status":"HOLD","signal_quality":0.2,"hold_reason":"LOW_SIGNAL_QUALITY"},
--     {"signal_type":"RR", ...} ]
--   돌려주는 값:
--     'SAVED'               저장 완료 (작업 SUCCEEDED, 서비스 작업이면 측정 COMPLETED)
--     'MEASUREMENT_DELETED' 사용자가 그사이 측정을 삭제함 → 저장하지 않고 작업 종료 (정상 상황)
--     'LEASE_LOST'          이미 다른 작업자에게 넘어간 작업 → 결과 버림
--   값이 규칙에 어긋나면(예: VALID인데 value 없음) 오류가 나고 아무것도 저장되지 않는다.
--   함수 하나가 한 트랜잭션이라 "구간은 들어갔는데 요약은 없는" 상태가 생기지 않는다.
CREATE OR REPLACE FUNCTION public.worker_save_result(
  p_job_id uuid, p_attempt integer, p_segments jsonb, p_processing_ms integer)
RETURNS text
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = ''
AS $$
DECLARE
  v_measurement_id uuid;
  v_purpose        varchar;
  v_deleted_at     timestamptz;
BEGIN
  -- (1) 내 작업이 맞는지 확인하고 행을 잠근다(FOR UPDATE: 끝날 때까지 다른 쪽이 못 바꾸게)
  SELECT j.measurement_id, j.purpose INTO v_measurement_id, v_purpose
    FROM public.analysis_jobs j
   WHERE j.job_id = p_job_id AND j.status = 'RUNNING' AND j.attempt_count = p_attempt
     FOR UPDATE;
  IF NOT FOUND THEN
    RETURN 'LEASE_LOST';
  END IF;

  -- (2) 설계 규칙: 저장 전에 측정이 삭제됐는지 확인
  SELECT m.deleted_at INTO v_deleted_at
    FROM public.measurements m
   WHERE m.measurement_id = v_measurement_id
     FOR UPDATE;
  IF v_deleted_at IS NOT NULL THEN
    UPDATE public.analysis_jobs j
       SET status = 'FAILED', error_code = 'MEASUREMENT_DELETED', finished_at = now(), lease_expires_at = NULL
     WHERE j.job_id = p_job_id;
    RETURN 'MEASUREMENT_DELETED';
  END IF;

  IF p_segments IS NULL OR jsonb_typeof(p_segments) <> 'array' OR jsonb_array_length(p_segments) = 0 THEN
    RAISE EXCEPTION 'p_segments는 비어 있지 않은 JSON 배열이어야 합니다';
  END IF;

  -- (3) 구간 결과 저장 (jsonb_to_recordset: JSON 배열 → 표 형태로 펼치기)
  INSERT INTO public.analysis_segments
         (job_id, signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason)
  SELECT p_job_id, s.signal_type, s.start_ms, s.end_ms, s.value, s.status, s.signal_quality, s.hold_reason
    FROM jsonb_to_recordset(p_segments) AS s(
         signal_type varchar, start_ms integer, end_ms integer, value numeric,
         status varchar, signal_quality numeric, hold_reason varchar);

  -- (4) 요약: HR·RR 둘 다 항상 만든다(구간이 없으면 total 0, 평균 NULL)
  INSERT INTO public.measurement_summaries (job_id, signal_type, mean_value, valid_count, total_count)
  SELECT p_job_id, t.signal_type,
         round(avg(a.value) FILTER (WHERE a.status = 'VALID'), 2),
         count(a.segment_id) FILTER (WHERE a.status = 'VALID'),
         count(a.segment_id)
    FROM (VALUES ('HR'), ('RR')) AS t(signal_type)
    LEFT JOIN public.analysis_segments a
           ON a.job_id = p_job_id AND a.signal_type = t.signal_type
   GROUP BY t.signal_type;

  -- (5) 작업 성공, 서비스 작업이면 측정 완료
  UPDATE public.analysis_jobs j
     SET status = 'SUCCEEDED', processing_ms = p_processing_ms, error_code = NULL,
         finished_at = now(), lease_expires_at = NULL
   WHERE j.job_id = p_job_id;

  IF v_purpose = 'SERVICE' THEN
    UPDATE public.measurements m
       SET status = 'COMPLETED'
     WHERE m.measurement_id = v_measurement_id;
  END IF;

  RETURN 'SAVED';
END;
$$;


-- 4) 실패 보고 ---------------------------------------------------------
--   p_retryable = true : 일시적 문제(네트워크 등) → 3회 미만이면 다시 대기열로(QUEUED)
--   p_retryable = false: 다시 해도 안 될 문제(영상 손상, 얼굴 없음 등) → 바로 최종 실패
--   돌려주는 값: 'QUEUED'(재시도 예정) / 'FAILED'(최종 실패) / 'LEASE_LOST'
--   최종 실패한 서비스 작업이면 측정도 FAILED가 되고, 앱 결과 조회에 error_code가 failureCode로 보인다.
CREATE OR REPLACE FUNCTION public.worker_fail_job(
  p_job_id uuid, p_attempt integer, p_error_code varchar, p_retryable boolean DEFAULT true)
RETURNS text
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = ''
AS $$
DECLARE
  v_status         varchar;
  v_measurement_id uuid;
  v_purpose        varchar;
BEGIN
  UPDATE public.analysis_jobs j
     SET status = CASE WHEN p_retryable AND j.attempt_count < 3 THEN 'QUEUED' ELSE 'FAILED' END,
         error_code = left(coalesce(p_error_code, 'UNKNOWN'), 50),
         lease_expires_at = NULL,
         finished_at = CASE WHEN p_retryable AND j.attempt_count < 3 THEN NULL ELSE now() END
   WHERE j.job_id = p_job_id AND j.status = 'RUNNING' AND j.attempt_count = p_attempt
  RETURNING j.status, j.measurement_id, j.purpose INTO v_status, v_measurement_id, v_purpose;

  IF NOT FOUND THEN
    RETURN 'LEASE_LOST';
  END IF;

  IF v_status = 'FAILED' AND v_purpose = 'SERVICE' THEN
    UPDATE public.measurements m
       SET status = 'FAILED'
     WHERE m.measurement_id = v_measurement_id
       AND m.status IN ('UPLOADED', 'ANALYZING');
  END IF;

  RETURN v_status;
END;
$$;


-- 권한: 사용자는 호출 불가, 서버 쪽(postgres 직접 접속·service_role)만
REVOKE EXECUTE ON FUNCTION public.worker_claim_job(integer)                         FROM PUBLIC, anon, authenticated;
REVOKE EXECUTE ON FUNCTION public.worker_extend_lease(uuid, integer, integer)       FROM PUBLIC, anon, authenticated;
REVOKE EXECUTE ON FUNCTION public.worker_save_result(uuid, integer, jsonb, integer) FROM PUBLIC, anon, authenticated;
REVOKE EXECUTE ON FUNCTION public.worker_fail_job(uuid, integer, varchar, boolean)  FROM PUBLIC, anon, authenticated;
GRANT  EXECUTE ON FUNCTION public.worker_claim_job(integer)                         TO service_role;
GRANT  EXECUTE ON FUNCTION public.worker_extend_lease(uuid, integer, integer)       TO service_role;
GRANT  EXECUTE ON FUNCTION public.worker_save_result(uuid, integer, jsonb, integer) TO service_role;
GRANT  EXECUTE ON FUNCTION public.worker_fail_job(uuid, integer, varchar, boolean)  TO service_role;

-- 확인: 함수 4개가 보이면 성공
SELECT p.proname AS function_name
  FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
 WHERE n.nspname = 'public' AND p.proname LIKE 'worker\_%'
 ORDER BY 1;
