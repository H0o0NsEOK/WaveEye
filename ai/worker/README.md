# 분석 작업자 (worker)

앱이 올린 측정 영상을 분석 엔진(`ai/engine/analyze.py`)으로 분석해 결과를 DB에 저장하는 프로그램입니다.
켜 두면 몇 초마다 대기 작업을 확인하고, 있으면 **영상 다운로드 → 분석 → 결과 저장 → 영상 삭제**를 반복합니다.

- 작업자가 꺼져 있으면 앱은 "측정 결과를 분석하고 있어요"에서 기다리다 3분 뒤 기록 탭으로 이동합니다.
  측정은 대기 상태로 남아 있다가 작업자를 켜면 처리됩니다.
- DB 규칙(함수 4개, 재시도 등)은 `docs/작업자_연동_가이드.md`에 있습니다.

## Colab에서 실행하기

> 아래 셀 3개가 그대로 들어 있는 노트북이 `ai/영상_분석_서버.ipynb`에 있습니다. Colab에서 **파일 → 노트 업로드**로 열어 위에서부터 실행하면 됩니다.
> 노트북에는 비밀값을 쓰지 않습니다(값은 Colab 보안 비밀에만).

### 0. 처음 한 번: 비밀값 등록
Colab 왼쪽의 **열쇠 아이콘(보안 비밀)** 에서 아래 4개를 추가하고 "노트북 액세스"를 켭니다.

| 이름 | 값 | 할 수 있는 일 |
|---|---|---|
| `GITHUB_TOKEN` | 저장소를 받기 위한 본인 GitHub 토큰 (아래 만드는 법) | — |
| `DATABASE_URL` | 작업자 전용 DB 계정 주소 (백엔드 담당에게 1:1로 받기) | 작업 함수 4개 호출만 (테이블 직접 조회·수정 불가) |
| `WORKER_EMAIL` | 작업자 전용 로그인 이메일 (백엔드 담당에게 받기) | 측정 영상 읽기만 |
| `WORKER_PASSWORD` | 위 계정 비밀번호 (백엔드 담당에게 1:1로 받기) | — |

> 2026-11-11부터 **작업자 전용 계정**을 씁니다. 예전의 `SUPABASE_SERVICE_ROLE_KEY`(최고 권한 키)와 `postgres` 주소는 지워 주세요.
> 새 계정은 권한이 좁아서, 값이 새더라도 DB를 지우거나 다른 정보를 읽을 수 없습니다. 그래도 **노트북 셀에 직접 붙여 넣지 마세요.**
> 셀에 쓰면 노트북을 저장·커밋할 때 값이 함께 올라갑니다. GitHub 토큰도 마찬가지입니다(2026-11-10 노트북에 토큰이 들어가 재발급한 일이 있었습니다).

**GitHub 토큰 만드는 법**: GitHub → Settings → Developer settings → Personal access tokens → **Tokens (classic)** → Generate new token (classic)
→ 권한은 **`repo`** 하나만, 만료일은 시연(12/16) 이후로. 본인의 모든 저장소에 접근하는 권한이므로 보안 비밀에만 넣습니다.

백엔드 담당은 자기 PC에서 아래 명령으로 값을 **화면에 표시하지 않고 클립보드로** 복사할 수 있습니다.
```powershell
backend\scripts\setup-worker-account.ps1                       # 처음 한 번: 작업자 계정 만들기 (아래 "작업자 전용 계정" 참고)
backend\scripts\copy-worker-secret.ps1 -Name WorkerDatabaseUrl # DATABASE_URL 값
backend\scripts\copy-worker-secret.ps1 -Name WorkerEmail       # WORKER_EMAIL 값
backend\scripts\copy-worker-secret.ps1 -Name WorkerPassword    # WORKER_PASSWORD 값
```

### 1. 준비 (Colab 세션을 새로 열 때마다)
WaveEye 저장소를 받습니다. 이미 받아 둔 세션이면 최신으로 갱신합니다.
```python
import os, subprocess
from google.colab import userdata

REPO, DEST = "https://github.com/H0o0NsEOK/WaveEye.git", "/content/WaveEye"
env = dict(os.environ, GIT_TOKEN=userdata.get("GITHUB_TOKEN"), GIT_TERMINAL_PROMPT="0")
helper = "credential.helper=!f() { echo username=x-access-token; echo password=$GIT_TOKEN; }; f"
cmd = (["git", "-C", DEST, "-c", helper, "pull", "-q"] if os.path.isdir(DEST + "/.git")
       else ["git", "-c", helper, "clone", "-q", "--depth", "1", REPO, DEST])
r = subprocess.run(cmd, env=env, capture_output=True, text=True)
print("저장소 준비 완료" if r.returncode == 0 else "실패: " + r.stderr[-300:])

!git clone -q --depth 1 https://github.com/ubicomplab/rPPG-Toolbox /content/rPPG-Toolbox 2>/dev/null
!pip -q uninstall -y opencv-python opencv-contrib-python opencv-python-headless
!pip -q install "opencv-python-headless<5" "psycopg[binary]"
```
> **OpenCV는 4.x로 맞춥니다.** Colab에 기본으로 깔린 OpenCV가 5.x이면 엔진이 쓰는 얼굴 검출기(`CascadeClassifier`)가 없어
> 모든 분석이 `ANALYSIS_ERROR`로 실패합니다(2026-11-11 실제로 발생). 기본 패키지 3개가 같은 `cv2` 폴더를 함께 쓰기 때문에
> 먼저 모두 지우고 4.x 하나만 설치합니다. 작업자는 시작할 때 이를 확인해, 맞지 않으면 작업을 맡지 않고 멈춥니다.
> 토큰을 주소(`https://토큰@github.com/...`)에 넣지 않고 git의 인증 도우미로만 넘깁니다.
> 그래서 오류가 나도 출력에 토큰이 찍히지 않고, `.git/config`에도 남지 않습니다.
> **`!git clone https://{토큰}@...` 방식은 쓰지 마세요** — 출력·노트북·설정 파일에 토큰이 남습니다.

