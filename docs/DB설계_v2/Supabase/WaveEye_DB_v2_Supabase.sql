-- WaveEye DB v2 · Supabase (PostgreSQL)
-- 작성: 김석훈 · 2026-11-05
-- 기준: WaveEye 프로젝트 기획서 · 요구사항 정의서(2026-11-04)

-- 1. 동의 이력 (consent_records)
CREATE TABLE public.consent_records (
  consent_id         uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  user_id            uuid NOT NULL,
  purpose            varchar(20) NOT NULL,
  text_version       varchar(20) NOT NULL,
  consented_at       timestamptz NOT NULL DEFAULT now(),
  withdrawn_at       timestamptz,
  CONSTRAINT ck_consent_records_1 CHECK (purpose IN ('VIDEO_UPLOAD', 'HEALTH_DATA', 'DEV_RETENTION', 'AI_SUMMARY')),  -- AI_SUMMARY: 2026-11-20 AI 리포트 해설
  CONSTRAINT ck_consent_records_2 CHECK (withdrawn_at IS NULL OR withdrawn_at >= consented_at),
  CONSTRAINT fk_consent_records_user_id FOREIGN KEY (user_id) REFERENCES auth.users(id) ON DELETE CASCADE
);
COMMENT ON TABLE public.consent_records IS '동의 이력 - 목적별 동의·문구 버전·철회 시각 기록';
CREATE INDEX ix_consent_records_1 ON public.consent_records (user_id, purpose, consented_at DESC);

-- 2. 모델 버전 (model_versions)
CREATE TABLE public.model_versions (
  model_id           uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  signal_type        varchar(5) NOT NULL,
  algorithm          varchar(50) NOT NULL,
  code_version       varchar(50) NOT NULL,
  weights_version    varchar(100) NOT NULL DEFAULT 'NONE',
  config             jsonb NOT NULL,
  license_note       text,
  is_active          boolean NOT NULL DEFAULT false,
  created_at         timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_model_versions_algorithm_code_version_weights_version UNIQUE (algorithm, code_version, weights_version),
  CONSTRAINT ck_model_versions_1 CHECK (signal_type IN ('HR', 'RR', 'HR_RR'))
);
COMMENT ON TABLE public.model_versions IS '모델 버전 - 알고리즘·코드·가중치 버전과 설정, 이용 조건 기록';
CREATE UNIQUE INDEX uq_model_versions_1 ON public.model_versions (signal_type) WHERE is_active;

