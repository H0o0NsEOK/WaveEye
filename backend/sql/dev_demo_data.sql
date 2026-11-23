-- ------------------------------------------------------------------
-- 데모 데이터 넣기: 지난 N일 동안 하루 1~2회 측정한 것처럼 "분석 완료된 측정"을 만든다
-- (Supabase 대시보드 → SQL Editor → 새 쿼리 창에서 실행)
--
-- 왜 필요한가:
--   AI 작업자가 연결되기 전에는 진짜 결과가 없어서 앱의 기록·추세 그래프·리포트 화면이 비어 보인다.
--   이 데이터로 앱 담당은 지금 바로 실제 API(목록, 결과, daily-summary)로 화면을 개발할 수 있고,
--   시연 때 추세 그래프도 보여 줄 수 있다.
--
-- 사용법:
--   1) 아래 v_email을 데이터를 넣을 계정의 이메일로 바꾼다 (대시보드 → Authentication → Users에서 확인)
--   2) Run. 마지막 SELECT에 날짜별 결과가 나오면 성공
--   지우기: backend/sql/dev_demo_data_clear.sql
--
-- 표시: capture_info에 {"demo": true}를 넣어 진짜 측정과 구분한다(지우기 SQL이 이것만 지움).
-- 영상: 실제 파일은 없고 video_status = DELETED (분석 후 삭제된 상태)로 넣는다 → 영상 정리 작업 대상 아님.
-- 값: HR 63~78 bpm, RR 12~17 회/분 근처에서 날마다 조금씩 변하게 만든 가짜 값이다.
-- ------------------------------------------------------------------

DO $$
DECLARE
  v_email     text := 'demo@example.com';   -- ← 데이터를 넣을 계정 이메일로 바꾸세요
  v_days      int  := 14;                   -- 며칠치를 만들지 (어제부터 거꾸로)

  v_user      uuid;
  v_hr_model  uuid;
  v_rr_model  uuid;
  v_day       date;
  v_at        timestamptz;
  v_mid       uuid;
  v_job       uuid;
  v_base_hr   numeric;
  v_base_rr   numeric;
  v_hold      boolean;
