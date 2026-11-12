"""정답을 아는 합성 영상 만들기 (정답지 스크립트와 C# 계산의 "가짜 신호" 시험용).

공개 사진(scikit-image의 astronaut, NASA 공공 저작물)의 얼굴 색을 HR 주기로, 얼굴 아래(가슴)를 RR 주기로 움직인다.
실제 사람 영상이 아니라 개인 정보가 없고, 결과가 정답(HR·RR)과 가까우면 계산 전체가 제대로 도는 것이다.

실행:  pip install scikit-image
       python make_synthetic_video.py <출력.mp4> <fps> <초> <HR> <RR>
예:    python make_synthetic_video.py syn60.mp4 60 30 72 15
"""
import sys
import cv2
import numpy as np
from skimage import data

out, fps, sec, hr_bpm, rr_bpm = sys.argv[1], float(sys.argv[2]), float(sys.argv[3]), float(sys.argv[4]), float(sys.argv[5])
img = cv2.cvtColor(data.astronaut(), cv2.COLOR_RGB2BGR)
img = cv2.resize(img, (720, 720), interpolation=cv2.INTER_CUBIC)
canvas = np.zeros((1280, 720, 3), np.uint8)          # 세로 영상(720x1280)처럼
canvas[100:820] = img
H, W = canvas.shape[:2]

g = cv2.equalizeHist(cv2.cvtColor(canvas, cv2.COLOR_BGR2GRAY))
cascade = cv2.CascadeClassifier(cv2.data.haarcascades + "haarcascade_frontalface_default.xml")
faces = cascade.detectMultiScale(g, 1.1, 2, minSize=(30, 30))
x, y, w, h = max(faces, key=lambda b: b[2] * b[3])
print("face", x, y, w, h)

rng = np.random.default_rng(7)
writer = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"mp4v"), fps, (W, H))
n = int(round(fps * sec))
for i in range(n):
    t = i / fps
    f = canvas.astype(np.float32)
    pulse = np.sin(2 * np.pi * hr_bpm / 60 * t)
    # 얼굴 색 변화 (실제 맥박처럼 초록이 가장 크게)
    f[y:y + h, x:x + w, 1] += 3.0 * pulse
    f[y:y + h, x:x + w, 2] += 1.5 * pulse
    f[y:y + h, x:x + w, 0] += 0.8 * pulse
    f += rng.normal(0, 0.6, f.shape).astype(np.float32)   # 약한 잡음
    frame = np.clip(f, 0, 255).astype(np.uint8)
    # 가슴(얼굴 아래) 위아래 움직임
    shift = 3.0 * np.sin(2 * np.pi * rr_bpm / 60 * t)
    top = y + h
    M = np.float32([[1, 0, 0], [0, 1, shift]])
    frame[top:] = cv2.warpAffine(frame[top:], M, (W, H - top), borderMode=cv2.BORDER_REPLICATE)
    writer.write(frame)
writer.release()
print("wrote", out, n, "frames")
