-- ==================================================================
-- WaveEye 운영 현황 (읽기 전용 조회)
--
-- 쓰는 법: Supabase 대시보드 → SQL Editor → 새 쿼리 창에 전체를 붙여 넣고 Run.
--          한 번 실행한 뒤 창 이름을 "운영 현황"으로 저장해 두면 다음부터는 열어서 Run만 누르면 된다.
-- 기간:    바로 아래 "일수"만 바꾼다. 1 = 오늘, 7 = 최근 7일(오늘 포함). 날짜는 한국 시간 기준.
-- 안전:    SELECT만 한다. 데이터를 바꾸지 않는다. 개인 정보(이메일, 개별 측정값)는 나오지 않는다.
-- 제외:    실제 앱에서 온 측정만 센다. 앱은 appVersion에 버전 번호(예: 0.3.1)를 보내고, 시험 측정은
--          글자 이름(smoke-test 점검 스크립트, http-test .http 파일, jobs-test 개발 시험, demo-seed 데모)을 쓴다.
--          같은 조건이 WaveEye.Api/Repositories/OpsOverviewRepository.cs에도 있다.
--
-- 쉬운 말로 바꾼 용어 (원래 코드는 "설명" 칸에 함께 표시)
--   분석 서버          = Colab에서 실행하는 영상 분석 프로그램(코드에서는 작업자, worker)
--   분석 대기          = 영상은 올라왔고, 분석 서버가 가져가기를 기다리는 상태
--   값을 내지 못한 구간 = 30초 영상을 구간 3개로 나눠 분석하는데, 믿을 만하지 않아 값을 버린 구간(보류, HOLD)
--   휴대폰 분석        = 휴대폰이 직접 계산하고 결과만 보내는 측정(영상 없음, video_status NONE). 분석 서버를 거치지 않는다
--   서버 분석          = 영상을 올려 분석 서버(Colab)가 분석하는 측정(로고 7번 숨은 화면)
-- ==================================================================
WITH settings AS (
  SELECT 1 AS days                       -- ← 일수: 1 = 오늘, 7 = 최근 7일
),
period AS (
  -- 한국 시간으로 (일수 - 1)일 전 자정부터 지금까지
  SELECT (date_trunc('day', now() AT TIME ZONE 'Asia/Seoul') - make_interval(days => days - 1))
           AT TIME ZONE 'Asia/Seoul' AS since
    FROM settings
),

-- 코드 → 쉬운 말
fail_labels (code, label, note) AS (VALUES
  ('NO_FACE',             '얼굴을 찾지 못함',             '영상 전체에서 얼굴이 한 번도 잡히지 않음'),
  ('VIDEO_UNREADABLE',    '영상을 열 수 없음',            '파일이 깨졌거나 형식이 맞지 않음'),
  ('VIDEO_TOO_SHORT',     '영상이 너무 짧음',             '20초보다 짧게 찍힘'),
  ('ANALYSIS_ERROR',      '분석 프로그램 오류',           '분석 서버의 프로그램·설치 문제(예: OpenCV 버전)'),
  ('INVALID_RESULT',      '분석 결과가 형식에 맞지 않음', '분석 프로그램이 저장할 수 없는 값을 냄'),
  ('VIDEO_NOT_FOUND',     '영상 파일이 없음',             '저장소에 영상이 없음(이미 지워졌거나 올라오지 않음)'),
  ('DOWNLOAD_FAILED',     '영상 내려받기 실패',           '분석 서버가 영상을 받지 못함(네트워크·권한)'),
  ('WORKER_ERROR',        '분석 서버 내부 오류',          '분석 서버에서 예상하지 못한 오류'),
  ('LEASE_EXPIRED',       '분석이 끝나지 않고 멈춤',      '3번 시도하는 동안 매번 도중에 끊김(분석 서버가 꺼짐)'),
  ('NO_UPLOAD',           '영상을 올리지 않음',           '측정을 시작했지만 24시간 동안 영상이 올라오지 않음'),
  ('NO_DEVICE_RESULT',    '휴대폰 분석 결과가 오지 않음', '휴대폰 분석 측정을 시작했지만 24시간 동안 결과가 저장되지 않음(앱 종료, 인터넷 끊김)'),
  ('UNKNOWN',             '원인 기록 없음',               '실패 이유가 기록되지 않음')
),
hold_labels (code, label, note) AS (VALUES
  ('ROI_LOST',        '얼굴 인식 부족',     '구간의 절반 넘게 얼굴을 찾지 못함(고개 돌림, 흔들림, 어두움, 너무 가깝거나 멂)'),
  ('LOW_PERIODICITY', '신호가 약함',        '규칙적인 박동·호흡 리듬이 뚜렷하지 않음(움직임, 조명 변화)'),
  ('OUT_OF_RANGE',    '값이 범위를 벗어남', '심박 40~180, 호흡 8~28 밖의 값이 나옴'),
  ('ANALYSIS_ERROR',  '계산 오류',          '이 구간을 계산하다 오류가 남'),
  ('LOW_SIGNAL_QUALITY', '신호 품질이 낮음', '예전 시험용 가짜 결과에 쓰던 이유(지금은 쓰지 않음)')
),

