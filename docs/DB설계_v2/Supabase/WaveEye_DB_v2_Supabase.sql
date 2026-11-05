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
  CONSTRAINT ck_consent_records_1 CHECK (purpose IN ('VIDEO_UPLOAD', 'HEALTH_DATA', 'DEV_RETENTION')),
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
  video_path         varchar(500) NOT NULL,
  video_status       varchar(15) NOT NULL DEFAULT 'PENDING',
  file_size_bytes    bigint,
  duration_sec       numeric(6,2),
  fps                numeric(5,2),
  width              smallint,
  height             smallint,
  consent_id         uuid,
  deleted_at         timestamptz,
  created_at         timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_measurements_user_id_client_request_id UNIQUE (user_id, client_request_id),
  CONSTRAINT uq_measurements_video_path UNIQUE (video_path),
  CONSTRAINT ck_measurements_1 CHECK (status IN ('CREATED', 'UPLOADED', 'ANALYZING', 'COMPLETED', 'FAILED')),
  CONSTRAINT ck_measurements_2 CHECK (video_status IN ('PENDING', 'STORED', 'DELETED', 'DELETE_FAILED')),
  CONSTRAINT fk_measurements_user_id FOREIGN KEY (user_id) REFERENCES auth.users(id) ON DELETE CASCADE,
  CONSTRAINT fk_measurements_consent_id FOREIGN KEY (consent_id) REFERENCES consent_records(consent_id) ON DELETE SET NULL
);
COMMENT ON TABLE public.measurements IS '측정 - 측정 1회와 그 영상의 Storage 경로·메타데이터·보관 상태';
CREATE INDEX ix_measurements_1 ON public.measurements (user_id, created_at DESC) WHERE deleted_at IS NULL;
CREATE INDEX ix_measurements_2 ON public.measurements (video_status, created_at) WHERE video_status IN ('PENDING', 'DELETE_FAILED');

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
REVOKE INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public FROM anon, authenticated;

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
