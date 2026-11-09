-- ------------------------------------------------------------------
-- 데모 데이터 지우기 (dev_demo_data.sql로 넣은 것만)
-- (Supabase 대시보드 → SQL Editor → 새 쿼리 창에서 실행)
--
-- capture_info에 {"demo": true}가 있는 측정만 지운다. 진짜 측정은 건드리지 않는다.
-- measurements를 지우면 FK CASCADE로 analysis_jobs·analysis_segments·measurement_summaries가 함께 지워진다.
-- 특정 계정만 지우려면 아래 주석의 email 조건을 살린다.
-- ------------------------------------------------------------------

DELETE FROM public.measurements
 WHERE capture_info->>'demo' = 'true'
   -- AND user_id = (SELECT id FROM auth.users WHERE email = 'demo@example.com')
;

-- 확인: 남은 데모 데이터 수 (0이면 성공)
SELECT count(*) AS 남은_데모_측정 FROM public.measurements WHERE capture_info->>'demo' = 'true';
