# Server load sweep (T78, AC-R2, AC-R3)

Server tick time, process memory (working set) and CPU on the arena test bed, two bots or one, the NPC wave from `-debug-wave`. Only the 10 s perf windows after the first match started count: tick p50 is their median, p95 their worst, CPU their mean (100 % = one core). The server and the clients share one machine.

Reproduce a point: `python Tools/smoke.py load-<players> --server-args "-debug-wave <NPCs>" --exe <dev|server>`; all of them: `python Tools/run_matrix.py --only load-sweep`, then `python Tools/perf_report.py`.

| Server | Players | NPCs | Tick p50 (ms) | Tick p95 (ms) | Memory (MB) | CPU (% of a core) | Windows |
|---|---|---|---|---|---|---|---|
| one exe (-server) | 1 | 0 | 0.189 | 0.372 | 191 | 23.0 | 5 |
| one exe (-server) | 1 | 10 | 0.228 | 0.420 | 191 | 24.2 | 5 |
| one exe (-server) | 1 | 20 | 0.276 | 0.576 | 192 | 25.0 | 5 |
| one exe (-server) | 1 | 40 | 0.374 | 0.976 | 192 | 24.2 | 5 |
| one exe (-server) | 1 | 80 | 0.552 | 1.210 | 192 | 26.1 | 5 |
| one exe (-server) | 2 | 0 | 0.181 | 0.365 | 188 | 26.3 | 5 |
| one exe (-server) | 2 | 10 | 0.215 | 0.417 | 191 | 27.4 | 5 |
| one exe (-server) | 2 | 20 | 0.250 | 0.637 | 191 | 26.9 | 5 |
| one exe (-server) | 2 | 40 | 0.271 | 0.569 | 191 | 26.9 | 5 |
| one exe (-server) | 2 | 80 | 0.338 | 1.027 | 192 | 28.3 | 5 |
| UNITY_SERVER build | 1 | 0 | 0.186 | 0.300 | 178 | 4.3 | 5 |
| UNITY_SERVER build | 1 | 10 | 0.222 | 0.414 | 177 | 4.7 | 5 |
| UNITY_SERVER build | 1 | 20 | 0.302 | 0.597 | 178 | 4.9 | 5 |
| UNITY_SERVER build | 1 | 40 | 0.397 | 0.727 | 178 | 5.1 | 5 |
| UNITY_SERVER build | 1 | 80 | 0.562 | 1.306 | 178 | 6.2 | 5 |
| UNITY_SERVER build | 2 | 0 | 0.186 | 0.338 | 177 | 5.1 | 5 |
| UNITY_SERVER build | 2 | 10 | 0.205 | 0.402 | 177 | 4.9 | 5 |
| UNITY_SERVER build | 2 | 20 | 0.241 | 0.483 | 177 | 5.4 | 5 |
| UNITY_SERVER build | 2 | 40 | 0.288 | 0.678 | 177 | 5.2 | 5 |
| UNITY_SERVER build | 2 | 80 | 0.330 | 0.928 | 178 | 5.7 | 5 |

![Tick time against load](tick_vs_load.png)

![Memory and CPU against load](memory_cpu_vs_load.png)