-- 기간 안의 측정(실제 앱에서 온 것만, 데모 데이터 제외)과 앱에 보여 주는 분석 작업 1개
m AS (
  SELECT ms.measurement_id, ms.status, ms.fps,
         (ms.video_status = 'NONE') AS on_device,                 -- 휴대폰 분석 측정
         (ms.deleted_at IS NOT NULL AND ms.status IN ('CREATED', 'UPLOADED', 'ANALYZING')) AS removed_early,
         coalesce(nullif(ms.capture_info->>'device', ''), '(기기 정보 없음)') AS device,
         j.job_id, j.status AS job_status, j.error_code, j.processing_ms
    FROM public.measurements ms
    LEFT JOIN public.analysis_jobs j
           ON j.measurement_id = ms.measurement_id AND j.purpose = 'SERVICE'
   WHERE ms.created_at >= (SELECT since FROM period)
     AND coalesce(ms.capture_info->>'demo', 'false') <> 'true'
     AND coalesce(ms.capture_info->>'appVersion', '') ~ '^[0-9]+\.[0-9]'   -- 앱 버전 번호가 있는 측정만
),
-- 측정별 심박·호흡 요약(유효 구간 수 / 전체 구간 수)
s AS (
  SELECT m.measurement_id, m.device,
         max(x.mean_value)  FILTER (WHERE x.signal_type = 'HR') AS hr_value,
         max(x.mean_value)  FILTER (WHERE x.signal_type = 'RR') AS rr_value,
         coalesce(sum(x.valid_count) FILTER (WHERE x.signal_type = 'HR'), 0) AS hr_valid,
         coalesce(sum(x.total_count) FILTER (WHERE x.signal_type = 'HR'), 0) AS hr_total,
         coalesce(sum(x.valid_count) FILTER (WHERE x.signal_type = 'RR'), 0) AS rr_valid,
         coalesce(sum(x.total_count) FILTER (WHERE x.signal_type = 'RR'), 0) AS rr_total
    FROM m
    JOIN public.measurement_summaries x ON x.job_id = m.job_id
   WHERE m.status = 'COMPLETED'
   GROUP BY m.measurement_id, m.device
),
-- 분석 서버의 지금 상태(기간과 무관, 삭제된 측정 제외)
q AS (
  SELECT count(*) FILTER (WHERE j.status = 'QUEUED')                                  AS waiting,
         min(j.created_at) FILTER (WHERE j.status = 'QUEUED')                         AS oldest_waiting,
         count(*) FILTER (WHERE j.status = 'RUNNING' AND j.lease_expires_at >= now()) AS running,
         count(*) FILTER (WHERE j.status = 'RUNNING' AND j.lease_expires_at <  now()) AS stuck
    FROM public.analysis_jobs j
    JOIN public.measurements ms ON ms.measurement_id = j.measurement_id
   WHERE j.status IN ('QUEUED', 'RUNNING') AND ms.deleted_at IS NULL
),
-- 분석 서버가 마지막으로 끝낸 때(휴대폰 분석은 저장 순간 완료라서 빼야 Colab 상태를 알 수 있다)
last_done AS (
  SELECT max(j.finished_at) AS at
    FROM public.analysis_jobs j
    JOIN public.measurements ms ON ms.measurement_id = j.measurement_id
   WHERE j.status = 'SUCCEEDED' AND ms.video_status <> 'NONE'
),
-- 분석 실패로 끝난 측정과 그 이유 코드(①의 "분석 실패" 건수와 합계가 같다)
f AS (
  SELECT CASE WHEN m.job_id IS NULL AND m.on_device THEN 'NO_DEVICE_RESULT'
              WHEN m.job_id IS NULL THEN 'NO_UPLOAD'
              ELSE coalesce(m.error_code, 'UNKNOWN') END AS code
    FROM m
   WHERE m.status = 'FAILED'
),
-- 값을 내지 못한 구간과 그 이유 코드
h AS (
  SELECT g.signal_type, coalesce(g.hold_reason, 'UNKNOWN') AS code
    FROM m
    JOIN public.analysis_segments g ON g.job_id = m.job_id
   WHERE g.status = 'HOLD'
),

