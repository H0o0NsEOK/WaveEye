-- ------------------------------------------------------------------
-- 분석 작업자 전용 DB 역할 (2026-11-11)
--
-- 왜 필요한가:
--   지금까지 Colab 작업자는 DB 최고 권한 계정(postgres)과 service_role 키로 접속했다.
--   이 값이 새면 모든 테이블을 읽고 지울 수 있다.
--   작업자에게 필요한 것은 "작업 함수 4개 호출"과 "영상 내려받기"뿐이므로, 그만큼만 할 수 있는 계정으로 바꾼다.
--
-- 바꾸는 것:
--   1) 작업 함수 4개를 SECURITY DEFINER로 바꾼다.
--      → 함수 안의 SQL이 "부른 사람"이 아니라 "함수 주인(postgres)" 권한으로 실행된다.
--        그래서 작업자 역할에 테이블 권한을 하나도 주지 않아도 함수는 동작한다.
--      (search_path = '' 고정은 그대로 유지 — DEFINER 함수가 엉뚱한 스키마의 객체를 쓰지 않게 하는 안전장치)
--   2) 로그인 가능한 역할 waveeye_worker를 만들고, 함수 4개 실행 권한만 준다(테이블 권한 없음).
--
-- 이 파일에 없는 것 (비밀값·환경마다 다른 값이라 스크립트가 만든다 — backend/scripts/setup-worker-account.ps1):
--   - waveeye_worker 비밀번호 (평문이 아니라 SCRAM 해시로 넣는다. DB 로그에 평문이 남지 않게)
--   - 영상 내려받기용 Storage 정책 video_select_worker (작업자 전용 Auth 사용자 ID가 들어감)
--
-- 여러 번 실행해도 안전하다. 되돌리기는 이 파일 맨 아래 주석 참고.
-- ------------------------------------------------------------------

BEGIN;

-- 1) 함수 주인 권한으로 실행
ALTER FUNCTION public.worker_claim_job(integer)                         SECURITY DEFINER;
ALTER FUNCTION public.worker_extend_lease(uuid, integer, integer)       SECURITY DEFINER;
ALTER FUNCTION public.worker_save_result(uuid, integer, jsonb, integer) SECURITY DEFINER;
ALTER FUNCTION public.worker_fail_job(uuid, integer, varchar, boolean)  SECURITY DEFINER;

-- 2) 작업자 역할 (비밀번호는 스크립트가 따로 설정. 그전까지는 로그인할 수 없다)
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'waveeye_worker') THEN
    CREATE ROLE waveeye_worker LOGIN NOINHERIT;
  END IF;
END $$;

-- 동시 접속 수 제한(작업자 연결 + lease 연장 연결, 작업자 2~3개 여유), 오래 걸리는 쿼리 차단
ALTER ROLE waveeye_worker CONNECTION LIMIT 8;
ALTER ROLE waveeye_worker SET statement_timeout = '60s';

-- 함수 4개 실행 권한만 준다. public 스키마 USAGE는 함수 이름을 찾는 데 필요하다(테이블 권한과는 별개).
GRANT USAGE ON SCHEMA public TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_claim_job(integer)                         TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_extend_lease(uuid, integer, integer)       TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_save_result(uuid, integer, jsonb, integer) TO waveeye_worker;
GRANT EXECUTE ON FUNCTION public.worker_fail_job(uuid, integer, varchar, boolean)  TO waveeye_worker;

COMMIT;

-- 확인: 함수 4개가 prosecdef = true, 실행 권한에 waveeye_worker가 보여야 한다
SELECT p.proname, p.prosecdef, array_to_string(p.proacl, ' ') AS acl
  FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
 WHERE n.nspname = 'public' AND p.proname LIKE 'worker\_%'
 ORDER BY 1;

-- 되돌리기(필요할 때만):
--   DROP POLICY IF EXISTS video_select_worker ON storage.objects;
--   REVOKE ALL ON FUNCTION public.worker_claim_job(integer), public.worker_extend_lease(uuid, integer, integer),
--          public.worker_save_result(uuid, integer, jsonb, integer), public.worker_fail_job(uuid, integer, varchar, boolean)
--     FROM waveeye_worker;
--   REVOKE USAGE ON SCHEMA public FROM waveeye_worker;
--   DROP ROLE waveeye_worker;
--   ALTER FUNCTION ... SECURITY INVOKER;  (4개)
