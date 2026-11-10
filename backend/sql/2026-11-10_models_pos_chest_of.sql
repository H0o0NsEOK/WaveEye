-- ------------------------------------------------------------------
-- 실제 분석 모델 등록 (Supabase 대시보드 → SQL Editor 새 창에서 실행)
--
-- 왜 필요한가:
--   지금 활성 모델은 개발용 임시 모델(DEV_PLACEHOLDER, "실제 분석 결과가 아님")이다.
--   작업자가 실제 엔진(ai/engine/analyze.py)으로 분석하기 시작하면, 결과가 어떤 알고리즘·설정으로
--   나왔는지 기록이 맞아야 한다. 이 SQL은 임시 모델을 끄고 실제 모델 2개를 켠다.
--
-- 등록 내용:
--   HR: POS (rPPG-Toolbox의 POS_WANG 구현)      RR: 가슴 영역 optical flow 중앙값(엔진 자체 구현)
--   config: 구간 20초 · 간격 5초 · 최소 20초 (촬영 30초 기준, 팀 결정 2026-11-10)
--           작업자는 이 값을 엔진 설정으로 그대로 넘긴다(win_sec / hop_sec / min_seg_sec).
--
-- 영향:
--   - 이 SQL을 실행한 뒤 올라오는 측정부터 새 모델로 기록된다.
--   - 이미 대기 중인 작업은 임시 모델로 기록된 채 분석된다(분석 자체는 같은 엔진·같은 구간 설정).
--   - model_versions는 지우지 않는다(과거 결과 추적용). 임시 모델은 끄기만 한다.
--   - 여러 번 실행해도 안전하다.
--
-- ※ 알고리즘 이름·버전 표기는 초안이다. AI 담당이 바꾸자고 하면, 이 행을 고치지 말고
--   code_version을 올린 새 행을 추가한다(model_versions는 불변).
-- ------------------------------------------------------------------

BEGIN;

UPDATE public.model_versions
   SET is_active = false
 WHERE is_active
   AND (algorithm = 'DEV_PLACEHOLDER' OR signal_type IN ('HR', 'RR'));

INSERT INTO public.model_versions
       (signal_type, algorithm, code_version, weights_version, config, license_note, is_active)
VALUES ('HR', 'POS', 'engine-0.1', 'NONE',
        '{"win_sec": 20, "hop_sec": 5, "min_seg_sec": 20}'::jsonb,
        'rPPG-Toolbox(ubicomplab)의 POS_WANG 구현 사용. 이용 조건은 해당 저장소 라이선스 확인 필요', true),
       ('RR', 'CHEST_OF_MEDIAN', 'engine-0.1', 'NONE',
        '{"win_sec": 20, "hop_sec": 5, "min_seg_sec": 20}'::jsonb,
        '가슴 영역 Farneback optical flow 세로 성분 중앙값. OpenCV로 자체 구현', true)
ON CONFLICT (algorithm, code_version, weights_version) DO UPDATE SET is_active = true;

COMMIT;

-- 확인: HR·RR 모델이 is_active = true, DEV_PLACEHOLDER는 false여야 한다
SELECT signal_type, algorithm, code_version, config, is_active, created_at
  FROM public.model_versions
 ORDER BY is_active DESC, created_at DESC;
