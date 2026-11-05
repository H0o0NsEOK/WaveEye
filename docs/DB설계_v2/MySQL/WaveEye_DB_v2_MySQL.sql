-- WaveEye DB v2 · MySQL 8.0
-- 작성: 김석훈 · 2026-11-05
-- 기준: WaveEye 프로젝트 기획서 · 요구사항 정의서(2026-11-04)

SET NAMES utf8mb4;
SET time_zone = '+00:00';

-- 1. 회원 (users)
CREATE TABLE users (
  user_id            CHAR(36) NOT NULL PRIMARY KEY COMMENT '사용자 ID',
  created_at         DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '가입 일시'
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='회원';

-- 2. 동의 이력 (consent_records)
CREATE TABLE consent_records (
  consent_id         CHAR(36) NOT NULL DEFAULT (UUID()) PRIMARY KEY COMMENT '동의 ID',
  user_id            CHAR(36) NOT NULL COMMENT '사용자 ID',
  purpose            VARCHAR(20) NOT NULL COMMENT '동의 목적',
  text_version       VARCHAR(20) NOT NULL COMMENT '동의 문구 버전',
  consented_at       DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '동의 일시',
  withdrawn_at       DATETIME(3) COMMENT '철회 일시',
  CONSTRAINT ck_consent_records_1 CHECK (purpose IN ('VIDEO_UPLOAD', 'HEALTH_DATA', 'DEV_RETENTION')),
  CONSTRAINT ck_consent_records_2 CHECK (withdrawn_at IS NULL OR withdrawn_at >= consented_at),
  CONSTRAINT fk_consent_records_user_id FOREIGN KEY (user_id) REFERENCES users(user_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='동의 이력';
CREATE INDEX ix_consent_records_1 ON consent_records (user_id, purpose, consented_at DESC);

-- 3. 모델 버전 (model_versions)
CREATE TABLE model_versions (
  model_id           CHAR(36) NOT NULL DEFAULT (UUID()) PRIMARY KEY COMMENT '모델 ID',
  signal_type        VARCHAR(5) NOT NULL COMMENT '신호 종류',
  algorithm          VARCHAR(50) NOT NULL COMMENT '알고리즘',
  code_version       VARCHAR(50) NOT NULL COMMENT '코드 버전',
  weights_version    VARCHAR(100) NOT NULL DEFAULT 'NONE' COMMENT '가중치 버전',
  config             JSON NOT NULL COMMENT '설정',
  license_note       VARCHAR(500) COMMENT '이용 조건',
  is_active          TINYINT(1) NOT NULL DEFAULT 0 COMMENT '서비스 기본 모델 여부',
  created_at         DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '등록 일시',
  CONSTRAINT uq_model_versions_algorithm_code_version_weights_version UNIQUE (algorithm, code_version, weights_version),
  CONSTRAINT ck_model_versions_1 CHECK (signal_type IN ('HR', 'RR', 'HR_RR'))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='모델 버전';

-- 4. 측정 (measurements)
CREATE TABLE measurements (
  measurement_id     CHAR(36) NOT NULL DEFAULT (UUID()) PRIMARY KEY COMMENT '측정 ID',
  user_id            CHAR(36) NOT NULL COMMENT '사용자 ID',
  client_request_id  CHAR(36) NOT NULL COMMENT '클라이언트 요청 ID',
  status             VARCHAR(12) NOT NULL DEFAULT 'CREATED' COMMENT '측정 상태',
  capture_info       JSON COMMENT '촬영 환경',
  video_path         VARCHAR(500) NOT NULL COMMENT '영상 저장 경로',
  video_status       VARCHAR(15) NOT NULL DEFAULT 'PENDING' COMMENT '영상 보관 상태',
  file_size_bytes    BIGINT COMMENT '파일 크기(byte)',
  duration_sec       DECIMAL(6,2) COMMENT '영상 길이(초)',
  fps                DECIMAL(5,2) COMMENT '프레임률',
  width              SMALLINT COMMENT '가로 해상도',
  height             SMALLINT COMMENT '세로 해상도',
  consent_id         CHAR(36) COMMENT '개발용 보관 동의 ID',
  deleted_at         DATETIME(3) COMMENT '삭제 요청 일시',
  created_at         DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '측정 일시',
  CONSTRAINT uq_measurements_user_id_client_request_id UNIQUE (user_id, client_request_id),
  CONSTRAINT uq_measurements_video_path UNIQUE (video_path),
  CONSTRAINT ck_measurements_1 CHECK (status IN ('CREATED', 'UPLOADED', 'ANALYZING', 'COMPLETED', 'FAILED')),
  CONSTRAINT ck_measurements_2 CHECK (video_status IN ('PENDING', 'STORED', 'DELETED', 'DELETE_FAILED')),
  CONSTRAINT fk_measurements_user_id FOREIGN KEY (user_id) REFERENCES users(user_id) ON DELETE CASCADE,
  CONSTRAINT fk_measurements_consent_id FOREIGN KEY (consent_id) REFERENCES consent_records(consent_id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='측정';
CREATE INDEX ix_measurements_1 ON measurements (user_id, deleted_at, created_at DESC);
CREATE INDEX ix_measurements_2 ON measurements (video_status, created_at);

-- 5. 분석 작업 (analysis_jobs)
CREATE TABLE analysis_jobs (
  job_id             CHAR(36) NOT NULL DEFAULT (UUID()) PRIMARY KEY COMMENT '작업 ID',
  measurement_id     CHAR(36) NOT NULL COMMENT '측정 ID',
  hr_model_id        CHAR(36) NOT NULL COMMENT '심박수 모델 ID',
  rr_model_id        CHAR(36) NOT NULL COMMENT '호흡수 모델 ID',
  purpose            VARCHAR(10) NOT NULL DEFAULT 'SERVICE' COMMENT '작업 용도',
  status             VARCHAR(10) NOT NULL DEFAULT 'QUEUED' COMMENT '작업 상태',
  attempt_count      SMALLINT NOT NULL DEFAULT 0 COMMENT '시도 횟수',
  lease_expires_at   DATETIME(3) COMMENT '실행 유효기간 만료 일시',
  error_code         VARCHAR(50) COMMENT '오류 코드',
  processing_ms      INT COMMENT '분석 소요 시간(ms)',
  created_at         DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '접수 일시',
  finished_at        DATETIME(3) COMMENT '종료 일시',
  CONSTRAINT uq_analysis_jobs_measurement_id_hr_model_id_rr_model_id UNIQUE (measurement_id, hr_model_id, rr_model_id),
  CONSTRAINT ck_analysis_jobs_1 CHECK (status IN ('QUEUED', 'RUNNING', 'SUCCEEDED', 'FAILED')),
  CONSTRAINT ck_analysis_jobs_2 CHECK (purpose IN ('SERVICE', 'COMPARISON')),
  CONSTRAINT ck_analysis_jobs_3 CHECK (attempt_count >= 0),
  CONSTRAINT fk_analysis_jobs_measurement_id FOREIGN KEY (measurement_id) REFERENCES measurements(measurement_id) ON DELETE CASCADE,
  CONSTRAINT fk_analysis_jobs_hr_model_id FOREIGN KEY (hr_model_id) REFERENCES model_versions(model_id) ON DELETE RESTRICT,
  CONSTRAINT fk_analysis_jobs_rr_model_id FOREIGN KEY (rr_model_id) REFERENCES model_versions(model_id) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='분석 작업';
CREATE INDEX ix_analysis_jobs_1 ON analysis_jobs (status, created_at);
CREATE INDEX ix_analysis_jobs_2 ON analysis_jobs (status, lease_expires_at);

-- 6. 분석 구간 결과 (analysis_segments)
CREATE TABLE analysis_segments (
  segment_id         BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY COMMENT '구간 결과 ID',
  job_id             CHAR(36) NOT NULL COMMENT '작업 ID',
  signal_type        VARCHAR(2) NOT NULL COMMENT '신호 종류',
  start_ms           INT NOT NULL COMMENT '구간 시작(ms)',
  end_ms             INT NOT NULL COMMENT '구간 종료(ms)',
  value              DECIMAL(5,2) COMMENT '측정값',
  status             VARCHAR(5) NOT NULL COMMENT '구간 판정',
  signal_quality     DECIMAL(4,3) COMMENT '신호 품질 지표',
  hold_reason        VARCHAR(30) COMMENT '보류 사유',
  CONSTRAINT uq_analysis_segments_job_id_signal_type_start_ms UNIQUE (job_id, signal_type, start_ms),
  CONSTRAINT ck_analysis_segments_1 CHECK (signal_type IN ('HR', 'RR') AND status IN ('VALID', 'HOLD')),
  CONSTRAINT ck_analysis_segments_2 CHECK (end_ms > start_ms),
  CONSTRAINT ck_analysis_segments_3 CHECK (signal_quality IS NULL OR signal_quality BETWEEN 0 AND 1),
  CONSTRAINT ck_analysis_segments_4 CHECK ((status = 'VALID' AND value IS NOT NULL AND hold_reason IS NULL) OR (status = 'HOLD' AND value IS NULL AND hold_reason IS NOT NULL)),
  CONSTRAINT fk_analysis_segments_job_id FOREIGN KEY (job_id) REFERENCES analysis_jobs(job_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='분석 구간 결과';

-- 7. 측정 요약 (measurement_summaries)
CREATE TABLE measurement_summaries (
  job_id             CHAR(36) NOT NULL COMMENT '작업 ID',
  signal_type        VARCHAR(2) NOT NULL COMMENT '신호 종류',
  mean_value         DECIMAL(5,2) COMMENT '유효 구간 평균',
  valid_count        SMALLINT NOT NULL COMMENT '유효 구간 수',
  total_count        SMALLINT NOT NULL COMMENT '평가 대상 구간 수',
  valid_ratio        DECIMAL(4,3) GENERATED ALWAYS AS (IF(total_count = 0, 0, ROUND(valid_count / total_count, 3))) STORED NOT NULL COMMENT '유효 측정 비율',
  PRIMARY KEY (job_id, signal_type),
  CONSTRAINT ck_measurement_summaries_1 CHECK (signal_type IN ('HR', 'RR')),
  CONSTRAINT ck_measurement_summaries_2 CHECK (valid_count >= 0 AND valid_count <= total_count),
  CONSTRAINT fk_measurement_summaries_job_id FOREIGN KEY (job_id) REFERENCES analysis_jobs(job_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='측정 요약';

-- 8. 평가 데이터셋 (eval_datasets)
CREATE TABLE eval_datasets (
  dataset_id         CHAR(36) NOT NULL DEFAULT (UUID()) PRIMARY KEY COMMENT '데이터셋 ID',
  name               VARCHAR(100) NOT NULL COMMENT '데이터셋 이름',
  source_type        VARCHAR(10) NOT NULL COMMENT '출처 구분',
  has_hr_reference   TINYINT(1) NOT NULL COMMENT 'HR 정답 보유',
  has_rr_reference   TINYINT(1) NOT NULL COMMENT 'RR 정답 보유',
  approval_status    VARCHAR(10) NOT NULL DEFAULT 'PENDING' COMMENT '이용 승인 상태',
  license_note       VARCHAR(500) COMMENT '이용 조건',
  subject_count      INT COMMENT '피험자 수',
  created_at         DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '등록 일시',
  CONSTRAINT uq_eval_datasets_name UNIQUE (name),
  CONSTRAINT ck_eval_datasets_1 CHECK (source_type IN ('PUBLIC', 'COMPANY', 'INTERNAL')),
  CONSTRAINT ck_eval_datasets_2 CHECK (approval_status IN ('PENDING', 'APPROVED', 'REJECTED'))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='평가 데이터셋';

-- 9. 평가 결과 (eval_results)
CREATE TABLE eval_results (
  eval_id            CHAR(36) NOT NULL DEFAULT (UUID()) PRIMARY KEY COMMENT '평가 ID',
  model_id           CHAR(36) NOT NULL COMMENT '모델 ID',
  dataset_id         CHAR(36) NOT NULL COMMENT '데이터셋 ID',
  signal_type        VARCHAR(2) NOT NULL COMMENT '신호 종류',
  condition_name     VARCHAR(50) NOT NULL DEFAULT 'ALL' COMMENT '조건',
  mae                DECIMAL(6,3) COMMENT 'MAE(평균 절대 오차)',
  rmse               DECIMAL(6,3) COMMENT 'RMSE(평균 제곱근 오차)',
  valid_ratio        DECIMAL(4,3) COMMENT '유효 측정 비율',
  segment_count      INT NOT NULL COMMENT '평가 구간 수',
  subject_count      INT NOT NULL COMMENT '피험자 수',
  avg_processing_ms  INT COMMENT '평균 분석 시간(ms)',
  run_info           JSON COMMENT '실행 정보',
  evaluated_at       DATETIME(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3) COMMENT '평가 일시',
  CONSTRAINT uq_eval_results_model_id_dataset_id_signal_type_conditio UNIQUE (model_id, dataset_id, signal_type, condition_name),
  CONSTRAINT ck_eval_results_1 CHECK (signal_type IN ('HR', 'RR')),
  CONSTRAINT ck_eval_results_2 CHECK (valid_ratio IS NULL OR valid_ratio BETWEEN 0 AND 1),
  CONSTRAINT fk_eval_results_model_id FOREIGN KEY (model_id) REFERENCES model_versions(model_id) ON DELETE RESTRICT,
  CONSTRAINT fk_eval_results_dataset_id FOREIGN KEY (dataset_id) REFERENCES eval_datasets(dataset_id) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci COMMENT='평가 결과';

-- ------------------------------------------------------------------
-- 역할별 DB 계정 (RLS 대체). 비밀번호는 배포 환경 변수로 관리
-- ------------------------------------------------------------------
-- CREATE USER 'waveeye_api'@'%' IDENTIFIED BY '********';
-- GRANT SELECT, INSERT, UPDATE, DELETE ON waveeye.users TO 'waveeye_api'@'%';
-- GRANT SELECT, INSERT, UPDATE, DELETE ON waveeye.consent_records TO 'waveeye_api'@'%';
-- GRANT SELECT, INSERT, UPDATE, DELETE ON waveeye.measurements TO 'waveeye_api'@'%';
-- GRANT SELECT, INSERT ON waveeye.analysis_jobs TO 'waveeye_api'@'%';
-- GRANT SELECT ON waveeye.analysis_segments TO 'waveeye_api'@'%';
-- GRANT SELECT ON waveeye.measurement_summaries TO 'waveeye_api'@'%';
-- GRANT SELECT ON waveeye.model_versions TO 'waveeye_api'@'%';
--
-- CREATE USER 'waveeye_worker'@'%' IDENTIFIED BY '********';
-- GRANT SELECT, UPDATE ON waveeye.measurements TO 'waveeye_worker'@'%';
-- GRANT SELECT, UPDATE ON waveeye.analysis_jobs TO 'waveeye_worker'@'%';
-- GRANT SELECT, INSERT ON waveeye.analysis_segments TO 'waveeye_worker'@'%';
-- GRANT SELECT, INSERT ON waveeye.measurement_summaries TO 'waveeye_worker'@'%';
-- GRANT SELECT ON waveeye.model_versions TO 'waveeye_worker'@'%';
--
-- CREATE USER 'waveeye_dev'@'%' IDENTIFIED BY '********';
-- GRANT SELECT, INSERT, UPDATE ON waveeye.model_versions TO 'waveeye_dev'@'%';
-- GRANT SELECT, INSERT, UPDATE, DELETE ON waveeye.eval_datasets TO 'waveeye_dev'@'%';
-- GRANT SELECT, INSERT, UPDATE, DELETE ON waveeye.eval_results TO 'waveeye_dev'@'%';

-- ------------------------------------------------------------------
-- 분석 작업 확보 예시 (작업자, 한 트랜잭션)
-- ------------------------------------------------------------------
-- START TRANSACTION;
-- SELECT job_id INTO @job FROM analysis_jobs
--  WHERE (status = 'QUEUED' OR (status = 'RUNNING' AND lease_expires_at < UTC_TIMESTAMP(3)))
--    AND attempt_count < 3
--  ORDER BY created_at LIMIT 1
--  FOR UPDATE SKIP LOCKED;
-- UPDATE analysis_jobs
--    SET status = 'RUNNING', attempt_count = attempt_count + 1,
--        lease_expires_at = UTC_TIMESTAMP(3) + INTERVAL 5 MINUTE
--  WHERE job_id = @job;
-- COMMIT;
