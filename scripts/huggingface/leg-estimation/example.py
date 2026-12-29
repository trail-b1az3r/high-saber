# pip install numpy safetensors && python example.py
import numpy as np

from legs import LegEstimator

# Somebody of 1.7 m who goes half a metre to the right after 2 seconds
t = np.arange(0, 5, 1 / 60)
x = np.clip(t - 2, 0, 0.5)
at = lambda right, up, ahead: np.stack([x + right, np.full_like(t, up), np.full_like(t, ahead)], axis=1)
body = LegEstimator()(head=at(0, 1.7, 0), turn=np.tile([0, 0, 0, 1.0], (len(t), 1)), left=at(-0.25, 1.2, 0.35), right=at(0.25, 1.2, 0.35))
for i in range(0, len(t), 30):
    print(f"{t[i]:.1f}  hips {body['hips'][i].round(3)}  left foot {body['left_foot'][i].round(3)}  right foot {body['right_foot'][i].round(3)}")