-- 3. 측정 (measurements)
CREATE TABLE public.measurements (
  measurement_id     uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  user_id            uuid NOT NULL,
  client_request_id  uuid NOT NULL,
  status             varchar(12) NOT NULL DEFAULT 'CREATED',
  capture_info       jsonb,
  video_path         varchar(500),                -- 영상 없음(NONE)일 때만 NULL (2026-11-13, 휴대폰 분석)
  video_status       varchar(15) NOT NULL DEFAULT 'PENDING',
  file_size_bytes    bigint,
  duration_sec       numeric(6,2),
  fps                numeric(5,2),
  width              smallint,
  height             smallint,
  consent_id         uuid,
  deleted_at         timestamptz,
  created_at         timestamptz NOT NULL DEFAULT now(),
  measured_at        timestamptz NOT NULL DEFAULT now(),   -- 2026-11-23: 앱이 측정을 시작한 시각(목록·날짜별 평균·AI 리포트 기준)
  context_tags       varchar(20)[] NOT NULL DEFAULT '{}',  -- 2026-11-24: 측정 메모 - 사용자가 고른 상황 태그(없으면 빈 배열)
  condition_score    smallint,                             -- 2026-11-24: 측정 메모 - 사용자가 고른 컨디션 1~5(고르지 않으면 NULL)
  CONSTRAINT uq_measurements_user_id_client_request_id UNIQUE (user_id, client_request_id),
  CONSTRAINT uq_measurements_video_path UNIQUE (video_path),
  CONSTRAINT ck_measurements_1 CHECK (status IN ('CREATED', 'UPLOADED', 'ANALYZING', 'COMPLETED', 'FAILED')),
  CONSTRAINT ck_measurements_2 CHECK (video_status IN ('PENDING', 'STORED', 'DELETED', 'DELETE_FAILED', 'NONE')),
  CONSTRAINT ck_measurements_3 CHECK ((video_status = 'NONE') = (video_path IS NULL)),   -- 2026-11-13: 영상 없음 ⇔ 경로 없음
  CONSTRAINT ck_measurements_4 CHECK (measured_at BETWEEN created_at - interval '25 hours' AND created_at + interval '10 minutes'),   -- 2026-11-23
  CONSTRAINT ck_measurements_5 CHECK (context_tags <@ ARRAY['EXERCISE', 'CAFFEINE', 'SLEEP_LACK', 'TENSE', 'AFTER_MEAL', 'RESTED']::varchar(20)[]),   -- 2026-11-24
  CONSTRAINT ck_measurements_6 CHECK (condition_score BETWEEN 1 AND 5),   -- 2026-11-24
  CONSTRAINT fk_measurements_user_id FOREIGN KEY (user_id) REFERENCES auth.users(id) ON DELETE CASCADE,
  CONSTRAINT fk_measurements_consent_id FOREIGN KEY (consent_id) REFERENCES consent_records(consent_id) ON DELETE SET NULL
);
COMMENT ON TABLE public.measurements IS '측정 - 측정 1회와 그 영상의 Storage 경로·메타데이터·보관 상태';
CREATE INDEX ix_measurements_1 ON public.measurements (user_id, created_at DESC) WHERE deleted_at IS NULL;
CREATE INDEX ix_measurements_2 ON public.measurements (video_status, created_at) WHERE video_status IN ('PENDING', 'DELETE_FAILED');
CREATE INDEX ix_measurements_3 ON public.measurements (user_id, measured_at DESC) WHERE deleted_at IS NULL;   -- 2026-11-23

-- 4. 분석 작업 (analysis_jobs)
CREATE TABLE public.analysis_jobs (
  job_id             uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  measurement_id     uuid NOT NULL,
  hr_model_id        uuid NOT NULL,
  rr_model_id        uuid NOT NULL,
  purpose            varchar(10) NOT NULL DEFAULT 'SERVICE',
  status             varchar(10) NOT NULL DEFAULT 'QUEUED',
  attempt_count      smallint NOT NULL DEFAULT 0,
  lease_expires_at   timestamptz,
  error_code         varchar(50),
  processing_ms      integer,
  created_at         timestamptz NOT NULL DEFAULT now(),
  finished_at        timestamptz,
  CONSTRAINT uq_analysis_jobs_measurement_id_hr_model_id_rr_model_id UNIQUE (measurement_id, hr_model_id, rr_model_id),
  CONSTRAINT ck_analysis_jobs_1 CHECK (status IN ('QUEUED', 'RUNNING', 'SUCCEEDED', 'FAILED')),
  CONSTRAINT ck_analysis_jobs_2 CHECK (purpose IN ('SERVICE', 'COMPARISON')),
  CONSTRAINT ck_analysis_jobs_3 CHECK (attempt_count >= 0),
  CONSTRAINT fk_analysis_jobs_measurement_id FOREIGN KEY (measurement_id) REFERENCES measurements(measurement_id) ON DELETE CASCADE,
  CONSTRAINT fk_analysis_jobs_hr_model_id FOREIGN KEY (hr_model_id) REFERENCES model_versions(model_id) ON DELETE RESTRICT,
  CONSTRAINT fk_analysis_jobs_rr_model_id FOREIGN KEY (rr_model_id) REFERENCES model_versions(model_id) ON DELETE RESTRICT
);
COMMENT ON TABLE public.analysis_jobs IS '분석 작업 - 비동기 분석 작업의 상태·재시도·복구';
CREATE UNIQUE INDEX uq_analysis_jobs_1 ON public.analysis_jobs (measurement_id) WHERE purpose = 'SERVICE';
CREATE INDEX ix_analysis_jobs_2 ON public.analysis_jobs (created_at) WHERE status = 'QUEUED';
CREATE INDEX ix_analysis_jobs_3 ON public.analysis_jobs (lease_expires_at) WHERE status = 'RUNNING';

