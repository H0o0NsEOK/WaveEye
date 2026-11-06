-- ------------------------------------------------------------------
-- 개발용 가짜 분석 결과 넣기 (Supabase 대시보드 → SQL Editor → 새 쿼리 창에서 실행)
--
-- 왜 필요한가:
--   AI 작업자가 아직 없어서 결과가 저장되지 않는다. 결과 조회 API(GET /measurements/{id}/result)를
--   테스트하려고, 작업자가 할 일(구간 결과·요약 저장 → 작업 SUCCEEDED → 측정 COMPLETED)을 흉내 낸다.
--
-- 무엇을 하나:
--   가장 최근의 대기 중(QUEUED) 서비스 작업 1개를 골라
--   - HR: 10초 구간, 5초 간격 → 11개 구간 (그중 1개는 HOLD = 신호 품질 낮음)
--   - RR: 30초 구간, 10초 간격 → 4개 구간
--   을 넣고 요약을 계산한 뒤 작업을 SUCCEEDED, 측정을 COMPLETED로 바꾼다.
--   (값은 가짜다. 실제 심박수·호흡수가 아님)
--
-- DO $$ ... $$ : 이름 없는 1회용 PL/pgSQL 블록. 변수(DECLARE)와 IF를 쓸 수 있다.
--   블록 전체가 한 트랜잭션이라, 중간에 오류가 나면 아무것도 저장되지 않는다.
-- ------------------------------------------------------------------

DO $$
DECLARE
  v_job_id         uuid;
  v_measurement_id uuid;
BEGIN
  SELECT j.job_id, j.measurement_id
    INTO v_job_id, v_measurement_id
    FROM public.analysis_jobs j
    JOIN public.measurements m ON m.measurement_id = j.measurement_id
   WHERE j.purpose = 'SERVICE'
     AND j.status = 'QUEUED'
     AND m.deleted_at IS NULL
   ORDER BY j.created_at DESC
   LIMIT 1;

  IF v_job_id IS NULL THEN
    RAISE EXCEPTION '결과를 넣을 QUEUED 작업이 없습니다. 측정 생성 → 업로드 → upload-complete를 먼저 하세요.';
  END IF;

  -- HR 구간: 시작 0, 5, 10, ... 50초 (generate_series = 숫자 목록 만들기)
  -- 25초 구간만 HOLD로 만들어 VALID/HOLD가 섞인 결과를 테스트한다.
  INSERT INTO public.analysis_segments
         (job_id, signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason)
  SELECT v_job_id, 'HR', s * 1000, s * 1000 + 10000,
         CASE WHEN s = 25 THEN NULL ELSE 70 + (s % 7) END,
         CASE WHEN s = 25 THEN 'HOLD' ELSE 'VALID' END,
         CASE WHEN s = 25 THEN 0.20 ELSE 0.85 END,
         CASE WHEN s = 25 THEN 'LOW_SIGNAL_QUALITY' ELSE NULL END
    FROM generate_series(0, 50, 5) AS s;

  -- RR 구간: 시작 0, 10, 20, 30초 (호흡은 느려서 구간을 길게)
  INSERT INTO public.analysis_segments
         (job_id, signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason)
  SELECT v_job_id, 'RR', s * 1000, s * 1000 + 30000, 14 + (s / 10 % 3), 'VALID', 0.80, NULL
    FROM generate_series(0, 30, 10) AS s;

  -- 요약: 신호별로 유효 구간 평균·개수 (avg는 NULL(HOLD)을 자동으로 빼고 계산)
  -- valid_ratio는 DB가 자동 계산하는 컬럼이라 넣지 않는다.
  INSERT INTO public.measurement_summaries (job_id, signal_type, mean_value, valid_count, total_count)
  SELECT v_job_id, signal_type,
         round(avg(value), 2),
         count(*) FILTER (WHERE status = 'VALID'),
         count(*)
    FROM public.analysis_segments
   WHERE job_id = v_job_id
   GROUP BY signal_type;

  UPDATE public.analysis_jobs
     SET status = 'SUCCEEDED', attempt_count = 1, processing_ms = 1234, finished_at = now()
   WHERE job_id = v_job_id;

  UPDATE public.measurements
     SET status = 'COMPLETED'
   WHERE measurement_id = v_measurement_id;
END $$;

-- 확인: 방금 완료된 측정 (이 measurement_id로 결과 API를 호출)
SELECT m.measurement_id, m.status, s.signal_type, s.mean_value, s.valid_count, s.total_count, s.valid_ratio
  FROM public.measurements m
  JOIN public.analysis_jobs j ON j.measurement_id = m.measurement_id AND j.purpose = 'SERVICE'
  JOIN public.measurement_summaries s ON s.job_id = j.job_id
 WHERE m.status = 'COMPLETED'
 ORDER BY j.finished_at DESC, s.signal_type
 LIMIT 4;
