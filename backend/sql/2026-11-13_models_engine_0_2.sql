-- ------------------------------------------------------------------
-- 분석 모델 버전 올리기: engine-0.1 → engine-0.2 (2026-11-13)
-- Supabase 대시보드 → SQL Editor → 새 쿼리 창에 전체를 붙여 넣고 Run
--
-- 왜 필요한가:
--   AI 담당이 분석 엔진(ai/engine/analyze.py)을 고쳐 main에 병합했다(PR #28, 2026-11-13 11:00).
--   분석 서버(Colab 노트북)는 다시 켤 때 main을 받아 오므로, 그때부터 계산 방식이 바뀐다.
--   그런데 DB에 켜진 모델은 그대로 engine-0.1이라, 새 계산 결과가 옛 버전 이름으로 기록된다.
--   팀 규칙: model_versions는 고치지 않고, 계산이 바뀌면 code_version을 올린 새 행을 추가한다.
--
-- 엔진 변경 내용 (PR #28):
--   HR(POS):  계산은 같음. 얼굴 검출만 바뀜 → 얼굴 상자·구간별 얼굴 인식률이 달라져 결과가 조금 달라질 수 있음
--             - 밝기 보정(equalizeHist) 없이 먼저 찾고, 못 찾으면 보정 후 다시 찾기 (옆 조명에서 보정이 얼굴을 지우던 문제)
--             - scaleFactor 1.1 → 1.05, 최소 크기 = 축소 영상 가로의 1/4
--   RR(가슴 움직임): 최고점 고르는 방식이 바뀜
--             - 대역 아래쪽 0.10 → 0.12Hz (분당 6 → 7.2회)
--             - 주파수별 힘을 주파수로 나눠(1/f 가중, peak_weight = 1.0) 기본 호흡을 고르고 배수 값을 덜 고름
--   AI 담당이 직접 영상을 찍어 시험함. 백엔드 비교(2026-11-13, 정답지 5개): 호흡 판정 변화 없음(값 0.1~0.3 낮아짐),
--   얼굴이 작게 찍힌 합성 영상은 옛 엔진 실패(0/3) → 새 엔진 성공(3/3), 분석 시간 약 30% 단축.
--
-- config에 RR 설정(rr)을 함께 적는다:
--   분석 서버는 모델 config 중 엔진 설정 이름(win_sec, hop_sec, min_seg_sec, hr, rr 등)을 엔진에 그대로 넘긴다.
--   그래서 여기에 적은 값이 기록이 되고, 나중에 엔진 기본값이 바뀌어도 이 버전의 계산은 이 값으로 고정된다.
--
-- ※ 실행 순서 (기록과 실제 계산이 어긋나지 않게)
--   1) Colab "영상 분석 서버" 노트북의 실행 셀을 정지(■)
--   2) 이 SQL 실행
--   3) 노트북을 1번 셀(준비)부터 다시 실행 → main의 새 엔진을 받아 옴
--   정지한 동안 올라온 측정은 분석 대기로 기다렸다가, 다시 켜면 처리된다.
--
-- 영향:
--   - 이 SQL 이후 새로 올라오는 측정부터 engine-0.2로 기록된다(이미 끝난 결과의 기록은 그대로).
--   - engine-0.1 행은 지우지 않고 끄기만 한다(과거 결과 추적용, FK RESTRICT).
--   - 여러 번 실행해도 결과가 같다.
-- ------------------------------------------------------------------

BEGIN;

-- 1) 지금 켜진 engine-0.1 두 개를 끈다
UPDATE public.model_versions
   SET is_active = false
 WHERE is_active
   AND signal_type IN ('HR', 'RR')
   AND code_version = 'engine-0.1';

-- 2) engine-0.2 두 개를 추가하고 켠다
INSERT INTO public.model_versions
       (signal_type, algorithm, code_version, weights_version, config, license_note, is_active)
VALUES ('HR', 'POS', 'engine-0.2', 'NONE',
        '{"win_sec": 20, "hop_sec": 5, "min_seg_sec": 20}'::jsonb,
        'rPPG-Toolbox(ubicomplab)의 POS_WANG 구현 사용. 이용 조건은 해당 저장소 라이선스 확인 필요. engine-0.2: 얼굴 검출 변경(PR #28, 보정 없이 먼저 검출 → 실패 시 equalizeHist 후 재시도, scaleFactor 1.05, 최소 크기 가로 1/4)',
        true),
       ('RR', 'CHEST_OF_MEDIAN', 'engine-0.2', 'NONE',
        '{"win_sec": 20, "hop_sec": 5, "min_seg_sec": 20, "rr": {"band": [0.12, 0.5], "bpm_range": [8, 28], "peak_width": 0.05, "peak_weight": 1.0, "peak_ratio_min": 0.25}}'::jsonb,
        '가슴 영역 Farneback optical flow 세로 성분 중앙값. OpenCV로 자체 구현. engine-0.2: 대역 하한 0.12Hz, 최고점 선택에 1/f 가중(PR #28)',
        true)
ON CONFLICT (algorithm, code_version, weights_version) DO UPDATE SET is_active = true;

COMMIT;

-- 확인: 켜진 모델은 HR POS engine-0.2, RR CHEST_OF_MEDIAN engine-0.2 두 개뿐이어야 한다
--       (engine-0.1·DEV_PLACEHOLDER·ONDEVICE_POS는 false)
SELECT signal_type, algorithm, code_version, is_active, config, created_at
  FROM public.model_versions
 ORDER BY is_active DESC, created_at;
