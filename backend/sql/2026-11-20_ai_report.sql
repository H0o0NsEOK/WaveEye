-- AI 리포트 해설 (2026-11-20)
-- Supabase SQL Editor 새 창에 붙여 넣고 실행한다. 한 트랜잭션이라 중간에 실패하면 아무것도 바뀌지 않는다.
--
-- 1) 동의 종류에 AI_SUMMARY 추가: 측정 통계(숫자)를 해설 생성을 위해 Anthropic(Claude API)에 보내는 데 대한 동의(선택)
-- 2) 해설 저장 테이블 ai_report_summaries: 같은 기록의 해설은 다시 호출하지 않고 재사용하고, 하루 호출 한도를 센다
--
-- 사용자(authenticated)는 본인 해설 조회만 가능하고, 쓰기는 백엔드(postgres 직접 연결)만 한다(다른 테이블과 같은 규칙).
-- 탈퇴하면 auth.users FK의 CASCADE로 함께 삭제된다.

BEGIN;

-- 1) 동의 종류
ALTER TABLE public.consent_records DROP CONSTRAINT ck_consent_records_1;
ALTER TABLE public.consent_records ADD CONSTRAINT ck_consent_records_1
  CHECK (purpose IN ('VIDEO_UPLOAD', 'HEALTH_DATA', 'DEV_RETENTION', 'AI_SUMMARY'));

-- 2) 해설 저장
CREATE TABLE public.ai_report_summaries (
  summary_id         uuid NOT NULL DEFAULT gen_random_uuid() PRIMARY KEY,
  user_id            uuid NOT NULL,
  period_from        date NOT NULL,
  period_to          date NOT NULL,
  input_hash         varchar(64) NOT NULL,
  input              jsonb NOT NULL,
  summary            text NOT NULL,
  source             varchar(10) NOT NULL,
  model              varchar(50) NOT NULL,
  prompt_version     varchar(20) NOT NULL,
  created_at         timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT ck_ai_report_summaries_1 CHECK (source IN ('AI', 'FALLBACK')),
  CONSTRAINT ck_ai_report_summaries_2 CHECK (period_to >= period_from),
  CONSTRAINT fk_ai_report_summaries_user_id FOREIGN KEY (user_id) REFERENCES auth.users(id) ON DELETE CASCADE
);
COMMENT ON TABLE public.ai_report_summaries IS 'AI 리포트 해설 - 기간 통계(입력)와 Claude 해설(출력) 저장·재사용, 하루 한도 집계';
COMMENT ON COLUMN public.ai_report_summaries.input_hash IS '기간·입력 숫자의 SHA-256. 같은 기록이면 다시 호출하지 않는다';
COMMENT ON COLUMN public.ai_report_summaries.input IS 'Claude에 보낸 숫자(유효 측정 횟수·평균·최고·최저 심박·평균 호흡·지난주 대비 차이). 메모·이메일 등은 보내지 않는다';
COMMENT ON COLUMN public.ai_report_summaries.source IS 'AI = 검사를 통과한 Claude 해설 / FALLBACK = 두 번 모두 검사에 걸려 서버가 만든 기본 문구';
COMMENT ON COLUMN public.ai_report_summaries.prompt_version IS '지시문 버전(예: v4). 지시문을 바꾸면 올려서 옛 해설을 재사용하지 않게 한다';
CREATE UNIQUE INDEX ux_ai_report_summaries_1 ON public.ai_report_summaries (user_id, input_hash, prompt_version);
CREATE INDEX ix_ai_report_summaries_1 ON public.ai_report_summaries (created_at);

ALTER TABLE public.ai_report_summaries ENABLE ROW LEVEL SECURITY;
CREATE POLICY ai_summary_select_own ON public.ai_report_summaries
  FOR SELECT TO authenticated USING (user_id = (SELECT auth.uid()));
REVOKE INSERT, UPDATE, DELETE ON public.ai_report_summaries FROM anon, authenticated;

COMMIT;

-- 확인: 아래 두 줄이 각각 1행씩 나오면 성공
-- SELECT conname, pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'ck_consent_records_1';
-- SELECT count(*) FROM public.ai_report_summaries;