BEGIN
  SELECT id INTO v_user FROM auth.users WHERE email = v_email;
  IF v_user IS NULL THEN
    RAISE EXCEPTION '계정을 찾을 수 없습니다: % (Authentication → Users에서 이메일 확인)', v_email;
  END IF;

  -- 활성 모델 (백엔드 ModelVersionRepository와 같은 규칙: 전용 모델 우선, 없으면 HR_RR)
  SELECT model_id INTO v_hr_model FROM public.model_versions
   WHERE is_active AND signal_type IN ('HR', 'HR_RR') ORDER BY (signal_type = 'HR') DESC LIMIT 1;
  SELECT model_id INTO v_rr_model FROM public.model_versions
   WHERE is_active AND signal_type IN ('RR', 'HR_RR') ORDER BY (signal_type = 'RR') DESC LIMIT 1;
  IF v_hr_model IS NULL OR v_rr_model IS NULL THEN
    RAISE EXCEPTION '활성 모델이 없습니다. backend/sql/dev_seed_model_versions.sql을 먼저 실행하세요.';
  END IF;

  FOR d IN 1..v_days LOOP
    v_day := (now() AT TIME ZONE 'Asia/Seoul')::date - d;    -- 한국 날짜 기준 d일 전

    FOR n IN 1..(1 + d % 2) LOOP                              -- 하루 1~2회 (아침, 저녁)
      -- 한국 시간 아침 8시대 / 저녁 8시대
      v_at := ((v_day + time '08:00' + (n - 1) * interval '12 hours'
                + (random() * 50)::int * interval '1 minute')::timestamp) AT TIME ZONE 'Asia/Seoul';
      v_mid := gen_random_uuid();
      v_base_hr := round((70 + 5 * sin(d / 2.0) + (n - 1) * 3 + random() * 2)::numeric, 1);
      v_base_rr := round((14.5 + 1.5 * sin(d / 3.0) + random())::numeric, 1);
      v_hold := (d % 3 = 0);                                  -- 사흘에 한 번은 HOLD 구간 1개

      INSERT INTO public.measurements
             (measurement_id, user_id, client_request_id, status, capture_info, video_path, video_status,
              file_size_bytes, duration_sec, fps, width, height, created_at, measured_at)
      VALUES (v_mid, v_user, gen_random_uuid(), 'COMPLETED',
              '{"demo": true, "appVersion": "demo-seed"}'::jsonb,
              v_user::text || '/' || v_mid::text || '.mp4', 'DELETED',
              31457280, 30.00, 60.00, 720, 1280, v_at, v_at);   -- measured_at도 같은 시각(2026-11-23 칸 추가, 없으면 CHECK에 걸림)

      INSERT INTO public.analysis_jobs
             (measurement_id, hr_model_id, rr_model_id, purpose, status, attempt_count, processing_ms, created_at, finished_at)
      VALUES (v_mid, v_hr_model, v_rr_model, 'SERVICE', 'SUCCEEDED', 1,
              4000 + (random() * 3000)::int, v_at + interval '5 seconds', v_at + interval '45 seconds')
      RETURNING job_id INTO v_job;

      -- HR: 10초 구간, 5초 간격 → 5개 (30초 영상)
      INSERT INTO public.analysis_segments
             (job_id, signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason)
      SELECT v_job, 'HR', s * 1000, s * 1000 + 10000,
             CASE WHEN v_hold AND s = 10 THEN NULL ELSE round(v_base_hr + (random() * 4 - 2)::numeric, 2) END,
             CASE WHEN v_hold AND s = 10 THEN 'HOLD' ELSE 'VALID' END,
             CASE WHEN v_hold AND s = 10 THEN 0.25 ELSE round((0.75 + random() * 0.2)::numeric, 3) END,
             CASE WHEN v_hold AND s = 10 THEN 'LOW_PERIODICITY' ELSE NULL END
        FROM generate_series(0, 20, 5) AS s;

      -- RR: 20초 구간, 10초 간격 → 2개 (30초 영상)
      INSERT INTO public.analysis_segments
             (job_id, signal_type, start_ms, end_ms, value, status, signal_quality, hold_reason)
      SELECT v_job, 'RR', s * 1000, s * 1000 + 20000,
             round(v_base_rr + (random() * 1.6 - 0.8)::numeric, 2), 'VALID',
             round((0.7 + random() * 0.2)::numeric, 3), NULL
        FROM generate_series(0, 10, 10) AS s;

      -- 요약 (worker_save_result와 같은 계산: VALID 구간 평균, 개수)
      INSERT INTO public.measurement_summaries (job_id, signal_type, mean_value, valid_count, total_count)
      SELECT v_job, t.signal_type,
             round(avg(a.value) FILTER (WHERE a.status = 'VALID'), 2),
             count(a.segment_id) FILTER (WHERE a.status = 'VALID'),
             count(a.segment_id)
        FROM (VALUES ('HR'), ('RR')) AS t(signal_type)
        LEFT JOIN public.analysis_segments a ON a.job_id = v_job AND a.signal_type = t.signal_type
       GROUP BY t.signal_type;
    END LOOP;
  END LOOP;
END $$;

-- 확인: 데모 데이터의 날짜별 평균 (한국 날짜 기준)
SELECT (m.measured_at AT TIME ZONE 'Asia/Seoul')::date AS 날짜,
       count(*) AS 측정수,
       round(avg(hr.mean_value), 1) AS hr_평균,
       round(avg(rr.mean_value), 1) AS rr_평균
  FROM public.measurements m
  JOIN public.analysis_jobs j ON j.measurement_id = m.measurement_id AND j.purpose = 'SERVICE'
  LEFT JOIN public.measurement_summaries hr ON hr.job_id = j.job_id AND hr.signal_type = 'HR'
  LEFT JOIN public.measurement_summaries rr ON rr.job_id = j.job_id AND rr.signal_type = 'RR'
 WHERE m.capture_info->>'demo' = 'true'
 GROUP BY 1
 ORDER BY 1;
