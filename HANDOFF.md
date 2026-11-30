# HANDOFF -- WP H1 (HITRAN speed and repeated-path caching)

## Baseline (before H1), measured 2026-11-30

Machine: Apple M3 (8 cores: 4 performance + 4 efficiency), macOS, .NET 10.0.402, Release, net10.0.
Data: real HITRAN lines in ~/.ultrafast/hitran (H2O.csv 157 809 lines, CO2.csv 44 603 lines, 6500-14000 cm-1; 202 412 kept),
air 22 °C, 45 % humidity, 420 ppm CO2, cutoff 25 cm-1. Pulse 1030 nm, 100 fs, 1 µJ; grid tail 2 ns (main N = 512).

Command: `ULTRAFAST_HITRAN_BENCH=1 dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll HitranSpeedTests.Benchmark`

| case | time (s) | where it goes |
|---|---|---|
| build model (read + prepare) | 0.25 | file read 0.17 |
| line sum N = 4096 (10 ps) | 0.13 | |
| line sum N = 262144 (2 ns tail) | 3.2-3.5 | serial loop over lines x points |
| run, one 10 m gap, tail 2 ns | 3.7 | 1 tail-grid sum 3.2 s; ~400 tiny probes (GD/GDD stencils, 4-7 points) 0.2 s |
| same run again (new model) | 3.7-4.1 | nothing reused across model instances |
| run, 20 x 0.5 m gaps, environment air | 10.1-10.6 | 1 tail sum; ~8000 tiny probes = ~6 s (each loops all 202k lines with 2 binary searches) |
| run, 20 x 0.5 m gaps, each its own air | 74.5-80.6 | 20 tail sums (one per gap instance) 72 s; file read 2 s |

Grid build negligible; Kramers-Kronig costs nothing (one complex w(z) gives both parts).

## Plan / state

Plan (all in plugins/hitran; Compiler.cs not touched): bin-major line sum (binary search on sorted centres, same summation order
= bitwise equal to HEAD), Parallel.For over bin chunks; static two-level cache (prepared lines keyed by file identity + state;
results keyed by lines + cutoff + full omega, verified on hit, LRU byte bound, Lazy per key); small probes bypass the cache.
GPU: open (plugins/gpu is G5's lane). Profiling counters ProfHits etc. in GasLines.cs are temporary.
