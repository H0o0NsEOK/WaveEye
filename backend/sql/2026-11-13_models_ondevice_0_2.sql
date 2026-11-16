-- ------------------------------------------------------------------
-- 휴대폰 분석 모델 등록: analysis-0.2 (심박 + 호흡) (2026-11-13)
-- Supabase 대시보드 → SQL Editor → 새 쿼리 창에 전체를 붙여 넣고 Run
--
-- 왜 필요한가:
--   팀 확정(2026-11-13): 심박·호흡 모두 실시간 휴대폰 분석을 메인으로 한다.
--   휴대폰이 계산한 결과도 분석 작업(analysis_jobs)에 "어떤 모델로 계산했는지"가 꼭 기록되어야 한다.
--   먼저 등록한 ONDEVICE_POS · analysis-0.1은 "심박만, 호흡은 측정 안 함"이라, 호흡까지 하는 새 행을 추가한다.
--   (팀 규칙: model_versions는 고치지 않고, 계산이 바뀌면 새 행을 추가한다. analysis-0.1 행은 그대로 둔다)
--
-- 이 모델이 하는 계산 (서버 engine-0.2와 같은 계산, 입력만 휴대폰 카메라):
--   심박: 얼굴 원 안 평균 RGB → POS → 추세 제거 → 필터 → 주파수 분석   (shared/WaveEye.Analysis, 서버와 판정·값 같음을 정답지로 확인)
--   호흡: 가슴 상자 흑백 96×48 → OpenCV 4.14.0 Farneback(서버와 같은 설정) 세로 움직임 중앙값 → 주파수 분석
--         (app/Platforms/Android/OpenCvFlow.cs, 합성 데이터에서 서버 OpenCV와 값 차이 1e-8·호흡수 같음)
--   공통: 20초 구간 · 5초 간격 · 최소 20초, 카메라 시각으로 끊김 보정(선형 보간)
--
-- 활성(is_active)으로 켜지 않는다:
--   활성 모델은 서버가 분석 대기 작업을 만들 때 고르는 기준이라, 켜면 서버 분석에 섞인다.
--   백엔드(결과 저장 API)는 이 모델을 이름(algorithm + code_version)으로 찾는다.
--
-- 영향: 행 하나를 추가할 뿐이라 지금 앱·서버 동작에는 영향이 없다. 여러 번 실행해도 결과가 같다.
-- ------------------------------------------------------------------

BEGIN;

INSERT INTO public.model_versions
       (signal_type, algorithm, code_version, weights_version, config, license_note, is_active)
VALUES ('HR_RR', 'ONDEVICE_POS_CHEST_OF', 'analysis-0.2', 'NONE',
        '{"win_sec": 20, "hop_sec": 5, "min_seg_sec": 20, "face_det_ok_min": 0.5,
          "hr": {"band": [0.7, 3.0], "bpm_range": [40, 180], "peak_width": 0.15, "peak_ratio_min": 0.25},
          "rr": {"band": [0.12, 0.5], "bpm_range": [8, 28], "peak_width": 0.05, "peak_weight": 1.0, "peak_ratio_min": 0.25},
          "engine_equivalent": "engine-0.2",
          "resample": "linear",
          "hr_input": "face_circle_mean_rgb",
          "rr_input": "chest_box_gray_96x48",
          "rr_flow": {"library": "OpenCV 4.14.0", "function": "calcOpticalFlowFarneback", "params": [0.5, 3, 15, 3, 5, 1.2, 0], "reduce": "median_vertical"},
          "source": "shared/WaveEye.Analysis + app/Platforms/Android/OpenCvFlow.cs"}'::jsonb,
        '휴대폰 분석(앱 안에서 계산, 영상 업로드 없음). 서버 engine-0.2(POS·CHEST_OF_MEDIAN)와 같은 계산. HR은 rPPG-Toolbox(ubicomplab) POS_WANG을 C#으로 옮긴 것으로 이용 조건은 해당 저장소 라이선스 확인 필요. RR은 OpenCV 4.14.0(Apache 2.0) Farneback을 앱에서 직접 호출',
        false)
ON CONFLICT (algorithm, code_version, weights_version) DO NOTHING;

COMMIT;

-- 확인: ONDEVICE_POS_CHEST_OF · analysis-0.2가 is_active = false로 1줄 있고,
--       켜진 모델은 그대로 HR POS engine-0.2, RR CHEST_OF_MEDIAN engine-0.2 두 개
SELECT signal_type, algorithm, code_version, is_active, config->'rr'->'band' AS rr_band, created_at
  FROM public.model_versions
 ORDER BY is_active DESC, created_at;
