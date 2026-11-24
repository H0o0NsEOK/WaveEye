-- 측정 메모: 상황 태그 + 컨디션 (2026-11-24)
-- Supabase SQL Editor 새 창에 붙여 넣고 실행한다. 한 트랜잭션이라 중간에 실패하면 아무것도 바뀌지 않는다.
-- ⚠ 서버 코드(PUT /measurements/{id}/note, 측정 조회에 context_tags·condition_score 포함)를 배포하기 "전에" 실행해야 한다.
--    순서를 바꾸면 새 서버가 없는 컬럼을 읽으려다 측정 조회·목록이 모두 실패한다.
--
-- 결과 화면에서 사용자가 고르는 값만 저장한다(자유 글 없음).
--   context_tags    : 상황 태그 코드 목록(없으면 빈 배열). 앱 화면 이름 = 운동 후·커피·잠 부족·긴장·식사 후·편히 쉰 뒤
--   condition_score : 컨디션 1(아주 나쁨)~5(아주 좋음), 고르지 않으면 NULL
-- 쓰기는 백엔드(postgres 직접 연결)만 한다. 사용자(authenticated)는 기존 RLS로 본인 측정 조회만 가능하다(바꿀 것 없음).
-- 허용 값은 서버 MeasurementNoteRules와 같아야 한다(테스트가 이 파일과 비교).

BEGIN;

-- 상수 기본값이라 기존 행을 다시 쓰지 않는다(PostgreSQL 11+): 큰 테이블이어도 바로 끝난다.
ALTER TABLE public.measurements
  ADD COLUMN context_tags varchar(20)[] NOT NULL DEFAULT '{}',
  ADD COLUMN condition_score smallint;

ALTER TABLE public.measurements
  ADD CONSTRAINT ck_measurements_5
    CHECK (context_tags <@ ARRAY['EXERCISE', 'CAFFEINE', 'SLEEP_LACK', 'TENSE', 'AFTER_MEAL', 'RESTED']::varchar(20)[]),
  ADD CONSTRAINT ck_measurements_6
    CHECK (condition_score BETWEEN 1 AND 5);

COMMENT ON COLUMN public.measurements.context_tags IS
  '측정 메모: 사용자가 고른 상황 태그(EXERCISE·CAFFEINE·SLEEP_LACK·TENSE·AFTER_MEAL·RESTED), 없으면 빈 배열. 2026-11-24';
COMMENT ON COLUMN public.measurements.condition_score IS
  '측정 메모: 사용자가 고른 컨디션 1(아주 나쁨)~5(아주 좋음), 고르지 않으면 NULL. 2026-11-24';

COMMIT;

-- 확인: 아래가 2행(context_tags, condition_score) 나오면 성공
-- SELECT column_name, data_type, column_default FROM information_schema.columns
--  WHERE table_schema = 'public' AND table_name = 'measurements' AND column_name IN ('context_tags', 'condition_score');
