# 분석 작업자 (worker)

앱이 올린 측정 영상을 분석 엔진(`ai/engine/analyze.py`)으로 분석해 결과를 DB에 저장하는 프로그램입니다.
켜 두면 몇 초마다 대기 작업을 확인하고, 있으면 **영상 다운로드 → 분석 → 결과 저장 → 영상 삭제**를 반복합니다.

- 작업자가 꺼져 있으면 앱은 "측정 결과를 분석하고 있어요"에서 기다리다 3분 뒤 기록 탭으로 이동합니다.
  측정은 대기 상태로 남아 있다가 작업자를 켜면 처리됩니다.
- DB 규칙(함수 4개, 재시도 등)은 `docs/작업자_연동_가이드.md`에 있습니다.

## Colab에서 실행하기

### 0. 처음 한 번: 비밀값 등록
Colab 왼쪽의 **열쇠 아이콘(보안 비밀)** 에서 아래 2개를 추가하고 "노트북 액세스"를 켭니다.

| 이름 | 값 |
|---|---|
| `DATABASE_URL` | DB 접속 주소 (백엔드 담당에게 1:1로 받기) |
| `SUPABASE_SERVICE_ROLE_KEY` | 영상 다운로드용 키 (백엔드 담당에게 1:1로 받기) |

> ⚠️ 두 값 모두 DB 전체 권한입니다. **노트북 셀에 직접 붙여 넣지 마세요.**
> 셀에 쓰면 노트북을 저장·커밋할 때 값이 함께 올라갑니다. (GitHub 토큰도 같은 방법으로 보안 비밀에 넣어 쓰세요.)

백엔드 담당은 자기 PC에서 아래 명령으로 값을 **화면에 표시하지 않고 클립보드로** 복사할 수 있습니다.
```powershell
backend\scripts\copy-worker-secret.ps1 -Name DatabaseUrl      # DATABASE_URL 값
backend\scripts\copy-worker-secret.ps1 -Name ServiceRoleKey   # SUPABASE_SERVICE_ROLE_KEY 값
```

### 1. 준비 (Colab 세션을 새로 열 때마다)
WaveEye 저장소가 `/content/WaveEye`에 받아져 있어야 합니다(기존 노트북의 clone 셀).
```python
!git clone -q --depth 1 https://github.com/ubicomplab/rPPG-Toolbox /content/rPPG-Toolbox
!pip -q install "psycopg[binary]"
```

### 2. 비밀값 불러오기
```python
import os
from google.colab import userdata
os.environ["DATABASE_URL"] = userdata.get("DATABASE_URL")
os.environ["SUPABASE_SERVICE_ROLE_KEY"] = userdata.get("SUPABASE_SERVICE_ROLE_KEY")
```

### 3. 실행
```python
!python /content/WaveEye/ai/worker/worker.py
```
정상이면 이렇게 나옵니다. 멈추려면 셀의 **정지 버튼**을 누릅니다.
```
[10:01:40] 작업자 시작. 대기 작업을 확인합니다. (종료: Ctrl+C 또는 정지 버튼)
[10:01:40] 작업 시작 ed53dac5-… (시도 1회차, 측정 60d112af-…)
[10:01:42] 영상 30.9MB 다운로드, 분석 중…
[10:02:01] 결과 SAVED: HR 72.7 (3/3) · RR 13.9 (3/3) · 18.9초
```
`HR 72.7 (3/3)`은 "구간 3개 중 3개가 유효, 평균 72.7"이라는 뜻입니다.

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
| 판정 기준값 | 엔진 기본값 그대로 | `engine/analyze.py`의 `DEFAULT_CONFIG` |

## 결과와 실패 처리

| 상황 | 작업자가 하는 일 | 앱에 보이는 것 |
|---|---|---|
| 분석 성공 | 구간 결과 저장 (`SAVED`) | 결과 화면. 구간이 모두 보류면 품질 안내 화면 |
| 엔진이 분석 불가로 판단 (`NO_FACE`, `VIDEO_UNREADABLE`, `VIDEO_TOO_SHORT`, `ANALYSIS_ERROR`, `INVALID_RESULT`) | 재시도 없이 최종 실패 | `NO_FACE`는 "얼굴 위치" 안내, 나머지는 "분석하지 못했어요, 다시 측정" |
| 영상 다운로드 실패 (`DOWNLOAD_FAILED`), 예상 못 한 오류 (`WORKER_ERROR`) | 최대 3회까지 다시 시도 | 계속 분석 중 → 3회 모두 실패하면 "분석하지 못했어요" |
| 분석 도중 작업자가 꺼짐 | — (5분 뒤 자동으로 대기 상태로 돌아가 다시 처리됨) | 분석 중 |

## 다른 PC에서 실행할 때 주의
- **OpenCV는 4.x**를 써야 합니다(`pip install "opencv-python-headless<5"`). 5.0에서는 엔진이 쓰는 얼굴 검출기(`CascadeClassifier`)가 없어 모든 분석이 `ANALYSIS_ERROR`로 실패합니다.
- 엔진이 rPPG-Toolbox를 `/content/rPPG-Toolbox`에서 찾습니다. 다른 위치라면 `engine/analyze.py`의 `TOOLBOX_PATH`를 맞춰야 합니다.
- 필요한 패키지: `numpy scipy opencv-python-headless<5 scikit-image scikit-learn "psycopg[binary]"`

## 검증 기록 (2026-11-10)
앱에서 실제로 촬영한 영상(32초, 1280×720, 59fps, 30.9MB)으로 작업 확보 → 다운로드 → 분석 → 저장까지 실행:
HR 3/3 구간 유효(평균 72.7), RR 3/3 구간 유효(평균 13.9), 분석 18.9초(CPU). DB 저장 내용 확인 후 되돌림(ROLLBACK).
RR은 구간별 값 차이가 컸습니다(20.6 / 8.0 / 13.0) — 엔진 쪽 확인이 필요합니다.