### 2. 비밀값 불러오기
```python
import os
from google.colab import userdata
for name in ("DATABASE_URL", "WORKER_EMAIL", "WORKER_PASSWORD"):
    os.environ[name] = userdata.get(name)
```
작업자를 실행했을 때 `영상 내려받기: 작업자 전용 계정 사용`이 나오면 새 계정으로 동작하는 것입니다.

### 3. 실행
```python
!python /content/WaveEye/ai/worker/worker.py
```
정상이면 이렇게 나옵니다. 작업자는 **셀이 실행 중인 동안 계속** 5초마다 대기 작업을 확인합니다(끝나지 않는 것이 정상). 멈추려면 셀의 **정지 버튼**을 누릅니다.
```
[10:01:40] 작업자 시작. 대기 작업을 확인합니다. (종료: Ctrl+C 또는 정지 버튼)
[10:01:40] 작업 시작 ed53dac5-… (시도 1회차, 측정 60d112af-…)
[10:01:42] 영상 30.9MB 다운로드, 분석 중…
[10:02:01] 결과 SAVED: HR 72.7 (3/3) · RR 13.9 (3/3) · 18.9초
```
`HR 72.7 (3/3)`은 "구간 3개 중 3개가 유효, 평균 72.7"이라는 뜻입니다.

### 세션과 작업자
- 작업자는 **Colab 세션이 살아 있는 동안만** 동작합니다. 탭을 닫거나 오래 두면(무료 기준 약 1시간 반 미사용, 최대 12시간) 세션이 끊기고 작업자도 멈춥니다.
- 꺼져 있는 동안 들어온 측정은 대기 상태로 쌓였다가, 다시 켜면 차례로 처리됩니다. 테스트할 때만 켜도 됩니다.
- 시연 때는 **Colab Pro**(유료)로 실행합니다(팀 결정 2026-11-10). 세션이 더 오래 유지되고 더 빠른 컴퓨터를 받을 수 있습니다. 시연 전에 미리 켜고 탭을 열어 둡니다.
- `ai/engine/worker.py`(두 번째 작업자)는 실행하지 마세요. 사유 코드가 팀 기준과 달라 앱 안내가 맞지 않습니다.

## 실행 옵션

| 명령 | 동작 |
|---|---|
| `python worker.py` | 계속 실행 |
| `python worker.py --once` | 작업 1개만 처리하고 종료 (대기 작업이 없으면 바로 종료) |
| `python worker.py --file 영상.mp4` | DB 없이 영상 하나만 분석해 결과를 출력 (엔진을 고친 뒤 확인할 때) |

## 설정

| 항목 | 값 | 위치 |
|---|---|---|
| 구간 | 20초 구간, 5초 간격 → 30초 영상에서 구간 3개 | `worker.py`의 `SEGMENT_CONFIG` |
| 구간 덮어쓰기 | DB `model_versions.config`에 `win_sec`·`hop_sec`·`min_seg_sec`가 있으면 그 값 사용 | — |
| 판정 기준값 | 엔진 기본값 그대로 (HR 허용 40~180, RR 허용 8~28. RR 필터는 6~30으로 일부러 더 넓게 둠) | `engine/analyze.py`의 `DEFAULT_CONFIG` |
| 얼굴 확인 간격 | 30프레임마다 (60fps 영상이면 0.5초마다). 신호 계산은 모든 프레임 사용 | `DEFAULT_CONFIG`의 `face_check_every` |
| 모델 기록 | DB 활성 모델 HR `POS`·RR `CHEST_OF_MEDIAN` (`engine-0.1`, 2026-11-10 등록) | `model_versions` |

## 결과와 실패 처리

