-- 2026-11-25 사용자 역할(anon·authenticated)에 남아 있던 쓰지 않는 표 권한 정리
--
-- 왜: Supabase는 새 표를 만들면 anon(로그인 전)·authenticated(로그인 후)에게 모든 권한을 준다.
--     지금까지는 INSERT·UPDATE·DELETE만 회수했고, TRUNCATE(표 비우기, RLS를 거치지 않음)·TRIGGER·REFERENCES가 남아 있었다.
--     앱과 자동 API(PostgREST)로는 이 권한을 쓸 길이 없어 실제 위험은 없지만(2026-11-25 보안 점검으로 확인),
--     설계 규칙 "사용자는 본인 데이터 조회만"에 실제 설정을 맞춘다.
-- 무엇이 바뀌나: 표 권한에서 TRUNCATE·TRIGGER·REFERENCES만 뺀다. SELECT(본인 것만 보이게 하는 RLS)는 그대로,
--     서버(postgres 직접 접속)·service_role·분석 작업자(waveeye_worker, 함수 실행만)는 영향 없다.
-- 앞으로 만들 표: postgres가 public에 새 표를 만들어도 사용자 역할에 쓰기·비우기 권한이 자동으로 붙지 않게 기본값도 바꾼다.
--
-- 실행: Supabase SQL Editor 새 창에 전체를 붙여 넣고 Run. 여러 번 실행해도 결과는 같다.

BEGIN;

REVOKE TRUNCATE, TRIGGER, REFERENCES ON ALL TABLES IN SCHEMA public FROM anon, authenticated;

ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  REVOKE INSERT, UPDATE, DELETE, TRUNCATE, TRIGGER, REFERENCES ON TABLES FROM anon, authenticated;

COMMIT;

-- 확인: 모든 표가 SELECT 한 줄씩만 나오면 정상 (표 9개 × anon·authenticated = 18줄)
SELECT table_name, grantee, string_agg(privilege_type, ', ' ORDER BY privilege_type) AS privileges
  FROM information_schema.role_table_grants
 WHERE table_schema = 'public' AND grantee IN ('anon', 'authenticated')
 GROUP BY table_name, grantee
 ORDER BY table_name, grantee;
