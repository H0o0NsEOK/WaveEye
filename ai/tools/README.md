# 분석 도구

| 파일 | 하는 일 |
|---|---|
| `export_golden.py` | **정답지 추출**: 영상을 분석 엔진과 똑같이 계산하면서 단계별 중간값(얼굴 평균 색, POS 신호, 필터 결과, 구간 판정)을 숫자 파일로 남긴다. 휴대폰 분석 시험판에서 C#으로 옮긴 계산이 맞는지 확인하는 기준 |
| `make_synthetic_video.py` | 정답(HR·RR)을 아는 합성 영상 만들기. 실제 사람 영상이 아니라 개인 정보가 없다 |
| `정답지_만들기.ipynb` | **Colab 노트북**: 준비 → (선택) 합성 영상 시험 → 영상 올리기 → 정답지 만들기 → 내려받기 → 영상 지우기. 촬영 방법과 GitHub 토큰 만드는 법도 들어 있다 |

모두 분석 엔진(`ai/engine/analyze.py`)을 **고치지 않고** 그대로 불러 쓴다.

> 2026-11-13: 엔진이 engine-0.2(PR #28, 호흡 최고점 1/f 가중)로 바뀌어, 정답지 도구의 단계별 계산에도 같은 가중을 넣었다. 고치기 전 도구로 새 엔진을 돌리면 자체 확인이 "실패"로 나온다(잘못된 정답지를 막는 장치가 동작한 것). engine-0.1·0.2 모두 이 도구로 만들 수 있다.

## 정답지 만들기 (Colab)

이 도구는 시험판 브랜치 `proto/on-device`에만 있다(main에는 병합하지 않음).

### 방법 A: 노트북 쓰기 (추천)

1. 노트북 받기: GitHub에서 [`ai/tools/정답지_만들기.ipynb`](https://github.com/H0o0NsEOK/WaveEye/blob/proto/on-device/ai/tools/%EC%A0%95%EB%8B%B5%EC%A7%80_%EB%A7%8C%EB%93%A4%EA%B8%B0.ipynb) → 오른쪽 위 **Download raw file**
2. [colab.research.google.com](https://colab.research.google.com) → **업로드** 탭 → 받은 파일 선택
3. 노트북 안의 0번(처음 한 번: GitHub 토큰 등록)부터 위에서 차례로 실행

2026-11-12 Docker에서 모든 셀을 순서대로 실행해 확인함(Colab 기능만 흉내): 비공개 저장소 받기, 도구 가져오기, OpenCV 4.14, 합성 영상 HR 72.1·RR 14.9, 정답지 26/26 통과, 영상 삭제.

### 방법 B: "영상 분석 서버" 노트북에 셀 추가하기

1. "영상 분석 서버" 노트북(`ai/영상_분석_서버.ipynb`)의 **1번 준비 셀**만 실행한다(저장소·rPPG-Toolbox·OpenCV 4.x 준비). 2·3번 셀(분석 서버 실행)은 필요 없다.
2. 새 셀에서 시험판 브랜치의 도구 폴더만 받아 온다. 준비 셀과 같은 방식으로 토큰을 넘기고(화면·파일에 남지 않음), 나머지 코드는 main 그대로 둔다.

```python
import os, subprocess
from google.colab import userdata
env = dict(os.environ, GIT_TOKEN=userdata.get("GITHUB_TOKEN"), GIT_TERMINAL_PROMPT="0")
helper = "credential.helper=!f() { echo username=x-access-token; echo password=$GIT_TOKEN; }; f"
r = subprocess.run(["git", "-C", "/content/WaveEye", "-c", helper, "fetch", "-q", "--depth", "1", "origin", "proto/on-device"],
                   env=env, capture_output=True, text=True)
if r.returncode == 0:
    subprocess.run(["git", "-C", "/content/WaveEye", "checkout", "FETCH_HEAD", "--", "ai/tools"], check=True)
print("도구 준비 완료" if r.returncode == 0 else "실패: " + r.stderr[-300:])
```

3. 새 셀을 만들어 아래를 실행한다. 영상 선택 창이 뜨면 영상 3~5개를 고른다.

```python
from google.colab import files
up = files.upload()                       # 영상 선택 (mp4/mov)
names = " ".join(f'"{n}"' for n in up)
!python /content/WaveEye/ai/tools/export_golden.py --out /content/golden --zip {names}
files.download("/content/golden.zip")     # 결과 내려받기
```

4. 기기 이름이나 스마트워치 심박수를 함께 남기려면 `info.csv`도 올리고 `--info info.csv`를 붙인다.

```
file,device,reference_hr,note
a.mp4,samsung SM-S948N,72,밝은 곳 정면
b.mp4,samsung SM-F711N,,30fps 기기 · 약간 움직임
```

영상 1개에 1~2분 걸린다(엔진으로 한 번, 단계별로 한 번 계산해서 서로 비교하기 때문).

### 화면에 나오는 것

```
[v01] a.mp4 분석 중...
[v01] fps 60.00 · 30.0초 · HR 72.1 (3/3) · RR 14.9 (3/3)
자체 확인: 26/26 통과
폴더 ↔ 영상
  v01 = a.mp4
```

- **자체 확인**: 단계별로 다시 계산한 값이 엔진 결과와 소수점 끝자리까지 같은지 확인한 것이다. "실패"가 있으면 정답지로 쓰지 말고 알려 줄 것.
- **폴더 ↔ 영상** 대응은 화면에만 나온다. 파일 이름에 이름·날짜가 있을 수 있어 정답지 파일에는 남기지 않는다(대신 `meta.json`의 `source_sha256_12`로 같은 영상인지 확인할 수 있다).

## 정답지에 들어 있는 것

영상 폴더(`v01`, `v02`, ...)마다 아래 파일이 있다. 자세한 설명은 정답지 안의 `README.md`에 자동으로 적힌다.

| 파일 | 내용 |
|---|---|
| `meta.json` | fps, 프레임 수, 얼굴·가슴 상자, 실제 설정값(분석 서버 `SEGMENT_CONFIG`를 그대로 읽음), 계산 상수, 기기 |
| `rgb.csv` | 프레임마다 얼굴 평균 RGB (POS에 실제로 들어간 값) |
| `face_checks.csv` | 얼굴 검출을 한 프레임과 결과 |
| `hr_segments.json` / `rr_segments.json` | 구간별 반올림 전 bpm, peak_ratio, 판정, 이유, 필터 계수 |
| `hr_segK.csv` | POS 원신호 → 추세 제거 → POS 필터 → 추정 필터 |
| `rr_flow.csv`, `rr_segK.csv` | 가슴 움직임 신호와 필터 결과 |
| `result.json` | 엔진 `analyze()` 결과 그대로 |

**영상과 얼굴 이미지는 들어 있지 않다.** 숫자만 있어 개인을 알아볼 수 없다.

## 합성 영상으로 먼저 시험해 보기

```python
!pip -q install scikit-image
!python /content/WaveEye/ai/tools/make_synthetic_video.py /content/syn60.mp4 60 30 72 15
!python /content/WaveEye/ai/tools/export_golden.py --out /content/golden_syn /content/syn60.mp4
```

HR 72 근처, RR 15 근처가 나오면 정상이다(2026-11-12 확인: 60fps HR 72.1·RR 14.9, 30fps HR 72.1·RR 14.8, 자체 확인 26/26).
