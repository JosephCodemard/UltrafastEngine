# HANDOFF -- WP G7 (in progress)

Done (committed): spatial chi(2) on the device (Chi2DeviceSpec M/Spatial/Matrix/Scale/Nx/Ny; Chi2Stepper spatial path through
DeviceTransverse in SpatialStepper.cs); spatial plasma (area 1, uf_chi2_plasma_scan row-parallel with per-row peaks); spatial kernels
in both programs (uf_rowscale, uf_matmul with Kahan in single, uf_sp_raman_*, uf_sp_kerr, uf_rowpeak); SpatialStepper mixed / single.
Tests in GpuTests: Chi2Spatial_*, Chi2Plasma_SpatialCrystals_*, SpatialReducedPrecision_*, SpatialRotationalGas_*.

Left: run SpatialReducedPrecision (Apple GPU + PoCL), full suite, docs (gpu.md, speed.md, testing.md, PROJECT_STATUS), CHANGELOG,
history "## Stage XX -- WP G7", roadmap row done, physics-reviewer, delete this file.
