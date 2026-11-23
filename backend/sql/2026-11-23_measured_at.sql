-- 측정 시각 measured_at (2026-11-23)
-- Supabase SQL Editor 새 창에 붙여 넣고 실행한다. 한 트랜잭션이라 중간에 실패하면 아무것도 바뀌지 않는다.
-- 서버 코드(측정 시각을 읽고 쓰는 버전)를 배포하기 "전에" 실행해야 한다.
-- 칸을 추가만 하므로 지금 돌고 있는 서버에는 영향이 없다(새 칸은 기본값 now()로 채워진다).
--
-- 왜: 기록 시각이 서버에 요청이 도착한 시각(created_at)이라, 인터넷이 끊겼다가 나중에 저장하면
--     실제로 잰 시각이 아니라 저장한 시각으로 남았다(자정 근처면 날짜도 바뀜).
--     앱이 측정을 시작한 시각을 보내면 measured_at에 저장하고, 목록·날짜별 평균·AI 리포트는 이 값으로 센다.
--     created_at은 그대로 "서버가 받은 시각"으로 남겨 하루 측정 한도·영상 정리·운영 현황에 쓴다.
--
-- 앱이 보낸 시각은 서버가 검사한다(24시간보다 오래됐거나 5분 넘게 미래면 받은 시각 대신 서버 시각).
-- 아래 CHECK는 그보다 조금 넓게 잡은 안전장치다(서버와 DB 시계 차이로 정상 요청이 막히지 않게).

BEGIN;

-- 1) 칸 추가 → 기존 측정은 created_at으로 채움 → 기본값·NOT NULL
ALTER TABLE public.measurements ADD COLUMN measured_at timestamptz;
UPDATE public.measurements SET measured_at = created_at;
ALTER TABLE public.measurements
  ALTER COLUMN measured_at SET DEFAULT now(),
  ALTER COLUMN measured_at SET NOT NULL;

-- 2) 측정 시각은 받은 시각보다 25시간 넘게 이르거나 10분 넘게 늦을 수 없다
ALTER TABLE public.measurements ADD CONSTRAINT ck_measurements_4
  CHECK (measured_at BETWEEN created_at - interval '25 hours' AND created_at + interval '10 minutes');

COMMENT ON COLUMN public.measurements.measured_at IS
  '측정 시각 - 앱이 측정을 시작한 시각(서버가 검사, 없으면 받은 시각). 목록·날짜별 평균·AI 리포트 기준';

-- 3) 목록(최신순)·기간 조회용 인덱스 (ix_measurements_1과 같은 모양, 기준만 measured_at)
CREATE INDEX ix_measurements_3 ON public.measurements (user_id, measured_at DESC) WHERE deleted_at IS NULL;

COMMIT;

-- 확인: 모든 측정에 값이 있고, 기존 측정은 created_at과 같아야 한다
-- SELECT count(*) AS total, count(*) FILTER (WHERE measured_at = created_at) AS same FROM public.measurements;