rows (o1, o2, section, item, value, note) AS (

  -- ① 요약 ---------------------------------------------------------
  SELECT 1, 0, '① 요약', '조회 기간',
         to_char((SELECT since FROM period) AT TIME ZONE 'Asia/Seoul', 'MM-DD HH24:MI') || ' ~ '
           || to_char(now() AT TIME ZONE 'Asia/Seoul', 'MM-DD HH24:MI'),
         '맨 위의 "일수"를 바꾸면 기간이 바뀝니다 (한국 시간)'
  UNION ALL
  SELECT 1, 1, '① 요약', '측정 전체', count(*) || '건', '실제 앱에서 온 측정만 셉니다(데모 데이터, 점검 스크립트 같은 시험 측정은 뺌)' FROM m
  UNION ALL
  SELECT 1, 2, '① 요약', '분석 완료', count(*) FILTER (WHERE status = 'COMPLETED') || '건', '코드: COMPLETED' FROM m
  UNION ALL
  SELECT 1, 3, '① 요약', '분석 실패', count(*) FILTER (WHERE status = 'FAILED') || '건', '이유는 아래 ③ (코드: FAILED)' FROM m
  UNION ALL
  SELECT 1, 4, '① 요약', '분석 중', count(*) FILTER (WHERE status = 'ANALYZING' AND NOT removed_early) || '건', '분석 서버가 처리하는 중 (코드: ANALYZING)' FROM m
  UNION ALL
  SELECT 1, 5, '① 요약', '분석 대기', count(*) FILTER (WHERE status = 'UPLOADED' AND NOT removed_early) || '건', '분석 서버가 가져가기를 기다림 (코드: UPLOADED)' FROM m
  UNION ALL
  SELECT 1, 6, '① 요약', '영상 올리기 전', count(*) FILTER (WHERE status = 'CREATED' AND NOT removed_early AND NOT on_device) || '건', '서버 분석: 측정을 시작했지만 아직 영상이 올라오지 않음 (코드: CREATED)' FROM m
  UNION ALL
  SELECT 1, 7, '① 요약', '결과 저장 전', count(*) FILTER (WHERE status = 'CREATED' AND NOT removed_early AND on_device) || '건', '휴대폰 분석: 측정을 시작했지만 아직 결과가 오지 않음 (코드: CREATED)' FROM m
  UNION ALL
  SELECT 1, 8, '① 요약', '분석 전에 지운 측정', count(*) FILTER (WHERE removed_early) || '건', '분석이 끝나기 전에 사용자가 지움. 실패가 아니라서 따로 셉니다' FROM m
  UNION ALL
  SELECT 1, 9, '① 요약', '심박수가 나온 측정',
         count(*) FILTER (WHERE hr_value IS NOT NULL) || '건 / 분석 완료 ' || count(*) || '건',
         '분석은 끝났지만 값을 못 낸 측정은 앱에서 "판단 보류"로 보입니다' FROM s
  UNION ALL
  SELECT 1, 10, '① 요약', '호흡수가 나온 측정',
         count(*) FILTER (WHERE rr_value IS NOT NULL) || '건 / 분석 완료 ' || count(*) || '건', '' FROM s
  UNION ALL
  SELECT 1, 11, '① 요약', '서버 분석 평균 시간',
         coalesce(round(avg(processing_ms) / 1000.0)::text || '초', '-'),
         '분석 서버가 영상 1개를 분석하는 데 걸린 시간(완료 건의 평균, 휴대폰 분석은 뺌)' FROM m WHERE job_status = 'SUCCEEDED' AND NOT on_device
  UNION ALL
  -- 분석 방식별: 측정이 없는 방식도 0건으로 보이도록 두 방식을 먼저 나열하고 붙인다
  SELECT 1, 12 + k.ord, '① 요약', k.label,
         '측정 ' || count(m.measurement_id) || '건 · 완료 ' || count(*) FILTER (WHERE m.status = 'COMPLETED')
           || ' · 실패 ' || count(*) FILTER (WHERE m.status = 'FAILED')
           || ' · 심박 유효 ' || coalesce(round(100.0 * sum(s.hr_valid) / nullif(sum(s.hr_total), 0))::text || '%', '-')
           || ' · 호흡 유효 ' || coalesce(round(100.0 * sum(s.rr_valid) / nullif(sum(s.rr_total), 0))::text || '%', '-'),
         '평균 처리 시간 ' || coalesce(
             CASE WHEN avg(m.processing_ms) FILTER (WHERE m.job_status = 'SUCCEEDED') < 1000
                  THEN round(avg(m.processing_ms) FILTER (WHERE m.job_status = 'SUCCEEDED') / 1000.0, 2)::text
                  ELSE round(avg(m.processing_ms) FILTER (WHERE m.job_status = 'SUCCEEDED') / 1000.0)::text END || '초', '-')
           || CASE WHEN k.on_device THEN ' (휴대폰이 계산한 시간)' ELSE ' (분석 서버가 분석한 시간)' END
    FROM (VALUES (0, true, '휴대폰 분석'), (1, false, '서버 분석')) AS k (ord, on_device, label)
    LEFT JOIN m ON m.on_device = k.on_device
    LEFT JOIN s ON s.measurement_id = m.measurement_id
   GROUP BY k.ord, k.on_device, k.label

  -- ② 분석 서버 ----------------------------------------------------
  UNION ALL
  SELECT 2, 0, '② 분석 서버 (지금)', '상태',
         CASE WHEN q.running > 0 THEN '분석하는 중 (정상)'
              WHEN q.waiting > 0 AND now() - q.oldest_waiting > interval '3 minutes' THEN '⚠ 꺼져 있는 것 같음'
              WHEN q.waiting > 0 THEN '곧 분석을 시작할 예정'
              WHEN q.stuck   > 0 THEN '⚠ 분석 도중 멈춤'
              ELSE '기다리는 측정 없음' END,
         CASE WHEN q.running > 0 THEN ''
              WHEN q.waiting > 0 AND now() - q.oldest_waiting > interval '3 minutes'
                   THEN '3분 넘게 아무도 가져가지 않음 → Colab에서 "영상 분석 서버" 노트북을 실행하세요'
              WHEN q.waiting > 0 THEN '대기 3분 이내'
              WHEN q.stuck   > 0 THEN '분석 서버가 도중에 꺼짐 → 다시 실행하면 자동으로 다시 시도합니다'
              ELSE '기다리는 측정이 없을 때는 분석 서버가 켜져 있는지 이 조회로 알 수 없습니다' END
    FROM q
  UNION ALL
  SELECT 2, 1, '② 분석 서버 (지금)', '기다리는 측정',
         q.waiting || '건' || CASE WHEN q.waiting > 0
              THEN ' (가장 오래 기다린 것: ' || ceil(extract(epoch FROM now() - q.oldest_waiting) / 60)::int || '분째)' ELSE '' END,
         '코드: QUEUED' FROM q
  UNION ALL
  SELECT 2, 2, '② 분석 서버 (지금)', '분석 중인 측정',
         q.running || '건' || CASE WHEN q.stuck > 0 THEN ' + 멈춘 것 ' || q.stuck || '건' ELSE '' END,
         '코드: RUNNING' FROM q
  UNION ALL
  SELECT 2, 3, '② 분석 서버 (지금)', '마지막으로 분석을 끝낸 때',
         coalesce(to_char(d.at AT TIME ZONE 'Asia/Seoul', 'MM-DD HH24:MI') || ' ('
                  || CASE WHEN now() - d.at < interval '1 hour'  THEN ceil(extract(epoch FROM now() - d.at) / 60)::int || '분 전'
                          WHEN now() - d.at < interval '1 day'   THEN floor(extract(epoch FROM now() - d.at) / 3600)::int || '시간 전'
                          ELSE floor(extract(epoch FROM now() - d.at) / 86400)::int || '일 전' END || ')', '기록 없음'),
         '' FROM last_done d

  -- ③ 분석 실패 이유 -----------------------------------------------
  UNION ALL
  SELECT 3, (row_number() OVER (ORDER BY count(*) DESC, f.code))::int, '③ 분석 실패 이유',
         coalesce(l.label, f.code), count(*) || '건',
         coalesce(l.note || ' ', '') || '(코드: ' || f.code || ')'
    FROM f LEFT JOIN fail_labels l ON l.code = f.code
   GROUP BY f.code, l.label, l.note
  UNION ALL
  SELECT 3, 0, '③ 분석 실패 이유', '없음', '0건', '' WHERE NOT EXISTS (SELECT 1 FROM f)

  -- ④ 값을 내지 못한 구간 ------------------------------------------
  UNION ALL
  SELECT 4, 0, '④ 값을 내지 못한 구간', '구간 전체',
         '심박 ' || coalesce(sum(hr_valid), 0) || '/' || coalesce(sum(hr_total), 0) || '개 유효 · 호흡 '
                 || coalesce(sum(rr_valid), 0) || '/' || coalesce(sum(rr_total), 0) || '개 유효',
         '30초 영상 1개 = 구간 3개(20초씩, 5초 간격). 유효한 구간의 평균이 앱에 보이는 값입니다' FROM s
  UNION ALL
  SELECT 4, (row_number() OVER (ORDER BY count(*) DESC, h.code))::int, '④ 값을 내지 못한 구간',
         coalesce(l.label, h.code),
         '심박 ' || count(*) FILTER (WHERE h.signal_type = 'HR') || '개 · 호흡 ' || count(*) FILTER (WHERE h.signal_type = 'RR') || '개',
         coalesce(l.note || ' ', '') || '(코드: ' || h.code || ')'
    FROM h LEFT JOIN hold_labels l ON l.code = h.code
   GROUP BY h.code, l.label, l.note

  -- ⑤ 기기별 -------------------------------------------------------
  UNION ALL
  SELECT 5, (row_number() OVER (ORDER BY count(*) DESC, m.device))::int, '⑤ 기기별', m.device,
         '측정 ' || count(*) || '건 · 완료 ' || count(*) FILTER (WHERE m.status = 'COMPLETED')
           || ' · 실패 ' || count(*) FILTER (WHERE m.status = 'FAILED')
           || ' · 심박 유효 ' || coalesce(round(100.0 * sum(s.hr_valid) / nullif(sum(s.hr_total), 0))::text || '%', '-')
           || ' · 호흡 유효 ' || coalesce(round(100.0 * sum(s.rr_valid) / nullif(sum(s.rr_total), 0))::text || '%', '-'),
         CASE WHEN avg(m.fps) < 40 THEN '초당 ' || round(avg(m.fps)) || '장으로 촬영됨(60장을 지원하지 않는 기기) → 심박 신호가 약할 수 있음'
              ELSE '초당 ' || coalesce(round(avg(m.fps))::text, '?') || '장 촬영' END
    FROM m LEFT JOIN s ON s.measurement_id = m.measurement_id
   GROUP BY m.device

  -- ⑥ 영상 정리 (지금, 전체) ---------------------------------------
  UNION ALL
  SELECT 6, 0, '⑥ 영상 정리 (지금)', '저장소에 남아 있는 영상',
         (SELECT count(*) FROM storage.objects WHERE bucket_id = 'measurement-videos') || '개',
         '분석이 끝나면 서버가 자동으로 지웁니다(개발용 보관에 동의한 영상만 남음)'
  UNION ALL
  SELECT 6, 1, '⑥ 영상 정리 (지금)', '삭제에 실패한 영상',
         (SELECT count(*) FROM public.measurements WHERE video_status = 'DELETE_FAILED') || '건',
         '서버가 1분마다 다시 시도합니다. 계속 남아 있으면 서버 로그 확인 (코드: DELETE_FAILED)'
)
SELECT section AS "구분", item AS "항목", value AS "값", note AS "설명"
  FROM rows
 ORDER BY o1, o2;
