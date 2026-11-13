-- ------------------------------------------------------------------
-- 휴대폰 분석 결과 저장 준비 (2026-11-13, 브랜치 feature/device-result)
-- Supabase 대시보드 → SQL Editor → 새 쿼리 창에 전체를 붙여 넣고 Run
--
-- 왜 필요한가:
--   팀 결정(2026-11-13, C안): 심박수는 휴대폰 안에서 분석한다. 그 결과를 지금과 같은 테이블
--   (analysis_jobs → analysis_segments → measurement_summaries)에 저장하려면, DB가
--   "영상이 처음부터 없는 측정"과 "휴대폰 분석 모델"을 표현할 수 있어야 한다.
--
-- 바꾸는 것 3가지:
--   1) measurements.video_status에 'NONE'(영상 없음) 추가
--        지금은 PENDING / STORED / DELETED / DELETE_FAILED뿐이라 "영상을 올리지 않는 측정"을 나타낼 수 없다.
--   2) measurements.video_path를 비워 둘 수 있게(NULL 허용) + 규칙 1개
--        규칙: 영상 없음(NONE)이면 반드시 비어 있고, 그 밖의 상태면 반드시 있어야 한다.
--        (가짜 경로를 넣으면 영상 정리 작업이 없는 파일을 지우려 하므로 비워 둔다.
--         UNIQUE 제약은 NULL끼리 겹쳐도 괜찮아서 그대로 둔다.)
--   3) 휴대폰 분석 모델 1줄 등록 (HR_RR / ONDEVICE_POS / analysis-0.1)
--        분석 작업에는 어떤 모델로 계산했는지가 꼭 기록되어야 한다(hr_model_id·rr_model_id 필수).
--        활성(is_active)으로 켜지 않는다: 활성 모델은 서버가 분석 대기 작업을 만들 때 고르는 기준이라,
--        켜면 서버 분석에 섞일 수 있다. 백엔드는 이 모델을 이름(algorithm + code_version)으로 찾는다.
--
-- 영향:
--   - 기존 데이터와 지금 동작에는 영향이 없다(허용하는 값을 늘리고 새 행을 하나 넣을 뿐).
--     실행 전 확인(2026-11-13): 측정 46건 모두 video_status = DELETED, video_path가 빈 행 0건.
--   - DB 함수 worker_claim_job은 video_path를 읽기만 하고, 휴대폰 분석 측정에는 대기 작업이 생기지 않아 영향 없음.
--   - 여러 번 실행해도 결과가 같다(이미 바뀐 것은 다시 바꾸지 않음).
--   - 실행 후 스키마 정본(docs/DB설계_v2/Supabase/WaveEye_DB_v2_Supabase.sql)과 명세서(docx/xlsx)를 함께 맞춘다.
-- ------------------------------------------------------------------

BEGIN;

-- 1) 영상 상태에 'NONE'(영상 없음) 추가: 제약은 고칠 수 없어서 지우고 같은 이름으로 다시 만든다
ALTER TABLE public.measurements DROP CONSTRAINT IF EXISTS ck_measurements_2;
ALTER TABLE public.measurements ADD CONSTRAINT ck_measurements_2
  CHECK (video_status IN ('PENDING', 'STORED', 'DELETED', 'DELETE_FAILED', 'NONE'));

-- 2) 영상 경로 NULL 허용 + "영상 없음일 때만 비움" 규칙
ALTER TABLE public.measurements ALTER COLUMN video_path DROP NOT NULL;
ALTER TABLE public.measurements DROP CONSTRAINT IF EXISTS ck_measurements_3;
ALTER TABLE public.measurements ADD CONSTRAINT ck_measurements_3
  CHECK ((video_status = 'NONE') = (video_path IS NULL));

-- 3) 휴대폰 분석 모델 (활성화하지 않음)
INSERT INTO public.model_versions
       (signal_type, algorithm, code_version, weights_version, config, license_note, is_active)
VALUES ('HR_RR', 'ONDEVICE_POS', 'analysis-0.1', 'NONE',
        '{"win_sec": 20, "hop_sec": 5, "min_seg_sec": 20, "resample": "linear", "hr": "POS", "rr": "NOT_MEASURED", "source": "shared/WaveEye.Analysis"}'::jsonb,
        '휴대폰 분석(앱 안의 C# 라이브러리, 서버 엔진 engine-0.1의 계산을 옮김). HR은 rPPG-Toolbox(ubicomplab) POS_WANG을 옮긴 것으로 이용 조건은 해당 저장소 라이선스 확인 필요. RR은 휴대폰 방법 결정 전이라 측정하지 않음',
        false)
ON CONFLICT (algorithm, code_version, weights_version) DO NOTHING;

COMMIT;

-- 확인 1: 제약 3개 (ck_measurements_2에 NONE, ck_measurements_3 새로 생김)
SELECT conname, pg_get_constraintdef(oid) AS definition
  FROM pg_constraint
 WHERE conrelid = 'public.measurements'::regclass AND conname LIKE 'ck_measurements_%'
 ORDER BY conname;

-- 확인 2: video_path가 NULL 허용(YES)인지
SELECT is_nullable FROM information_schema.columns
 WHERE table_schema = 'public' AND table_name = 'measurements' AND column_name = 'video_path';

-- 확인 3: 휴대폰 분석 모델이 is_active = false로 1줄 있고, 서버 모델(POS·CHEST_OF_MEDIAN)은 그대로 true
SELECT signal_type, algorithm, code_version, is_active, created_at
  FROM public.model_versions
 ORDER BY created_at;
