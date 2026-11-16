# WaveEye 정답지 (휴대폰 분석 시험판용)

분석 엔진(`ai/engine/analyze.py`)이 계산하는 단계별 중간값입니다. C#으로 옮긴 계산이 같은 결과를 내는지 확인하는 기준으로 씁니다.
영상·얼굴 이미지는 들어 있지 않습니다(숫자만).

## 만든 환경

| 항목 | 값 |
|---|---|
| 엔진 커밋 (WaveEye) | `a28bfc5` |
| rPPG-Toolbox 커밋 | `b7500b8` |
| Python | `3.11.18` |
| NumPy | `2.4.6` |
| SciPy | `1.17.1` |
| OpenCV | `4.14.0` |
| 구간 설정 (worker.py SEGMENT_CONFIG) | `win_sec=20.0, hop_sec=5.0, min_seg_sec=20.0` |

## 영상 목록

| 폴더 | 기기 | fps | 길이(초) | HR 유효 | RR 유효 | HR 평균 | RR 평균 | 기준 심박 | 메모 |
|---|---|---|---|---|---|---|---|---|---|
| v01 | (합성 영상) | 60.0 | 30.0 | 3/3 | 3/3 | 72.1 | 14.8 | 72.0 | 정답 HR 72 / RR 15 · 60fps |
| v02 | (합성 영상) | 30.0 | 30.0 | 3/3 | 3/3 | 72.1 | 14.7 | 72.0 | 정답 HR 72 / RR 15 · 30fps |
| v03 | (합성 영상) | 60.0 | 30.0 | 3/3 | 3/3 | 72.1 | 14.7 | 72.0 | 정답 HR 72 / RR 15 · 60fps · 얼굴이 작게(멀리) 찍힘 (engine-0.1은 0/3 실패) |

## 자체 확인

단계별로 다시 계산한 값이 엔진 함수의 결과와 **완전히 같은지**(소수점 끝자리까지) 확인했습니다.

**결과: 모두 통과** (39/39)

| 확인 | 결과 |
|---|---|
| v01 HR 구간0: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v01 HR 구간0: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v01 HR 구간0: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v01 RR 구간0: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v01 HR 구간1: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v01 HR 구간1: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v01 HR 구간1: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v01 RR 구간1: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v01 HR 구간2: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v01 HR 구간2: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v01 HR 구간2: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v01 RR 구간2: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v01: 구간 판정·값 = 엔진 analyze() 결과 | 통과 |
| v02 HR 구간0: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v02 HR 구간0: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v02 HR 구간0: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v02 RR 구간0: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v02 HR 구간1: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v02 HR 구간1: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v02 HR 구간1: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v02 RR 구간1: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v02 HR 구간2: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v02 HR 구간2: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v02 HR 구간2: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v02 RR 구간2: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v02: 구간 판정·값 = 엔진 analyze() 결과 | 통과 |
| v03 HR 구간0: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v03 HR 구간0: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v03 HR 구간0: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v03 RR 구간0: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v03 HR 구간1: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v03 HR 구간1: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v03 HR 구간1: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v03 RR 구간1: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v03 HR 구간2: 구간 평균 색 = 전체 평균 색의 일부 | 통과 |
| v03 HR 구간2: POS 단계 계산 = POS_WANG 결과 | 통과 |
| v03 HR 구간2: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v03 RR 구간2: bpm·peak_ratio = 엔진 _estimate | 통과 |
| v03: 구간 판정·값 = 엔진 analyze() 결과 | 통과 |

## 파일 설명 (영상 폴더마다)

| 파일 | 내용 |
|---|---|
| `meta.json` | fps, 프레임 수(`n_frames`, 실제로 쓴 `n_used`), 크기, 길이, 얼굴·가슴 상자(x, y, w, h), 실제 설정값, 계산 상수(`constants`), 기기·기준 심박수 |
| `rgb.csv` | `frame, t_sec, r, g, b`: 프레임마다 얼굴 평균 색. 얼굴 상자를 72×72로 줄인 뒤의 평균, RGB 순서, float32 정밀도. **C# 계산의 입력** |
| `face_checks.csv` | `frame, detected`: 얼굴 검출을 한 프레임(`face_check_every`마다)과 결과. 구간의 얼굴 인식률 = 구간 [i0, i1) 안 detected 평균 |
| `hr_segments.json` | HR 구간마다: 시간·프레임 경계, 얼굴 인식률, 반올림 전 bpm(`bpm_raw`), 최고점 주파수, peak_ratio, 판정, 이유, 저장 값(`value`, 소수 1자리), 필터 계수 |
| `hr_segK.csv` | `frame, pos_raw, detrended, bvp, filtered`: POS 원신호 → 추세 제거(λ=100) → POS 1차 필터(=POS_WANG 출력) → 추정용 3차 필터(평균 뺀 뒤) |
| `rr_flow.csv` | `frame, flow`: 프레임 k와 k+1 사이 가슴 세로 움직임 중앙값 (길이 = 프레임 수 - 1) |
| `rr_segments.json` | RR 구간마다 결과 (`flow_from`~`flow_to`가 입력 범위) |
| `rr_segK.csv` | `flow_index, input, filtered`: 추정 필터 전후 |
| `result.json` | 엔진 `analyze()` 결과 그대로 (segments, summary, debug) |

## C#으로 옮길 때 참고

- 숫자는 반올림하지 않은 값입니다(파이썬 repr: 다시 읽으면 같은 값).
- `rgb.csv`는 float32 값이고 그 뒤 계산은 float64가 섞입니다. C#에서 double로만 계산하면 아주 작은 차이(대략 1e-6 수준)가 날 수 있으므로 테스트는 허용 오차를 둡니다.
- 추세 제거(detrend)는 엔진이 (프레임 수 × 프레임 수) 역행렬을 씁니다. 같은 식을 띠 행렬 풀이로 바꾸면 휴대폰에서 훨씬 빠르고 결과도 거의 같습니다.
- 최고점 찾기는 periodogram(nfft=16384)의 대역 안 최댓값입니다. 주파수 간격은 `freq_resolution_hz`(= fps / 16384)입니다.
