-- 2026-11-25 사용자 역할(anon·authenticated)에 남아 있던 쓰지 않는 권한 정리
--
-- 왜: Supabase는 새 표·번호 생성기(시퀀스)를 만들면 anon(로그인 전)·authenticated(로그인 후)에게 모든 권한을 준다.
--     지금까지는 표의 INSERT·UPDATE·DELETE만 회수했고, 아래가 남아 있었다.
--       - 표: TRUNCATE(표 비우기, RLS를 거치지 않음)·TRIGGER·REFERENCES·MAINTAIN(PostgreSQL 17 새 권한: 표 정리·잠금)
--       - 시퀀스(analysis_segments 구간 번호): 다음 번호 받기·번호 바꾸기
--     앱과 자동 API(PostgREST)로는 이 권한을 쓸 길이 없어 실제 위험은 없지만(2026-11-25 보안 점검으로 확인),
--     설계 규칙 "사용자는 본인 데이터 조회만"에 실제 설정을 맞춘다.
-- 무엇이 바뀌나: 사용자 역할에는 표 SELECT(본인 것만 보이게 하는 RLS)만 남는다.
--     서버(postgres 직접 접속)·service_role·분석 작업자(waveeye_worker, 함수 실행만)는 영향 없다.
-- 앞으로 만들 표·시퀀스: postgres가 public에 새로 만들어도 사용자 역할에 조회 말고는 권한이 붙지 않게 기본값도 바꾼다.
--
-- 실행: Supabase SQL Editor 새 창에 전체를 붙여 넣고 Run. 여러 번 실행해도 결과는 같다.
-- (2026-11-25 처음 실행 뒤 MAINTAIN·시퀀스 줄을 추가함 → 전체를 한 번 더 실행)

BEGIN;

-- 표
REVOKE TRUNCATE, TRIGGER, REFERENCES, MAINTAIN ON ALL TABLES IN SCHEMA public FROM anon, authenticated;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  REVOKE INSERT, UPDATE, DELETE, TRUNCATE, TRIGGER, REFERENCES, MAINTAIN ON TABLES FROM anon, authenticated;

-- 시퀀스(번호 생성기): 행을 넣는 것은 서버뿐이라 사용자 역할에는 필요 없다
REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM anon, authenticated;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  REVOKE ALL ON SEQUENCES FROM anon, authenticated;

COMMIT;

-- 확인: 표 9개는 "SELECT"만, 시퀀스는 "(없음)"이면 정상
SELECT c.relname AS name,
       CASE c.relkind WHEN 'S' THEN '시퀀스' ELSE '표' END AS kind,
       r.rolname AS role,
       coalesce(nullif(concat_ws(', ',
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'SELECT')     THEN 'SELECT' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'INSERT')     THEN 'INSERT' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'UPDATE')     THEN 'UPDATE' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'DELETE')     THEN 'DELETE' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'TRUNCATE')   THEN 'TRUNCATE' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'TRIGGER')    THEN 'TRIGGER' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'REFERENCES') THEN 'REFERENCES' END,
         CASE WHEN c.relkind <> 'S' AND has_table_privilege(r.oid, c.oid, 'MAINTAIN')   THEN 'MAINTAIN' END,
         CASE WHEN c.relkind = 'S' AND has_sequence_privilege(r.oid, c.oid, 'USAGE')    THEN 'USAGE' END,
         CASE WHEN c.relkind = 'S' AND has_sequence_privilege(r.oid, c.oid, 'UPDATE')   THEN 'UPDATE' END,
         CASE WHEN c.relkind = 'S' AND has_sequence_privilege(r.oid, c.oid, 'SELECT')   THEN 'SELECT' END), ''), '(없음)') AS privileges
  FROM pg_class c
  JOIN pg_namespace n ON n.oid = c.relnamespace
 CROSS JOIN pg_roles r
 WHERE n.nspname = 'public' AND c.relkind IN ('r', 'S') AND r.rolname IN ('anon', 'authenticated')
 ORDER BY kind DESC, name, role;
