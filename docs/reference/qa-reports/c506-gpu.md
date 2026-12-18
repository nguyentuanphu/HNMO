### i133 real-GPU benchmark — web client A `7b60dba72` vs B `87f83641a` (#508): **PASS**

RTX 3060 Ti (ANGLE D3D11, checked from the game's WebGL context in all 120 loads), Chromium 153 headed 1280×720, 30 randomized pairs, cold + warm, 4 Dec 16:15–16:57Z.

| Paired B−A median [95% CI] | Cold | Warm |
|---|---|---|
| readyMs | +968 [773, 1263] (3833 → 4889) | +526 [399, 590] (2473 → 2915) |
| Alt+Z → auto-play panel | −1150 (1396 → 236) | −1268 (1474 → 201) |
| first monster / glow drawn | −1179 / −1317 | −614 / −776 |
| first skill effect | +184 [171, 204] | +158 [147, 172] |
| long tasks 10 s after ready | 3 → 0 | 0 → 0 |

All guardrails pass (readyMs median/p95 ≤ +3000 ms, first gameplay ≤ +1000 ms), also without the disturbed pair 1 and split by pair order (22 BA / 8 AB). Notes: readyMs is a real ~0.5–1 s regression (inside the limit; A ran its own older bridge, so part may be bridge/relay); first skill effect consistently ~+170 ms. Raw CSV, runner and analysis are stored in the local QA archive (`gpu-bench`). i130 HOLD.
