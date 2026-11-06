-- ------------------------------------------------------------------
-- 개발용 임시 모델 등록 (Supabase 대시보드 → SQL Editor에서 실행)
--
-- 왜 필요한가:
--   분석 작업(analysis_jobs)은 hr_model_id·rr_model_id가 필수(NOT NULL + FK)라서
--   활성 모델이 하나도 없으면 업로드 확인 API가 503(ANALYSIS_UNAVAILABLE)을 돌려준다.
--   AI 담당이 실제 모델 정보를 주기 전까지 이 임시 모델로 흐름을 테스트한다.
--
-- 안전장치:
--   - 활성 모델이 이미 하나라도 있으면 아무것도 넣지 않는다(WHERE NOT EXISTS).
--   - 여러 번 실행해도 같은 행이 중복되지 않는다(ON CONFLICT DO NOTHING).
--
-- 실제 모델로 바꿀 때:
--   model_versions는 지우지 않고(과거 결과 추적용, FK RESTRICT) 비활성화만 한다.
--     UPDATE public.model_versions SET is_active = false WHERE algorithm = 'DEV_PLACEHOLDER';
--   그다음 실제 모델 행을 추가하고 is_active = true로 바꾼다.
-- ------------------------------------------------------------------

INSERT INTO public.model_versions
       (signal_type, algorithm, code_version, weights_version, config, license_note, is_active)
SELECT 'HR_RR',
       'DEV_PLACEHOLDER',
       '0.0.1',
       'NONE',
       '{"segment_sec": 10, "step_sec": 5}'::jsonb,   -- 구간 길이·이동 간격(임시값, AI 담당과 확정 필요)
       '개발용 임시 모델. 실제 분석 결과가 아님',
       true
 WHERE NOT EXISTS (SELECT 1 FROM public.model_versions WHERE is_active)
ON CONFLICT DO NOTHING;

-- 확인: 활성 모델 목록
SELECT model_id, signal_type, algorithm, code_version, is_active, created_at
  FROM public.model_versions
 ORDER BY created_at DESC;
