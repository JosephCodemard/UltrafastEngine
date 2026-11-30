# G9: a native Metal back-end (design note, 2026-11-30)

Work package G9 of [roadmap-internal.md](../roadmap-internal.md): run the single-precision device kernels on Apple GPUs through
Metal, so the engine keeps a GPU path on a Mac if Apple removes OpenCL. FP32 only, no NuGet package.

## Decisions

1. **No binding library.** The Objective-C runtime (`/usr/lib/libobjc.A.dylib`), Foundation and `Metal.framework` are loaded at
   run time with `NativeLib`, as the OpenCL and CUDA libraries are. Every message goes through `objc_msgSend` cast to a typed
   unmanaged function pointer, one cast per prototype. It is never called as a variadic function, because arm64 passes variadic
   arguments on the stack. No selector that returns a struct is used, so `objc_msgSend_stret` (x86_64) is never needed.
   `dispatchThreadgroups:threadsPerThreadgroup:` takes two `MTLSize` structs by value; the runtime marshals them as the
   platform ABI requires.
2. **One kernel source.** The MSL program is generated at run time from `Kernels.Header` + `Kernels.Body`
   (`MetalSource.cs`). This is the same text that OpenCL compiles with `-D UF_SINGLE`. The generator does three things:
   * It replaces the platform block of the header (the OpenCL / CUDA macros before the comment "One source, two programs")
     with a Metal block: `real` = float, `cplx` = `float2`, `G` = `device`, `LOC` = `threadgroup`, `SYNC` =
     `threadgroup_barrier`, and `GID`, `LID`, ... read from kernel attributes.
   * It resolves `#ifdef UF_SINGLE` and the other known conditionals, so no `double` reaches the Metal compiler.
   * It rewrites every kernel signature. Pointers get `[[buffer(i)]]` in parameter order. Scalars (all 4 bytes in the
     single program) are packed into one argument block at the next buffer index and shadowed by locals of the same name.

   A kernel cannot run out of argument slots: it needs the number of its pointers plus one, at most 31. No kernel is
   copied, so a kernel that G7 or a later WP adds to the single program reaches Metal without any change here.
3. **Arithmetic as in OpenCL.** The library is compiled with `mathMode = safe` and precise math functions (macOS 15 and
   later; `fastMathEnabled = NO` before that). Fast math would reassociate the Kahan sums and the error-free products of
   the compensated state (G1). The program starts with `#pragma METAL fp contract(off)`, the counterpart of OpenCL's
   `#pragma OPENCL FP_CONTRACT OFF` in the single program: without it, safe mode still fuses `a * b + c`. A first version
   without the pragma met the acceptance, but its energy error on the SPM plate was 1.6e-9 against OpenCL's 1.7e-11; with
   it Metal and OpenCL agree bit for bit on four of the five cases below. MSL has no `expm1`, so the Metal block defines
   one: the series to x^5 / 120 for |x| < 1/64, else Kahan's form `(u - 1) x / log u`, exact to a few ulp. The norm
   correction of the propagator (`uf_exp`) needs it.
4. **Streams.** One command queue per context. Each stream keeps one open command buffer with a serial compute encoder,
   so every dispatch sees the writes of the one before, as an in-order OpenCL queue does. `Copy` uses a blit encoder in
   the same command buffer. `Read`, `Write` and `Finish` commit the buffer and wait for it, check its status (an error
   becomes a `GpuException`, which falls the element back to the CPU), then copy through the shared memory of the buffer
   (`MTLResourceStorageModeShared`). Objects that a selector returns autoreleased are retained inside an autorelease pool
   that is popped at once, and released by hand, so worker threads leak nothing.
5. **Work groups.** The group size is the largest power of two up to 256 that every pipeline accepts
   (`maxTotalThreadsPerThreadgroup`; the reductions use local arrays of 256). It is 256 on the Apple M3. At most 1024 groups
   are launched. OpenCL on the same GPU uses 1280 (8 x 10 compute units x 16), but Metal does not report the number of
   GPU cores. This changes only the order of the partial sums, and on the G1 cases the step sequences were identical to
   those of OpenCL.
