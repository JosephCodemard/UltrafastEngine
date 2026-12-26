# Gallery

This page shows what the examples draw: figures and animations of pulses, beams and systems, each linked to the example that makes it. It is generated from the `hero.png` and `animation.gif` files next to the example READMEs (`python docs/examples/make_all.py` redraws them), and each animation is at most 2.5 MB, each figure at most 300 kB.

## Plot styles

`ultrafast.plotting` has four plot styles, chosen with `use_style(name)` or `ULTRAFAST_PLOT_STYLE`: `ultrafast` (default, light), `ultrafast-dark`, `paper` (black ink, serif, inward ticks, a line style per series so that print in grey still reads) and `science` (the SciencePlots look, needs `pip install ultrafast-engine[paper]`). `paper` and `science` are close: both are serif with inward ticks and no grid, and they differ mainly in the series colours and line styles. The figures below use a different style in some examples: the style is named under each of them. See [system-schematics](examples/Branched/system-schematics/README.md).

![The same data panel drawn in the four plot styles: ultrafast, ultrafast-dark, paper and science](examples/Branched/system-schematics/styles/plot-styles.png)

*The same data panel in the four styles.*

![The Mach-Zehnder schematic drawn in the four plot styles](examples/Branched/system-schematics/hero.png)

*The same system schematic in the four styles.*

## Featured

### [4f correlator](examples/Computing/4f-correlator/README.md)

A scene of five letters on a clutter background and a matched filter for the letter T in the Fourier plane of a 4f system: one pass of light puts a peak at the centre of both T copies, and the engine's map agrees with the correlation theorem in numpy to the pixel.

![Figure of the example '4f correlator': A scene of five letters on a clutter background and a matched filter for the letter T in the Fourier plane of a 4f system: one pass of light puts a...](examples/Computing/4f-correlator/hero.png)

![Animation of the example '4f correlator': A scene of five letters on a clutter background and a matched filter for the letter T in the Fourier plane of a 4f system: one pass of light puts a...](examples/Computing/4f-correlator/animation.gif)

### [Focusing through a scatterer by wavefront shaping](examples/AdaptiveOptics/scatterer-focusing/README.md)

Wavefront shaping measures a scatterer's transmission matrix from intensities alone and turns speckle into a focus about 47 times brighter.

