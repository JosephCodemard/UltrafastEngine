# HANDOFF -- WP G4 (plasma term of Chi2Problem on the device)

Done: 1-D plasma on the device (Chi2PlasmaDeviceSpec in Chi2Problem.cs; kernels uf_chi2_plasma_rate / _scan / _add in Kernels.cs; Chi2Stepper;
GpuBackend FP32-only gate). Rates in closed form (MPI, Keldysh), no table. Tests GpuTests.Chi2Plasma_* (6 cases, ~1e-15 on PoCL) green.
Open: docs (gpu.md, ionization.md, CHANGELOG, history, testing.md, roadmap row), physics-reviewer, net48 build, full suite.
Spatial: not possible in G4 (spatial chi(2) is not on the device at all; G7) -- record as open.