-- 5. 분석 구간 결과 (analysis_segments)
CREATE TABLE public.analysis_segments (
  segment_id         bigint NOT NULL GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  job_id             uuid NOT NULL,
  signal_type        varchar(2) NOT NULL,
  start_ms           integer NOT NULL,
  end_ms             integer NOT NULL,
  value              numeric(5,2),
  status             varchar(5) NOT NULL,
  signal_quality     numeric(4,3),
  hold_reason        varchar(30),
  CONSTRAINT uq_analysis_segments_job_id_signal_type_start_ms UNIQUE (job_id, signal_type, start_ms),
  CONSTRAINT ck_analysis_segments_1 CHECK (signal_type IN ('HR', 'RR') AND status IN ('VALID', 'HOLD')),
  CONSTRAINT ck_analysis_segments_2 CHECK (end_ms > start_ms),
  CONSTRAINT ck_analysis_segments_3 CHECK (signal_quality IS NULL OR signal_quality BETWEEN 0 AND 1),
  CONSTRAINT ck_analysis_segments_4 CHECK ((status = 'VALID' AND value IS NOT NULL AND hold_reason IS NULL) OR (status = 'HOLD' AND value IS NULL AND hold_reason IS NOT NULL)),
  CONSTRAINT fk_analysis_segments_job_id FOREIGN KEY (job_id) REFERENCES analysis_jobs(job_id) ON DELETE CASCADE
);
COMMENT ON TABLE public.analysis_segments IS '분석 구간 결과 - 구간별 HR·RR 값과 VALID/HOLD 판정';

-- 6. 측정 요약 (measurement_summaries)
CREATE TABLE public.measurement_summaries (
  job_id             uuid NOT NULL,
  signal_type        varchar(2) NOT NULL,
  mean_value         numeric(5,2),
  valid_count        smallint NOT NULL,
  total_count        smallint NOT NULL,
  valid_ratio        numeric(4,3) GENERATED ALWAYS AS (CASE WHEN total_count = 0 THEN 0 ELSE round(valid_count::numeric / total_count, 3) END) STORED NOT NULL,
  PRIMARY KEY (job_id, signal_type),
  CONSTRAINT ck_measurement_summaries_1 CHECK (signal_type IN ('HR', 'RR')),
  CONSTRAINT ck_measurement_summaries_2 CHECK (valid_count >= 0 AND valid_count <= total_count),
  CONSTRAINT fk_measurement_summaries_job_id FOREIGN KEY (job_id) REFERENCES analysis_jobs(job_id) ON DELETE CASCADE
);
COMMENT ON TABLE public.measurement_summaries IS '측정 요약 - 신호별 유효 구간 평균과 유효 측정 비율';

-- 7. 평가 데이터셋 (eval_datasets)
CREATE TABLE public.eval_datasets (
  dataset_id         uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  name               varchar(100) NOT NULL,
  source_type        varchar(10) NOT NULL,
  has_hr_reference   boolean NOT NULL,
  has_rr_reference   boolean NOT NULL,
  approval_status    varchar(10) NOT NULL DEFAULT 'PENDING',
  license_note       text,
  subject_count      integer,
  created_at         timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_eval_datasets_name UNIQUE (name),
  CONSTRAINT ck_eval_datasets_1 CHECK (source_type IN ('PUBLIC', 'COMPANY', 'INTERNAL')),
  CONSTRAINT ck_eval_datasets_2 CHECK (approval_status IN ('PENDING', 'APPROVED', 'REJECTED'))
);
COMMENT ON TABLE public.eval_datasets IS '평가 데이터셋 - 평가용 데이터셋의 출처·정답 보유·이용 승인 상태';