| 상황 | 작업자가 하는 일 | 앱에 보이는 것 |
|---|---|---|
| 분석 성공 | 구간 결과 저장 (`SAVED`) | 결과 화면. 구간이 모두 보류면 품질 안내 화면 |
| 엔진이 분석 불가로 판단 (`NO_FACE`, `VIDEO_UNREADABLE`, `VIDEO_TOO_SHORT`, `ANALYSIS_ERROR`, `INVALID_RESULT`) | 재시도 없이 최종 실패 | `NO_FACE`는 "얼굴 위치" 안내, 나머지는 "분석하지 못했어요, 다시 측정" |
| 영상 다운로드 실패 (`DOWNLOAD_FAILED`), 예상 못 한 오류 (`WORKER_ERROR`) | 최대 3회까지 다시 시도 | 계속 분석 중 → 3회 모두 실패하면 "분석하지 못했어요" |
| 분석 도중 작업자가 꺼짐 | — (5분 뒤 자동으로 대기 상태로 돌아가 다시 처리됨) | 분석 중 |

## 작업자 전용 계정 (2026-11-11)

| 계정 | 종류 | 권한 |
|---|---|---|
| `waveeye_worker` | DB 역할 | 작업 함수 4개 실행만. 함수는 `SECURITY DEFINER`라 함수 안에서만 테이블을 다룸 |
| `waveeye-worker@example.com` | Supabase Auth 사용자 | Storage 정책 `video_select_worker`로 측정 영상 **읽기만** |

**처음 만들 때 (백엔드 담당, 한 번만)**
1. Supabase SQL Editor 새 창에서 `backend/sql/2026-11-11_worker_role.sql` 실행
2. 내 PC에서 `backend\scripts\setup-worker-account.ps1` 실행 → 비밀번호를 만들어 user-secrets에 저장하고, Auth 사용자를 만들고, DB에 넣을 SQL을 클립보드에 복사
3. SQL Editor 새 창에 붙여 넣고 실행(비밀번호는 평문이 아니라 SCRAM 해시로 들어감). 실행 후 창은 저장하지 말고 닫기
4. `copy-worker-secret.ps1`로 값 3개를 Colab 보안 비밀에 넣기

**값이 새었을 때**: `setup-worker-account.ps1 -Rotate` → 3번 → Colab 값 교체. 이 계정만 바뀌므로 백엔드 서버는 영향이 없습니다.

## 다른 PC에서 실행할 때 주의
- **OpenCV는 4.x**를 써야 합니다(`pip install "opencv-python-headless<5"`). 5.0에서는 엔진이 쓰는 얼굴 검출기(`CascadeClassifier`)가 없어 모든 분석이 `ANALYSIS_ERROR`로 실패합니다.
- 엔진이 rPPG-Toolbox를 `/content/rPPG-Toolbox`에서 찾습니다. 다른 위치라면 `engine/analyze.py`의 `TOOLBOX_PATH`를 맞춰야 합니다.
- 필요한 패키지: `numpy scipy opencv-python-headless<5 scikit-image scikit-learn "psycopg[binary]"`

## 검증 기록 (2026-11-10)
앱에서 실제로 촬영한 영상(32초, 1280×720, 59fps, 30.9MB)으로 작업 확보 → 다운로드 → 분석 → 저장까지 실행:
HR 3/3 구간 유효(평균 72.7), RR 3/3 구간 유효(평균 13.9), 분석 18.9초(CPU). DB 저장 내용 확인 후 되돌림(ROLLBACK).
RR은 구간별 값 차이가 컸습니다(20.6 / 8.0 / 13.0) — 엔진 쪽 확인이 필요합니다.

Colab에서 실제 대기 작업 2건 처리(2026-11-10): 둘 다 SAVED. 분석 시간 110.5초·54.6초(Colab CPU, 이 PC Docker보다 느림).
두 번째 측정은 HR 구간값이 52.1 / 96.1 / 71.0으로 크게 흔들렸는데 모두 VALID로 판정됨 — 유효 판정 기준 확인 필요.

앱 촬영 → Colab 분석 → 앱 결과 화면 전체 흐름 확인(2026-11-10 오전): HR 76.2 (2/3), RR 12.6 (3/3, 구간 6.0 / 8.2 / 23.5), 95.4초.

엔진 변경(PR #16: RR 허용 8~28, 얼굴 확인 간격 30프레임) 후 Colab 측정 2건(2026-11-10 오후):

| 측정 | HR | RR | 분석 시간 |
|---|---|---|---|
| 1 | 78.3 (3/3) | 10.8 (3/3) | 103.2초 |
| 2 | 75.7 (3/3) | 8.4 (3/3) | 87.2초 |

- HR은 두 번 모두 3/3 유효, 얼굴 놓침(`ROI_LOST`) 없음 → 얼굴 확인 간격을 늘려도 정확도 문제 없음.
- RR 평균이 정상 안정 호흡(분당 12~20)보다 낮음 → 느린 몸 움직임을 호흡으로 잡는지 엔진 확인 필요.
- 얼굴 확인 단계는 이 PC에서 4.3초 → 1.7초로 줄었지만 전체 시간은 크게 줄지 않음 → 느린 단계가 따로 있음.