6. **Precision rule.** Metal devices are listed with `DoublePrecision = false`, `Usable = false`, and the back-end's
   `SingleOnly` is true. As for the Apple GPU through OpenCL (G2), a double or mixed run never uses them, also under `auto`,
   and the note says why. A single run uses them and says so. `GpuBackend` needed no change for this.
7. **Priority 5, below `opencl` (10).** Under `auto` with `precision: "single"` the Apple GPU is still reached through
   OpenCL first, so G1 and G2 behave as before. Metal takes over when OpenCL is missing. The two are equally fast on the
   M3 ([speed](../../reference/speed.md#single-precision-on-the-gpu)), so there is no reason yet to change the order. An
   explicit `"backend": "metal"` selects it.
8. **Fall-back.** On any OS other than macOS the back-end reports `Metal is available on macOS only` without loading
   libobjc. `ULTRAFAST_METAL=0` disables it, which is how the test checks the unavailable path on a Mac. With no device,
   `MTLCopyAllDevices` and `MTLCreateSystemDefaultDevice` return none and the back-end says so. In every case the elements
   run on the CPU with the reason in their notes.

## Scope

The whole single-precision program is translated, so Metal runs everything that the OpenCL back-end runs on an FP32-only
device with `precision: "single"`:

* 1-D envelope propagation with Kerr (scalar or vector, with the coherent coupling), Raman (scalar or vector with the
  anisotropic part), self-steepening, dispersion, loss and z-dependent beam area, with ERK4(3)-IP and RK4IP;
* 1-D χ(2) coupled waves (SHG, SFG / DFG / OPA, χ(3) SPM / XPM, QPM) without ionisation;
* the built-in Stockham FFT, contiguous and strided;
* since G7, spatial (radial, cartesian) envelope and χ(2) elements in single precision (`MetalTests.Metal_SpatialElements_*`).

It does not run what exists only in double precision, which an FP32-only OpenCL device cannot run either:

* rotational Raman, user-defined (`expression`, `twoPhotonAbsorption`, `kerr`) responses, ionisation, and the cubic Kerr
  anisotropy;
* χ(2) crystals with ionisation;
* `precision: "mixed"` (it needs the double program) and double;
* study ensembles (double only) and instrument read-outs (double only);
* vendor FFTs (there is no MPS / vDSP-on-GPU path; the built-in FFT is used).

## Acceptance

`MetalTests.Metal_G1Cases_EqualOpenClSinglePrecision_ToFp32Rounding`, on the Apple M3 on 2026-11-30, covers the four G1
cases and a vector Kerr + Raman plate with the fixed-step RK4IP stepper. On every case Metal took the same number of
steps as OpenCL and as the CPU in double precision. Metal equals OpenCL bit for bit on the 20-pass argon cell, the SPM
plate, the soliton and the vector plate. On BBO SHG they differ by 7.8e-9 in energy and 1.3e-8 in spectrum L1, against
7e-8 and 3e-7 for either one against double. The cause is most likely the float division in the χ(3) term of `uf_chi2`:
OpenCL C allows 2.5 ulp there, while Metal's safe mode does not. The test asserts equal accepted steps, and that Metal - OpenCL is at most 10 times OpenCL's own difference from double
precision (floor 1e-10) in energy and spectrum L1. The physics review found that an earlier criterion, scaled by Metal's own error
with a floor of 1e-7, could not catch the missing pragma; the new one does (1.6e-9 against 10 x 1.7e-11 on the SPM plate).
The pragma's use is checked: `MetalContext.MathOptions` must say `fp contract off` (self-test); a Metal compiler that refuses it gets
the program without it, and the self-test then fails. It does not assert bit equality, which could break with an OS update without any error in the engine. Metal also meets the G1
criteria against double on its own, and `Metal_BeerLambert_BothSteppers` gives the same exp(-αL) digits as OpenCL.