-- 8. 평가 결과 (eval_results)
CREATE TABLE public.eval_results (
  eval_id            uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  model_id           uuid NOT NULL,
  dataset_id         uuid NOT NULL,
  signal_type        varchar(2) NOT NULL,
  condition_name     varchar(50) NOT NULL DEFAULT 'ALL',
  mae                numeric(6,3),
  rmse               numeric(6,3),
  valid_ratio        numeric(4,3),
  segment_count      integer NOT NULL,
  subject_count      integer NOT NULL,
  avg_processing_ms  integer,
  run_info           jsonb,
  evaluated_at       timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_eval_results_model_id_dataset_id_signal_type_conditio UNIQUE (model_id, dataset_id, signal_type, condition_name),
  CONSTRAINT ck_eval_results_1 CHECK (signal_type IN ('HR', 'RR')),
  CONSTRAINT ck_eval_results_2 CHECK (valid_ratio IS NULL OR valid_ratio BETWEEN 0 AND 1),
  CONSTRAINT fk_eval_results_model_id FOREIGN KEY (model_id) REFERENCES model_versions(model_id) ON DELETE RESTRICT,
  CONSTRAINT fk_eval_results_dataset_id FOREIGN KEY (dataset_id) REFERENCES eval_datasets(dataset_id) ON DELETE RESTRICT
);
COMMENT ON TABLE public.eval_results IS '평가 결과 - 모델·데이터셋·신호·조건별 MAE·RMSE·유효 비율';
CREATE INDEX ix_eval_results_1 ON public.eval_results (dataset_id);

-- ------------------------------------------------------------------
-- RLS: 사용자는 본인 데이터 조회만, 쓰기는 service_role(서버)만
-- (service_role은 RLS를 우회하므로 쓰기 정책을 따로 두지 않는다)
-- ------------------------------------------------------------------
ALTER TABLE public.consent_records ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.model_versions ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.measurements ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.analysis_jobs ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.analysis_segments ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.measurement_summaries ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.eval_datasets ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.eval_results ENABLE ROW LEVEL SECURITY;

CREATE POLICY consent_select_own ON public.consent_records
  FOR SELECT TO authenticated USING (user_id = (SELECT auth.uid()));

CREATE POLICY measurement_select_own ON public.measurements
  FOR SELECT TO authenticated USING (user_id = (SELECT auth.uid()) AND deleted_at IS NULL);

CREATE POLICY job_select_own ON public.analysis_jobs
  FOR SELECT TO authenticated USING (
    EXISTS (SELECT 1 FROM public.measurements m
             WHERE m.measurement_id = analysis_jobs.measurement_id
               AND m.user_id = (SELECT auth.uid()) AND m.deleted_at IS NULL));

CREATE POLICY segment_select_own ON public.analysis_segments
  FOR SELECT TO authenticated USING (
    EXISTS (SELECT 1 FROM public.analysis_jobs j
              JOIN public.measurements m ON m.measurement_id = j.measurement_id
             WHERE j.job_id = analysis_segments.job_id
               AND m.user_id = (SELECT auth.uid()) AND m.deleted_at IS NULL));

CREATE POLICY summary_select_own ON public.measurement_summaries
  FOR SELECT TO authenticated USING (
    EXISTS (SELECT 1 FROM public.analysis_jobs j
              JOIN public.measurements m ON m.measurement_id = j.measurement_id
             WHERE j.job_id = measurement_summaries.job_id
               AND m.user_id = (SELECT auth.uid()) AND m.deleted_at IS NULL));

CREATE POLICY model_select_all ON public.model_versions
  FOR SELECT TO authenticated USING (true);
-- eval_datasets, eval_results: 정책 없음 = authenticated·anon 접근 불가

-- 사용자 테이블 권한: 조회만
-- (2026-11-25) TRUNCATE·TRIGGER·REFERENCES·MAINTAIN과 시퀀스 권한도 회수하고, 앞으로 만들 표·시퀀스에도 같은 기본값을 둔다
REVOKE INSERT, UPDATE, DELETE, TRUNCATE, TRIGGER, REFERENCES, MAINTAIN ON ALL TABLES IN SCHEMA public FROM anon, authenticated;
REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM anon, authenticated;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  REVOKE INSERT, UPDATE, DELETE, TRUNCATE, TRIGGER, REFERENCES, MAINTAIN ON TABLES FROM anon, authenticated;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  REVOKE ALL ON SEQUENCES FROM anon, authenticated;