![Figure of the example 'Focusing through a scatterer by wavefront shaping': Wavefront shaping measures a scatterer's transmission matrix from intensities alone and turns speckle into a focus about 47 times brighter.](examples/AdaptiveOptics/scatterer-focusing/hero.png)

![Animation of the example 'Focusing through a scatterer by wavefront shaping': Wavefront shaping measures a scatterer's transmission matrix from intensities alone and turns speckle into a focus about 47 times brighter.](examples/AdaptiveOptics/scatterer-focusing/animation.gif)

### [Nonlinear pulse compression in a fibre](examples/Fibres/spm-compression/README.md)

Self-phase modulation in a normal-dispersion fibre and a compressor found from the peak power alone shorten a 300 fs pulse to 88 fs.

![Figure of the example 'Nonlinear pulse compression in a fibre': Self-phase modulation in a normal-dispersion fibre and a compressor found from the peak power alone shorten a 300 fs pulse to 88 fs.](examples/Fibres/spm-compression/hero.png)

![Animation of the example 'Nonlinear pulse compression in a fibre': Self-phase modulation in a normal-dispersion fibre and a compressor found from the peak power alone shorten a 300 fs pulse to 88 fs.](examples/Fibres/spm-compression/animation.gif)

*Plot style: `ultrafast-dark`.*

### [Deformable-mirror correction of an aberrated focus](examples/AdaptiveOptics/dm-correction/README.md)

A 10 x 10 deformable mirror, calibrated and run in a closed loop, restores the focus of a beam with defocus, astigmatism and coma (Strehl 0.32 to about 0.9).

![Figure of the example 'Deformable-mirror correction of an aberrated focus': A 10 x 10 deformable mirror, calibrated and run in a closed loop, restores the focus of a beam with defocus, astigmatism and coma (Strehl 0.32 to...](examples/AdaptiveOptics/dm-correction/hero.png)

![Animation of the example 'Deformable-mirror correction of an aberrated focus': A 10 x 10 deformable mirror, calibrated and run in a closed loop, restores the focus of a beam with defocus, astigmatism and coma (Strehl 0.32 to...](examples/AdaptiveOptics/dm-correction/animation.gif)

### [Build a digital twin: fit across conditions, predict, validate](examples/DigitalTwin/build-the-twin/README.md)

A digital twin fitted to spectra at five pulse energies recovers the hidden filter and nonlinear phase, predicts two held-out energies with credible bands, and flags a twin that only fits its training data.

![Figure of the example 'Build a digital twin: fit across conditions, predict, validate': A digital twin fitted to spectra at five pulse energies recovers the hidden filter and nonlinear phase, predicts two held-out energies with credible...](examples/DigitalTwin/build-the-twin/hero.png)

![Animation of the example 'Build a digital twin: fit across conditions, predict, validate': A digital twin fitted to spectra at five pulse energies recovers the hidden filter and nonlinear phase, predicts two held-out energies with credible...](examples/DigitalTwin/build-the-twin/animation.gif)

### [Raman self-frequency shift of solitons](examples/Fibres/raman-soliton-shift/README.md)

Raman scattering pushes fundamental solitons to the red at a rate proportional to T0^-4 (Gordon 1986); the engine reproduces the scaling.

![Figure of the example 'Raman self-frequency shift of solitons': Raman scattering pushes fundamental solitons to the red at a rate proportional to T0^-4 (Gordon 1986); the engine reproduces the scaling.](examples/Fibres/raman-soliton-shift/hero.png)

![Animation of the example 'Raman self-frequency shift of solitons': Raman scattering pushes fundamental solitons to the red at a rate proportional to T0^-4 (Gordon 1986); the engine reproduces the scaling.](examples/Fibres/raman-soliton-shift/animation.gif)

*Plot style: `paper`.*

## GettingStarted

### [The calculators: five design questions in one call each](examples/GettingStarted/calculators/README.md)

ultrafast.calc answers pulse, beam, nonlinear and crystal design questions in one call each; its B-integral for 5 mm of fused silica matches a full engine run to three digits.

![Figure of the example 'The calculators: five design questions in one call each': ultrafast.calc answers pulse, beam, nonlinear and crystal design questions in one call each; its B-integral for 5 mm of fused silica matches a full...](examples/GettingStarted/calculators/hero.png)

### [Your own n(t, I) in Python: a plasma response with memory](examples/GettingStarted/custom-index-python/README.md)

A toy free-carrier response written as a NumPy function, with the multiphoton absorption that creates it, is added to the Kerr effect of a 2 mm fused-silica plate: the spectral centroid moves from 802 nm to 800 nm (a blue shift), the rms width from 48.0 nm to 34.4 nm and the transmission from 0.994 to 0.689.

![Figure of the example 'Your own n(t, I) in Python: a plasma response with memory': A toy free-carrier response written as a NumPy function, with the multiphoton absorption that creates it, is added to the Kerr effect of a 2 mm...](examples/GettingStarted/custom-index-python/hero.png)

### [A nonlinear medium you define: n(x, y, z, t, I, F)](examples/GettingStarted/custom-nonlinear-medium/README.md)

A 10 mm doped-glass rod whose index is an expression of position, time, intensity and fluence gives B = 0.418 rad and a 351 um beam after 200 mm; the same medium written as a Python function agrees exactly, and an n2 gradient across the rod steers the beam by +3.4 um.

![Figure of the example 'A nonlinear medium you define: n(x, y, z, t, I, F)': A 10 mm doped-glass rod whose index is an expression of position, time, intensity and fluence gives B = 0.418 rad and a 351 um beam after 200 mm; the...](examples/GettingStarted/custom-nonlinear-medium/hero.png)

### [Python quick start](examples/GettingStarted/quickstart/README.md)

Build a system in Python, run it, read the results and scan a parameter: two 3 mm fused-silica plates take a 180 fs, 8 µJ pulse at 1030 nm to a B-integral of 1.14 rad, and its broadened spectrum compresses to 114 fs.

![Figure of the example 'Python quick start': Build a system in Python, run it, read the results and scan a parameter: two 3 mm fused-silica plates take a 180 fs, 8 µJ pulse at 1030 nm to a...](examples/GettingStarted/quickstart/hero.png)

### [A user element in Python: a programmable pulse shaper](examples/GettingStarted/user-element/README.md)

A Python callback registered as a user element pre-compensates 25 mm of SF11 plus 1 m of air (GDD 4711 fs^2, TOD 3111 fs^3): the 25 fs pulse that leaves the glass at 523 fs leaves it at 25.1 fs, and an added 40 nm window costs 22 % of the energy.

![Figure of the example 'A user element in Python: a programmable pulse shaper': A Python callback registered as a user element pre-compensates 25 mm of SF11 plus 1 m of air (GDD 4711 fs^2, TOD 3111 fs^3): the 25 fs pulse that...](examples/GettingStarted/user-element/hero.png)

## Components

### [A Brewster plate as a polariser](examples/Components/brewster-polariser/README.md)

A 20 mm glass plate (n = 1.5) cut at Brewster's angle passes p light with T = 1.000000 and s light with T = 0.72633 (Fresnel 0.72633), magnifies the beam in the plane of incidence by cos θ2 / cos θ1 = 1.4996, and gets B = 0.2702 rad (p) and 0.2303 rad (s) from the beam inside, equal to the closed form to 1e-5, where the entrance beam would give 0.4051 rad.

![Figure of the example 'A Brewster plate as a polariser': A 20 mm glass plate (n = 1.5) cut at Brewster's angle passes p light with T = 1.000000 and s light with T = 0.72633 (Fresnel 0.72633), magnifies the...](examples/Components/brewster-polariser/hero.png)

### [Optical components and beam tracking](examples/Components/components/README.md)

One beam line with the optical-component models: two off-axis mirrors make a 1.0 mm beam astigmatic (1.156 / 1.134 mm), a lens focuses it to 0.14 mm in a fused-silica plate, and the polarisation optics, Faraday rotator, wavefront error and chirped mirrors each read as worked out by hand (B = 0.46 rad, 20 % of the energy transmitted).

![Figure of the example 'Optical components and beam tracking': One beam line with the optical-component models: two off-axis mirrors make a 1.0 mm beam astigmatic (1.156 / 1.134 mm), a lens focuses it to 0.14 mm...](examples/Components/components/hero.png)

### [B across the aperture of a convex plate](examples/Components/lens-radial-b/README.md)

In the spatial model a plano-convex plate (R = 0.1 m, d = 0.2 mm, beam radius 3 mm) gives each radius its own glass thickness: the B-integral read from the local spectrum at r = 0.75, 1.5 and 2.25 mm is t(r) / d times that of a flat plate to 0.3 %, and the on-axis B equals the 1-D value (4.056 against 4.056 rad, 7e-5 apart).

![Figure of the example 'B across the aperture of a convex plate': In the spatial model a plano-convex plate (R = 0.1 m, d = 0.2 mm, beam radius 3 mm) gives each radius its own glass thickness: the B-integral read...](examples/Components/lens-radial-b/hero.png)

### [Polarisation, coatings and Fresnel losses](examples/Components/polarization-coatings/README.md)

A 30 degree linear pulse meets a 45 degree dielectric mirror, a Brewster window, a half-wave plate and a thin-film polariser; the s/p decomposition at every surface turns it slightly elliptical, rotates it towards x (azimuth 26.8 degrees) and leaves 91.7 % of the energy.

![Figure of the example 'Polarisation, coatings and Fresnel losses': A 30 degree linear pulse meets a 45 degree dielectric mirror, a Brewster window, a half-wave plate and a thin-film polariser; the s/p decomposition...](examples/Components/polarization-coatings/hero.png)

### [A thick lens from its radii](examples/Components/thick-lens/README.md)

A biconvex lens (n = 1.5, R = ±0.1 m, 10 mm thick) needs no focal length: the engine returns f = 101.695 mm, a back focal length of 98.305 mm and a rear principal plane 3.390 mm inside the back vertex, and a collimated beam focuses 98.305 mm behind the back vertex, where the lensmaker's equation says, not 101.695 mm behind it, where a thin lens of the same f puts it.

![Figure of the example 'A thick lens from its radii': A biconvex lens (n = 1.5, R = ±0.1 m, 10 mm thick) needs no focal length: the engine returns f = 101.695 mm, a back focal length of 98.305 mm and a...](examples/Components/thick-lens/hero.png)

## Diagnostics

### [Delayed light on the tail grid](examples/Diagnostics/delayed-light/README.md)

A 100 fs pulse crosses a fused-silica window and reflects from an HR mirror on a 12.7 mm substrate; the delayed light (a window ghost at +48.8 ps, a mirror echo at +124 ps and a coating pedestal within 5 ps) sits 52 to 59 dB below the peak and is carried on the tail grid while the nonlinear grid stays 4.3 ps long.

![Figure of the example 'Delayed light on the tail grid': A 100 fs pulse crosses a fused-silica window and reflects from an HR mirror on a 12.7 mm substrate; the delayed light (a window ghost at +48.8 ps, a...](examples/Diagnostics/delayed-light/hero.png)

### [A tour of every instrument](examples/Diagnostics/instrument-tour/README.md)

Every instrument kind is used once along one beam line: a 30 fs, 50 nJ pulse at 800 nm crosses a Kerr plate, air, chirped mirrors, a waveplate, a polariser and a parametric amplifier, and the readings agree with the numbers worked out by hand (an 8:1 interferometric autocorrelation, a Kerr-lens radius of curvature of 20.8 m, a 70-fold gain to 3.5 µJ).

![Figure of the example 'A tour of every instrument': Every instrument kind is used once along one beam line: a 30 fs, 50 nJ pulse at 800 nm crosses a Kerr plate, air, chirped mirrors, a waveplate, a...](examples/Diagnostics/instrument-tour/hero.png)

### [Measured data: compare, calibrate, predict](examples/Diagnostics/measured-data/README.md)

A few-cycle line is compared with four recordings (rms errors 0.9 to 5.5 % with our first guesses), its three uncertain numbers are fitted to all of them at once (chi² 12620 to 1606; chirp 460 ± 7 fs² against a true 450 fs²), and the fit predicts what instruments with no data would read, with error bars.

![Figure of the example 'Measured data: compare, calibrate, predict': A few-cycle line is compared with four recordings (rms errors 0.9 to 5.5 % with our first guesses), its three uncertain numbers are fitted to all of...](examples/Diagnostics/measured-data/hero.png)

## Fibres

### [Solitons in a fibre: shape-keeping and breathing](examples/Fibres/soliton-breathing/README.md)

An N = 1 soliton keeps its shape and an N = 3 soliton breathes and returns after exactly one soliton period z0 = (pi/2) L_D.

![Figure of the example 'Solitons in a fibre: shape-keeping and breathing': An N = 1 soliton keeps its shape and an N = 3 soliton breathes and returns after exactly one soliton period z0 = (pi/2) L_D.](examples/Fibres/soliton-breathing/hero.png)

![Animation of the example 'Solitons in a fibre: shape-keeping and breathing': An N = 1 soliton keeps its shape and an N = 3 soliton breathes and returns after exactly one soliton period z0 = (pi/2) L_D.](examples/Fibres/soliton-breathing/animation.gif)

*Plot style: `science`.*

## Nonlinear

### [Carrier-resolved propagation](examples/Nonlinear/carrier-resolved/README.md)

A 60 fs, 0.1 µJ pulse at 800 nm crosses 0.2 mm of fused silica whose index is modulated at 60 THz; the engine propagates the real optical field instead of the envelope, and the modulation puts sidebands about 45 and 50 dB below the peak near 689 nm and 952 nm.

![Figure of the example 'Carrier-resolved propagation': A 60 fs, 0.1 µJ pulse at 800 nm crosses 0.2 mm of fused silica whose index is modulated at 60 THz; the engine propagates the real optical field...](examples/Nonlinear/carrier-resolved/hero.png)

### [Air at a focus: rotational Raman, ionisation and pulse retrieval](examples/Nonlinear/filament/README.md)

A 0.4 mJ, 40 fs pulse at 800 nm focused (w0 = 100 µm) in the middle of 1 m of air gains B = 6.65 rad, loses 8.1 % of its energy to photo-ionisation and shifts its spectral centroid from 800 nm to 815 nm; a simulated SHG-FROG of the output retrieves a 50.0 fs pulse (50.9 fs simulated).

![Figure of the example 'Air at a focus: rotational Raman, ionisation and pulse retrieval': A 0.4 mJ, 40 fs pulse at 800 nm focused (w0 = 100 µm) in the middle of 1 m of air gains B = 6.65 rad, loses 8.1 % of its energy to photo-ionisation...](examples/Nonlinear/filament/hero.png)

### [Hybrid air-glass multipass cell](examples/Nonlinear/hybrid-air-glass-mpc/README.md)

A 250 fs, 6.5 µJ pulse crosses a 12-pass Herriott cell in air (mirrors R = 1 m, spacing 0.5 m, waist 0.38 mm) with a 1 mm fused-silica plate at the waist: the plate more than doubles the B-integral (0.342 rad against 0.155 rad), shortens the compressed pulse from 249.8 fs to 235.6 fs and, through 12 coherent AR ghosts, puts a post-pulse of -32.4 dB at +9.75 ps behind it.

![Figure of the example 'Hybrid air-glass multipass cell': A 250 fs, 6.5 µJ pulse crosses a 12-pass Herriott cell in air (mirrors R = 1 m, spacing 0.5 m, waist 0.38 mm) with a 1 mm fused-silica plate at the...](examples/Nonlinear/hybrid-air-glass-mpc/hero.png)

### [Mid-IR difference-frequency generation in MgO:PPLN](examples/Nonlinear/ppln-dfg/README.md)

A 1064 nm pump (1 µJ, 1 ps) and a 1550 nm signal (10 nJ) generate 212 nJ of 3.39 µm idler in 5 mm of periodically poled MgO:LiNbO3 (type 0, d33, QPM period 30.6 µm), with 67 % of the pump depleted.

![Figure of the example 'Mid-IR difference-frequency generation in MgO:PPLN': A 1064 nm pump (1 µJ, 1 ps) and a 1550 nm signal (10 nJ) generate 212 nJ of 3.39 µm idler in 5 mm of periodically poled MgO:LiNbO3 (type 0, d33, QPM...](examples/Nonlinear/ppln-dfg/hero.png)

### [Small-scale self-focusing in a 2-D plate](examples/Nonlinear/small-scale-self-focusing/README.md)

A 300 fs, 130 µJ pulse crosses 10 mm of fused silica in a flat-top beam of radius 0.3 mm at 96.5 times the critical power; 1 % seeded noise grows 3.13 times in the plate (B = 4.27 rad) and is not yet saturated.

![Figure of the example 'Small-scale self-focusing in a 2-D plate': A 300 fs, 130 µJ pulse crosses 10 mm of fused silica in a flat-top beam of radius 0.3 mm at 96.5 times the critical power; 1 % seeded noise grows...](examples/Nonlinear/small-scale-self-focusing/hero.png)

## LaserSystems

### [A four-grating compressor, grating by grating](examples/LaserSystems/four-grating-compressor/README.md)

A compressor written grating by grating (1200 lines/mm, 45°): the spatial chirp opens to 28.3 mm per 100 nm after the first pair and closes to zero after the second, and the total GDD of -1.547 ps² equals Treacy's formula for two pairs.

![Figure of the example 'A four-grating compressor, grating by grating': A compressor written grating by grating (1200 lines/mm, 45°): the spatial chirp opens to 28.3 mm per 100 nm after the first pair and closes to zero...](examples/LaserSystems/four-grating-compressor/hero.png)

### [A non-collinear OPA with the angle from the pump arm](examples/LaserSystems/noncollinear-opa/README.md)

A 1030 nm pulse is doubled in BBO, the 515 nm pump reaches a second BBO crystal through an arm tilted by 4° (2.42° inside the crystal, BBO's magic angle) and amplifies an 800 nm, 10 nJ seed to 14.1 µJ, with an idler of 7.8 µJ leaving at 11.3° and a Manley-Rowe residual of -2e-8.

![Figure of the example 'A non-collinear OPA with the angle from the pump arm': A 1030 nm pulse is doubled in BBO, the 515 nm pump reaches a second BBO crystal through an arm tilted by 4° (2.42° inside the crystal, BBO's magic...](examples/LaserSystems/noncollinear-opa/hero.png)

### [A complete Yb laser system: oscillator, stretcher, amplifier, compressor](examples/LaserSystems/yb-laser-system/README.md)

A SESAM mode-locked Yb:YAG oscillator (1.08 W, 886 fs) feeds a grating stretcher, an 8-pass Yb:YAG amplifier at 10 kHz and a compressor, and the system delivers 198 µJ in 1.09 ps, at the transform limit of the amplified spectrum.

![Figure of the example 'A complete Yb laser system: oscillator, stretcher, amplifier, compressor': A SESAM mode-locked Yb:YAG oscillator (1.08 W, 886 fs) feeds a grating stretcher, an 8-pass Yb:YAG amplifier at 10 kHz and a compressor, and the...](examples/LaserSystems/yb-laser-system/hero.png)

## Diffraction

### [Fringes from a tilted mirror](examples/Diffraction/tilt-fringes/README.md)

A Michelson interferometer on the command line, in a branched .ufs file: one arm is tilted by 2 mrad, carried profiles add point by point at the return, and straight fringes appear with a period of 515.0 µm against λ / angle = 515.0 µm.

![Figure of the example 'Fringes from a tilted mirror': A Michelson interferometer on the command line, in a branched .ufs file: one arm is tilted by 2 mrad, carried profiles add point by point at the...](examples/Diffraction/tilt-fringes/hero.png)

## Wavefronts

### [Position-dependent material properties](examples/Wavefronts/position-dependent-index/README.md)

A 5 mm fused-silica rod with a parabolic index profile is a thin lens of f = 0.2 m, and the engine focuses a 0.5 mm beam to 132 µm, within 1 % of the thin-lens 131 µm, whether the profile is an expression, a table or a Python function.

![Figure of the example 'Position-dependent material properties': A 5 mm fused-silica rod with a parabolic index profile is a thin lens of f = 0.2 m, and the engine focuses a 0.5 mm beam to 132 µm, within 1 % of the...](examples/Wavefronts/position-dependent-index/hero.png)

### [Spatially resolved gain and the thermal lens](examples/Wavefronts/spatial-gain-thermal-lens/README.md)

A 2 ps, 100 µJ pulse at 10 kHz crosses a 4 mm Yb:YAG rod end-pumped by 60 W: the heat load writes a thermal lens of f = 0.54 m into the wavefront, and the beam 0.4 m behind the rod has shrunk from 471 µm to 319 µm.

![Figure of the example 'Spatially resolved gain and the thermal lens': A 2 ps, 100 µJ pulse at 10 kHz crosses a 4 mm Yb:YAG rod end-pumped by 60 W: the heat load writes a thermal lens of f = 0.54 m into the wavefront,...](examples/Wavefronts/spatial-gain-thermal-lens/hero.png)

## Branched

### [A resonator and a partially coherent beam](examples/Branched/cavity-and-coherence/README.md)

A Fox-Li iteration finds the ABCD eigenmode of an apertured lens guide (radius 0.3877 mm against 0.3876 mm analytic, 0.003 % loss per round trip), and a Gaussian-Schell beam of M² = 2.5 is 1.9 times larger than a coherent one after a Rayleigh range (1.346 mm against 0.707 mm).

![Figure of the example 'A resonator and a partially coherent beam': A Fox-Li iteration finds the ABCD eigenmode of an apertured lens guide (radius 0.3877 mm against 0.3876 mm analytic, 0.003 % loss per round trip),...](examples/Branched/cavity-and-coherence/hero.png)

### [Drawing branched systems: schematics and plot styles](examples/Branched/system-schematics/README.md)

ultrafast.plotting draws a Mach-Zehnder and a resonator with a loop as deterministic schematics in four plot styles: default, dark, paper and science.

![Figure of the example 'Drawing branched systems: schematics and plot styles': ultrafast.plotting draws a Mach-Zehnder and a resonator with a loop as deterministic schematics in four plot styles: default, dark, paper and science.](examples/Branched/system-schematics/hero.png)

## Coatings

### [An AR-coated crystal and the beam inside its front face](examples/Coatings/ar-coated-crystal/README.md)

A 20 mm crystal (n = 1.8, n2 = 5e-20 m^2/W) behind a 50 µm waist gets B = 0.291 rad with MgF2 anti-reflection coatings and 0.268 rad bare, and 0.362 rad when its front face is curved (R = +0.02 m); all three equal the closed form for the beam inside the front face to 1e-4, while holding the entrance beam over the crystal would give 0.437 rad.

![Figure of the example 'An AR-coated crystal and the beam inside its front face': A 20 mm crystal (n = 1.8, n2 = 5e-20 m^2/W) behind a 50 µm waist gets B = 0.291 rad with MgF2 anti-reflection coatings and 0.268 rad bare, and 0.362...](examples/Coatings/ar-coated-crystal/hero.png)

### [A Bragg mirror and an anti-reflection coat](examples/Coatings/bragg-ar/README.md)

A 25-layer Ta2O5 / SiO2 quarter-wave mirror reflects R = 0.999721 and a single quarter wave of MgF2 takes a BK7 face from 4.09 % to 1.25 %, both equal to their closed forms, and a mirror followed by the coated window transmits 97.49 % in a run.

![Figure of the example 'A Bragg mirror and an anti-reflection coat': A 25-layer Ta2O5 / SiO2 quarter-wave mirror reflects R = 0.999721 and a single quarter wave of MgF2 takes a BK7 face from 4.09 % to 1.25 %, both...](examples/Coatings/bragg-ar/hero.png)

### [A voltage pulse over a three-layer capacitor stack](examples/Coatings/capacitor-stack-voltage/README.md)

A 50 V pulse over three electro-optic layers at the top of a dielectric mirror changes their indices by up to 1.3e-3 to 2.8e-3 while the pulse reflects; the reflected pulse gains a phase of 8.91 mrad at its peak and its spectrum shifts by -2.74e10 rad/s, and the core's Level 1.5, the coatings plugin's quasi-static Level 2 and its Maxwell Level 3 agree to 0.5 %.

![Figure of the example 'A voltage pulse over a three-layer capacitor stack': A 50 V pulse over three electro-optic layers at the top of a dielectric mirror changes their indices by up to 1.3e-3 to 2.8e-3 while the pulse...](examples/Coatings/capacitor-stack-voltage/hero.png)

### [A chirped mirror from design to nonlinear numbers](examples/Coatings/chirped-mirror-nonlinear/README.md)

A 60-layer double-chirped mirror gives 0.011 rad of B per bounce for a 300 fs, 40 uJ pulse (a quarter of the B of 1.3 m of air next to it), and the three levels of the nonlinear coating agree to 2 % there but not for a 30 fs pulse.

![Figure of the example 'A chirped mirror from design to nonlinear numbers': A 60-layer double-chirped mirror gives 0.011 rad of B per bounce for a 300 fs, 40 uJ pulse (a quarter of the B of 1.3 m of air next to it), and the...](examples/Coatings/chirped-mirror-nonlinear/hero.png)

### [Coatings in a nonlinear ellipse rotation line](examples/Coatings/coating-in-ner/README.md)

A 0.5 mm silica plate and ten bounces on a nonlinear mirror turn the ellipse of a 1 ps pulse (azimuth 45 degrees) to 39.287 degrees, as B sin(2 chi) / 3 predicts, and the coatings add 0.578 degrees to the 5.1 degrees of the plate.

![Figure of the example 'Coatings in a nonlinear ellipse rotation line': A 0.5 mm silica plate and ten bounces on a nonlinear mirror turn the ellipse of a 1 ps pulse (azimuth 45 degrees) to 39.287 degrees, as B sin(2 chi)...](examples/Coatings/coating-in-ner/hero.png)

### [The Kerr lens of a nonlinear coating](examples/Coatings/coating-kerr-lens/README.md)

A nonlinear coating (n2 Leff = 2.5e-23 m^3/W) on a carried Gaussian beam of 0.5 mm radius makes a Kerr lens of focal length k w^2 / (4 B0) = 1.274 m for B0 = 0.299 rad, equal to the engine's report to 5 digits, and the beam radius after one Rayleigh length (0.673 mm against 0.707 mm free) is that of a thin lens of 4 sqrt(2) f (0.671 mm), not of f (0.539 mm), as the moment theorem predicts.

![Figure of the example 'The Kerr lens of a nonlinear coating': A nonlinear coating (n2 Leff = 2.5e-23 m^3/W) on a carried Gaussian beam of 0.5 mm radius makes a Kerr lens of focal length k w^2 / (4 B0) = 1.274 m...](examples/Coatings/coating-kerr-lens/hero.png)

### [Reverse engineering a mirror: an ensemble of stacks and the spread of gamma_c](examples/Coatings/coatings-reverse-engineering/README.md)

From a mirror's reflectance and GDD curves, `fit_stack` returns 17 stacks that all fit; their layers differ from the hidden mirror by 15 nm rms, yet the hidden gamma_c lies within 0.8 standard deviations of their mean at every wavelength from 840 to 1000 nm.

![Figure of the example 'Reverse engineering a mirror: an ensemble of stacks and the spread of gamma_c': From a mirror's reflectance and GDD curves, `fit_stack` returns 17 stacks that all fit; their layers differ from the hidden mirror by 15 nm rms, yet...](examples/Coatings/coatings-reverse-engineering/hero.png)

### [A Gires-Tournois mirror](examples/Coatings/gires-tournois/README.md)

A Gires-Tournois mirror with a 0.2 top reflector swings its group delay by 164.8 fs, equal to the Airy formula to 0.1 % once the round trip includes the penetration into the reflectors (73.66 fs against 68.71 fs for the spacer alone), and four bounces stretch a 200 fs pulse to 307 fs, as r(omega)^4 computed in numpy does.

![Figure of the example 'A Gires-Tournois mirror': A Gires-Tournois mirror with a 0.2 top reflector swings its group delay by 164.8 fs, equal to the Airy formula to 0.1 % once the round trip includes...](examples/Coatings/gires-tournois/hero.png)

### [Manufacturing tolerances by Monte Carlo](examples/Coatings/monte-carlo-tolerance/README.md)

With 2 % thickness errors a single MgF2 layer on BK7 has R = 1.820 +- 0.094 % at 800 nm, equal to the Airy formula averaged by quadrature, and the delta method gives the same 0.094 % there but 0 at the 1030 nm quarter wave, where the true spread is 0.0042 %; near a Gires-Tournois resonance it is wrong by a factor of two.

![Figure of the example 'Manufacturing tolerances by Monte Carlo': With 2 % thickness errors a single MgF2 layer on BK7 has R = 1.820 +- 0.094 % at 800 nm, equal to the Airy formula averaged by quadrature, and the...](examples/Coatings/monte-carlo-tolerance/hero.png)

### [Nonlinear cavity mirrors: B and the three levels](examples/Coatings/nonlinear-mirror-mpc/README.md)

Ten bounces on a nonlinear 25-layer mirror at 1.6e14 W/m^2 give B = 1.451 mrad, equal to (2 pi / lambda) n2 Leff I0 summed with the mirror losses, and on one bounce Levels 1, 2 and 3 of the coating model agree to 0.1 % at 300 fs and to 5 % at 30 fs.

![Figure of the example 'Nonlinear cavity mirrors: B and the three levels': Ten bounces on a nonlinear 25-layer mirror at 1.6e14 W/m^2 give B = 1.451 mrad, equal to (2 pi / lambda) n2 Leff I0 summed with the mirror losses,...](examples/Coatings/nonlinear-mirror-mpc/hero.png)

### [Thermal effect of a mirror at high average power](examples/Coatings/thermal-mirror/README.md)

500 W on a mirror whose layers absorb 1.4e-4 of the light heats it by 20.8 K and bends it into a convex mirror of 93.6 m radius, equal to the half-space formulas, and the beam 10 m behind grows from 3.428 mm to 3.496 mm.

![Figure of the example 'Thermal effect of a mirror at high average power': 500 W on a mirror whose layers absorb 1.4e-4 of the light heats it by 20.8 K and bends it into a convex mirror of 93.6 m radius, equal to the...](examples/Coatings/thermal-mirror/hero.png)

## DigitalTwin

### [Which model of an unknown law should a twin use?](examples/DigitalTwin/dependence-models/README.md)

Five models of a saturating energy law are fitted to the same five training energies and judged only on two energies they were not fitted to: only the Chebyshev series passes both (chi² per point 1 and 1.1), and the validation report flags every other model.

![Figure of the example 'Which model of an unknown law should a twin use?': Five models of a saturating energy law are fitted to the same five training energies and judged only on two energies they were not fitted to: only...](examples/DigitalTwin/dependence-models/hero.png)

### [Explore the twin without beam time](examples/DigitalTwin/explore-the-twin/README.md)

A fitted twin answers what-if questions with credible bands, ranks the next measurement by information gain and follows a drifting filter with an ensemble Kalman filter.

![Figure of the example 'Explore the twin without beam time': A fitted twin answers what-if questions with credible bands, ranks the next measurement by information gain and follows a drifting filter with an...](examples/DigitalTwin/explore-the-twin/hero.png)

![Animation of the example 'Explore the twin without beam time': A fitted twin answers what-if questions with credible bands, ranks the next measurement by information gain and follows a drifting filter with an...](examples/DigitalTwin/explore-the-twin/animation.gif)

### [Transforms: fit what the design does not know, then reuse it](examples/DigitalTwin/transforms/README.md)

A transform element (residual dispersion, gain narrowing, post-pulse, ASE pedestal) is fitted to a spectrum, a d-scan, a cross-correlator trace and a power reading (chi² 93 000 to 4158; GDD 818 ± 35 fs² against a true 800 fs²), then the fitted line is run on a new seed and the measured output field is propagated back to the seed (105 fs and 0.998 mJ against 100 fs and 1 mJ).

![Figure of the example 'Transforms: fit what the design does not know, then reuse it': A transform element (residual dispersion, gain narrowing, post-pulse, ASE pedestal) is fitted to a spectrum, a d-scan, a cross-correlator trace and a...](examples/DigitalTwin/transforms/hero.png)

## AdaptiveOptics

### [An aberrated high-power beam: what a deformable mirror does for the nonlinear phase](examples/AdaptiveOptics/aberrated-high-power/README.md)

A deformable mirror removes the hot spots of an aberrated 2 GW beam and cuts the peak nonlinear phase in a Kerr plate from 1.55 to 0.70 rad.

![Figure of the example 'An aberrated high-power beam: what a deformable mirror does for the nonlinear phase': A deformable mirror removes the hot spots of an aberrated 2 GW beam and cuts the peak nonlinear phase in a Kerr plate from 1.55 to 0.70 rad.](examples/AdaptiveOptics/aberrated-high-power/hero.png)

### [Complex-field shaping with a phase-only SLM](examples/AdaptiveOptics/complex-field-slm/README.md)

A phase-only SLM with 256 grey levels delivers a target with amplitude and phase (a vortex, a pi-step): the overlap with the target is 0.997 and 0.984 with a Bolduc hologram and 1.000 with a double-phase hologram, against 0.809 and 0.689 when only the phase is written.

![Figure of the example 'Complex-field shaping with a phase-only SLM': A phase-only SLM with 256 grey levels delivers a target with amplitude and phase (a vortex, a pi-step): the overlap with the target is 0.997 and...](examples/AdaptiveOptics/complex-field-slm/hero.png)

### [The ao elements side by side](examples/AdaptiveOptics/component-gallery/README.md)

Each element of the `ao` plugin does one simple thing here (a poked actuator, a blazed grating, a programmed double pulse, a programmed chirp) and the result is compared with the number a textbook gives.

![Figure of the example 'The ao elements side by side': Each element of the `ao` plugin does one simple thing here (a poked actuator, a blazed grating, a programmed double pulse, a programmed chirp) and...](examples/AdaptiveOptics/component-gallery/hero.png)

### [Sensorless adaptive optics](examples/AdaptiveOptics/sensorless-correction/README.md)

With only the focal peak as a metric, modal search (36 camera exposures) and SPGD (240) improve a six-mode aberration from Strehl 0.39 to about 0.9.

![Figure of the example 'Sensorless adaptive optics': With only the focal peak as a metric, modal search (36 camera exposures) and SPGD (240) improve a six-mode aberration from Strehl 0.39 to about 0.9.](examples/AdaptiveOptics/sensorless-correction/hero.png)

![Animation of the example 'Sensorless adaptive optics': With only the focal peak as a metric, modal search (36 camera exposures) and SPGD (240) improve a six-mode aberration from Strehl 0.39 to about 0.9.](examples/AdaptiveOptics/sensorless-correction/animation.gif)

### [Beam shaping with a phase-only SLM](examples/AdaptiveOptics/slm-beam-shaping/README.md)

A phase-only SLM with 256 grey levels turns a Gaussian beam into a smiley, a square, a ring and a spot array (Gerchberg-Saxton holograms), up to a full 1920 x 1080 panel.

![Figure of the example 'Beam shaping with a phase-only SLM': A phase-only SLM with 256 grey levels turns a Gaussian beam into a smiley, a square, a ring and a spot array (Gerchberg-Saxton holograms), up to a...](examples/AdaptiveOptics/slm-beam-shaping/hero.png)

![Animation of the example 'Beam shaping with a phase-only SLM': A phase-only SLM with 256 grey levels turns a Gaussian beam into a smiley, a square, a ring and a spot array (Gerchberg-Saxton holograms), up to a...](examples/AdaptiveOptics/slm-beam-shaping/animation.gif)

### [Temporal pulse shaping](examples/AdaptiveOptics/temporal-shaping/README.md)

A spectral shaper and an AOPDF make double pulses and pulse trains, show the side pulses of pixel gaps, restore a narrowed spectrum and find an unknown chirp in a closed loop.

![Figure of the example 'Temporal pulse shaping': A spectral shaper and an AOPDF make double pulses and pulse trains, show the side pulses of pixel gaps, restore a narrowed spectrum and find an...](examples/AdaptiveOptics/temporal-shaping/hero.png)

![Animation of the example 'Temporal pulse shaping': A spectral shaper and an AOPDF make double pulses and pulse trains, show the side pulses of pixel gaps, restore a narrowed spectrum and find an...](examples/AdaptiveOptics/temporal-shaping/animation.gif)

### [Coherent tiled-aperture combining](examples/AdaptiveOptics/tiled-array/README.md)

Seven and 61 coherent beams combine to N times the peak; piston and delay errors cost what theory says, and SPGD locks the phases.

![Figure of the example 'Coherent tiled-aperture combining': Seven and 61 coherent beams combine to N times the peak; piston and delay errors cost what theory says, and SPGD locks the phases.](examples/AdaptiveOptics/tiled-array/hero.png)

![Animation of the example 'Coherent tiled-aperture combining': Seven and 61 coherent beams combine to N times the peak; piston and delay errors cost what theory says, and SPGD locks the phases.](examples/AdaptiveOptics/tiled-array/animation.gif)

## Computing

### [Matrix-vector multiplication by light](examples/Computing/matrix-vector/README.md)

y = A x by light: one lens is the DFT matrix and a 4f system is a circulant matrix, and the camera's |y|² agrees with |A x|² from numpy to a relative l2 error below 0.02 (lens) and 0.005 (4f).

![Figure of the example 'Matrix-vector multiplication by light': y = A x by light: one lens is the DFT matrix and a 4f system is a circulant matrix, and the camera's |y|² agrees with |A x|² from numpy to a relative...](examples/Computing/matrix-vector/hero.png)

![Animation of the example 'Matrix-vector multiplication by light': y = A x by light: one lens is the DFT matrix and a 4f system is a circulant matrix, and the camera's |y|² agrees with |A x|² from numpy to a relative...](examples/Computing/matrix-vector/animation.gif)

### [Optical convolution](examples/Computing/optical-convolution/README.md)

The 4f layout as a convolution engine: a Gaussian blur, an edge detector and a motion blur are each a filter in the Fourier plane, and the output intensity agrees with numpy's FFT, multiply, inverse FFT to a relative l2 error below 0.005.

![Figure of the example 'Optical convolution': The 4f layout as a convolution engine: a Gaussian blur, an edge detector and a motion blur are each a filter in the Fourier plane, and the output...](examples/Computing/optical-convolution/hero.png)

![Animation of the example 'Optical convolution': The 4f layout as a convolution engine: a Gaussian blur, an edge detector and a motion blur are each a filter in the Fourier plane, and the output...](examples/Computing/optical-convolution/animation.gif)

### [Parallelism and time](examples/Computing/parallelism-and-time/README.md)

The same Gaussian blur on N x N pixels for N from 64 to 1024, done by the engine, by numpy FFTs and by the time light needs (4 f / c, 0.43 ns to 6.83 ns): a direct digital convolution costs N⁴ multiply-accumulates, and the engine's wall time is the cost of simulating the light, not the physical time.

![Figure of the example 'Parallelism and time': The same Gaussian blur on N x N pixels for N from 64 to 1024, done by the engine, by numpy FFTs and by the time light needs (4 f / c, 0.43 ns to 6.83...](examples/Computing/parallelism-and-time/hero.png)

![Animation of the example 'Parallelism and time': The same Gaussian blur on N x N pixels for N from 64 to 1024, done by the engine, by numpy FFTs and by the time light needs (4 f / c, 0.43 ns to 6.83...](examples/Computing/parallelism-and-time/animation.gif)

## Interop

### [C++ example](examples/Interop/cpp/README.md)

Drive the engine from C or C++ through the C API (ultrafast.h): load a system and a run spec, register a C++ time-response callback and a progress callback, run, read the summary JSON and an array, and list or self-test the compute devices (CPU, CUDA, OpenCL).

![Figure of the example 'C++ example': Drive the engine from C or C++ through the C API (ultrafast.h): load a system and a run spec, register a C++ time-response callback and a progress...](examples/Interop/cpp/hero.png)

### [The OpticStudio workflow](examples/Interop/zemax-workflow/README.md)

Export an OpticStudio system to a system file, run it anywhere and re-export it without Zemax.

![Figure of the example 'The OpticStudio workflow': Export an OpticStudio system to a system file, run it anywhere and re-export it without Zemax.](examples/Interop/zemax-workflow/hero.png)