-- ------------------------------------------------------------------
-- 분석 작업 확보 함수 (작업자 전용, FOR UPDATE SKIP LOCKED)
-- ------------------------------------------------------------------
CREATE OR REPLACE FUNCTION public.claim_next_job(p_lease_seconds integer DEFAULT 300)
RETURNS SETOF public.analysis_jobs
LANGUAGE sql
SECURITY INVOKER
SET search_path = ''
AS $$
  UPDATE public.analysis_jobs j
     SET status = 'RUNNING',
         attempt_count = j.attempt_count + 1,
         lease_expires_at = now() + make_interval(secs => p_lease_seconds)
   WHERE j.job_id = (
         SELECT q.job_id FROM public.analysis_jobs q
          WHERE (q.status = 'QUEUED'
                 OR (q.status = 'RUNNING' AND q.lease_expires_at < now()))
            AND q.attempt_count < 3
          ORDER BY q.created_at
          LIMIT 1
          FOR UPDATE SKIP LOCKED)
  RETURNING j.*;
$$;
REVOKE EXECUTE ON FUNCTION public.claim_next_job(integer) FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.claim_next_job(integer) TO service_role;

-- ------------------------------------------------------------------
-- Storage: 비공개 버킷 + 본인 폴더({user_id}/...)에만 업로드·조회
-- ------------------------------------------------------------------
INSERT INTO storage.buckets (id, name, public, file_size_limit, allowed_mime_types)
VALUES ('measurement-videos', 'measurement-videos', false, 104857600,
        ARRAY['video/mp4', 'video/quicktime'])
ON CONFLICT (id) DO NOTHING;

CREATE POLICY video_insert_own ON storage.objects
  FOR INSERT TO authenticated
  WITH CHECK (bucket_id = 'measurement-videos'
              AND (storage.foldername(name))[1] = (SELECT auth.uid())::text);

CREATE POLICY video_select_own ON storage.objects
  FOR SELECT TO authenticated
  USING (bucket_id = 'measurement-videos'
         AND (storage.foldername(name))[1] = (SELECT auth.uid())::text);
-- 삭제는 서버(service_role)만 수행

-- ------------------------------------------------------------------
-- 분석 작업자 전용 함수 (2026-11-06 추가, 적용 스크립트: backend/sql/2026-11-06_worker_functions.sql)
-- 작업자는 DB에 직접 접속해 이 함수만 호출한다. 규칙(삭제 확인·한 트랜잭션 저장·재시도)은 함수 안에 있다.
-- attempt_count는 작업을 받을 때의 값을 계속 넘긴다(lease를 놓친 작업자의 늦은 저장을 막는 확인값).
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
--     {"signal_type":"HR","start_ms":5000,"end_ms":15000,"value":null,"status":"HOLD","signal_quality":0.2,"hold_reason":"LOW_PERIODICITY"},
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



-- ------------------------------------------------------------------
-- 분석 작업자 전용 계정 (2026-11-11, 적용 스크립트: backend/sql/2026-11-11_worker_role.sql)
-- 작업자(Colab)가 postgres·service_role 대신 쓰는 최소 권한 계정.
--   - 작업 함수 4개를 SECURITY DEFINER로 바꿔, 함수 안에서만 테이블을 다루게 한다(작업자 역할에는 테이블 권한 없음).
--   - DB 역할 waveeye_worker: 함수 4개 실행만. 비밀번호는 스크립트가 SCRAM 해시로 설정(이 파일에는 없음).
--   - Storage: 작업자 전용 Auth 사용자만 측정 영상을 읽을 수 있는 정책 video_select_worker.
--     사용자 ID는 환경마다 달라 backend/scripts/setup-worker-account.ps1이 만든다.
-- ------------------------------------------------------------------
ALTER FUNCTION public.worker_claim_job(integer)                         SECURITY DEFINER;
ALTER FUNCTION public.worker_extend_lease(uuid, integer, integer)       SECURITY DEFINER;
ALTER FUNCTION public.worker_save_result(uuid, integer, jsonb, integer) SECURITY DEFINER;
ALTER FUNCTION public.worker_fail_job(uuid, integer, varchar, boolean)  SECURITY DEFINER;

CREATE ROLE waveeye_worker LOGIN NOINHERIT CONNECTION LIMIT 8;
ALTER ROLE waveeye_worker SET statement_timeout = '60s';
GRANT USAGE ON SCHEMA public TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_claim_job(integer)                         TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_extend_lease(uuid, integer, integer)       TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_save_result(uuid, integer, jsonb, integer) TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_fail_job(uuid, integer, varchar, boolean)  TO waveeye_worker;

-- (환경별로 스크립트가 생성) 작업자 Auth 사용자만 측정 영상 읽기
-- CREATE POLICY video_select_worker ON storage.objects FOR SELECT TO authenticated
--   USING (bucket_id = 'measurement-videos' AND (SELECT auth.uid()) = '<작업자 Auth 사용자 ID>'::uuid);

-- ============================================================
-- 추가(2026-11-20): AI 리포트 해설 — backend/sql/2026-11-20_ai_report.sql로 적용
-- ============================================================
-- 9. AI 리포트 해설 (ai_report_summaries)
-- 같은 기록의 해설은 다시 호출하지 않고 재사용하고, 하루 호출 한도를 센다. 동의 종류 AI_SUMMARY는 1번 표 제약에 추가함.
-- 사용자(authenticated)는 본인 해설 조회만 가능하고, 쓰기는 백엔드만 한다. 탈퇴하면 auth.users FK의 CASCADE로 함께 삭제된다.
CREATE TABLE public.ai_report_summaries (
  summary_id         uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  user_id            uuid NOT NULL,
  period_from        date NOT NULL,
  period_to          date NOT NULL,
  input_hash         varchar(64) NOT NULL,
  input              jsonb NOT NULL,
  summary            text NOT NULL,
  source             varchar(10) NOT NULL,
  model              varchar(50) NOT NULL,
  prompt_version     varchar(20) NOT NULL,
  created_at         timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT ck_ai_report_summaries_1 CHECK (source IN ('AI', 'FALLBACK')),
  CONSTRAINT ck_ai_report_summaries_2 CHECK (period_to >= period_from),
  CONSTRAINT fk_ai_report_summaries_user_id FOREIGN KEY (user_id) REFERENCES auth.users(id) ON DELETE CASCADE
);
COMMENT ON TABLE public.ai_report_summaries IS 'AI 리포트 해설 - 기간 통계(입력)와 Claude 해설(출력) 저장·재사용, 하루 한도 집계';
COMMENT ON COLUMN public.ai_report_summaries.input_hash IS '기간·입력 숫자의 SHA-256. 같은 기록이면 다시 호출하지 않는다';
COMMENT ON COLUMN public.ai_report_summaries.input IS 'Claude에 보낸 숫자(유효 측정 횟수·평균·최고·최저 심박·평균 호흡·지난주 대비 차이). 메모·이메일 등은 보내지 않는다';
COMMENT ON COLUMN public.ai_report_summaries.source IS 'AI = 검사를 통과한 Claude 해설 / FALLBACK = 두 번 모두 검사에 걸려 서버가 만든 기본 문구';
COMMENT ON COLUMN public.ai_report_summaries.prompt_version IS '지시문 버전(예: v4). 지시문을 바꾸면 올려서 옛 해설을 재사용하지 않게 한다';
CREATE UNIQUE INDEX ux_ai_report_summaries_1 ON public.ai_report_summaries (user_id, input_hash, prompt_version);
CREATE INDEX ix_ai_report_summaries_1 ON public.ai_report_summaries (created_at);

ALTER TABLE public.ai_report_summaries ENABLE ROW LEVEL SECURITY;
CREATE POLICY ai_summary_select_own ON public.ai_report_summaries
  FOR SELECT TO authenticated USING (user_id = (SELECT auth.uid()));
REVOKE INSERT, UPDATE, DELETE, TRUNCATE, TRIGGER, REFERENCES, MAINTAIN ON public.ai_report_summaries FROM anon, authenticated;
