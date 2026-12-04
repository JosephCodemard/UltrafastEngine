"""Nonlinear ellipse rotation (NER): closed-form transmission of a quarter-wave plate, a Kerr medium, a second plate and a polariser (pure NumPy, no engine).

>>> from ultrafast.calc import ner
>>> ner.transmission(0.3, qwp1_deg=40.0, qwp2_deg=40.0)                       # instantaneous power transmission at a local B of 0.3 rad
>>> ner.efficiency(0.3, qwp1_deg=40.0, qwp2_deg=40.0, pulse="gaussian", beam="gaussian")   # energy transmitted by a Gaussian pulse and beam
>>> ner.low_b_coefficients(qwp1_deg=40.0, qwp2_deg=40.0)                      # T = t0 + t1 B + t2 B^2 + ...

Model (the one the engine solves for an instantaneous, dispersionless Kerr medium, Maker, Terhune and Savage 1964). A wave
plate at ``qwp1_deg`` turns the input (linear at ``input_angle_deg``) into an ellipse. In the circular basis the two components keep their
powers p+ and p- (fractions of the total) in the medium and acquire the phases phi+- = B (2/3 p+- + 4/3 p-+), where B is the B-integral
of *linear* light of the same intensity (B = k0 n2 I L). Their phase difference is B (p- - p+) 2/3 = -(2/3) B sin 2chi, an ellipse rotation of
B sin(2 chi) / 3 (chi the ellipse angle, tan chi the ellipticity): the same rotation as in :doc:`the nonlinear reference <nonlinear>`.
The second plate (``qwp2_deg``) and a polariser at ``polarizer_deg`` follow. The transmission is exact for every B, no expansion:
T = |v+ exp(i phi+) + v- exp(i phi-)|^2 with v+- the amplitude each circular component leaves behind the polariser.

Conventions. Angles are those of the system file (``axisDeg``: fast axis from x, counter-clockwise); a plate is the engine's
dispersionless design model, Jones matrix R(theta) diag(exp(-i G/2), exp(+i G/2)) R(-theta) with G = 2 pi retardance. The medium's phase is
exp(+i phi) (``kerr_sign=+1``), which is the engine's sign; flipping it mirrors the handedness of the plates. Energy-weighted averages: a
pulse of intensity profile f(t) and a beam of profile s(r) carry energy ~ f s, so the energy transmitted is
``sum(T(B f s) f s) / sum(f s)``. For a Gaussian beam the weight s dA is uniform in s from 0 to 1, which makes the beam average a plain
integral; for a Gaussian pulse (FWHM) the weight is exp(-u^2) du. In the 1-D model of the engine the beam has no profile (``beam="flat"``).
Limits: the polariser leaks 1 / ``extinction_ratio`` of the blocked power; Raman, dispersion, self-steepening and Kerr lensing are not
in the formulas (they are what the engine adds). Bad arguments raise ``ValueError``.
"""
from __future__ import annotations

import math
from typing import Any, Dict, Tuple

import numpy as np

KERR_SIGN = 1.0                 # phase of the medium is exp(+i KERR_SIGN phi); fixed by comparing with the engine (NerStudyTests / test_ner.py)
_SQRT_HALF = math.sqrt(0.5)


def _rot(theta: float) -> np.ndarray:
    c, s = math.cos(theta), math.sin(theta)
    return np.array([[c, -s], [s, c]], dtype=complex)


def _plate(axis_deg: float, retardance_waves: float) -> np.ndarray:
    g = 2 * math.pi * retardance_waves
    r = _rot(math.radians(axis_deg))
    return r @ np.diag([np.exp(-0.5j * g), np.exp(0.5j * g)]) @ r.conj().T


def _polariser(axis_deg: float, extinction_ratio: float) -> np.ndarray:
    leak = 0.0 if math.isinf(extinction_ratio) else math.sqrt(1.0 / extinction_ratio)
    r = _rot(math.radians(axis_deg))
    return r @ np.diag([1.0, leak]).astype(complex) @ r.conj().T


_CIRC = (np.array([1.0, 1.0j]) * _SQRT_HALF, np.array([1.0, -1.0j]) * _SQRT_HALF)


def _setup(qwp1_deg: float, qwp2_deg: float, input_angle_deg: float, polarizer_deg: float, extinction_ratio: float,
           retardance1_waves: float, retardance2_waves: float) -> Tuple[np.ndarray, np.ndarray]:
    """Amplitude vectors v+- behind the polariser and the Kerr phase coefficients d+- (phi = B d)."""
    for name, val in (("qwp1_deg", qwp1_deg), ("qwp2_deg", qwp2_deg), ("input_angle_deg", input_angle_deg), ("polarizer_deg", polarizer_deg),
                    ("retardance1_waves", retardance1_waves), ("retardance2_waves", retardance2_waves)):
        if not math.isfinite(float(val)):
            raise ValueError(f"{name} must be finite (got {val!r})")
    if not (float(extinction_ratio) >= 1.0):
        raise ValueError(f"extinction_ratio must be at least 1 (got {extinction_ratio!r})")
    e0 = np.array([math.cos(math.radians(input_angle_deg)), math.sin(math.radians(input_angle_deg))], dtype=complex)
    e1 = _plate(qwp1_deg, retardance1_waves) @ e0
    back = _polariser(polarizer_deg, float(extinction_ratio)) @ _plate(qwp2_deg, retardance2_waves)
    amp = [complex(np.vdot(c, e1)) for c in _CIRC]                  # circular amplitudes
    pw = [abs(a) ** 2 for a in amp]
    v = np.array([back @ (_CIRC[k] * amp[k]) for k in range(2)])      # shape (2, 2): component, polariser output
    d = np.array([KERR_SIGN * (2.0 / 3.0 * pw[0] + 4.0 / 3.0 * pw[1]), KERR_SIGN * (2.0 / 3.0 * pw[1] + 4.0 / 3.0 * pw[0])])
    return v, d


def ellipticity(qwp1_deg: float, *, input_angle_deg: float = 0.0, retardance_waves: float = 0.25) -> float:
    """Ellipticity tan(chi) (minor over major axis, 0 for linear, 1 for circular light) behind the first plate."""
    e0 = np.array([math.cos(math.radians(input_angle_deg)), math.sin(math.radians(input_angle_deg))], dtype=complex)
    e1 = _plate(qwp1_deg, retardance_waves) @ e0
    p = [abs(complex(np.vdot(c, e1))) ** 2 for c in _CIRC]
    s3 = p[0] - p[1]                                               # |s3| = sin 2chi for unit power
    chi = 0.5 * math.asin(max(-1.0, min(1.0, s3)))
    return abs(math.tan(chi))


def transmission(b_linear_rad: Any, *, qwp1_deg: float, qwp2_deg: float, input_angle_deg: float = 0.0, polarizer_deg: float = 0.0,
                 extinction_ratio: float = math.inf, retardance1_waves: float = 0.25, retardance2_waves: float = 0.25) -> Any:
    """Power transmission of plate, Kerr medium, plate and polariser for a local linear-light B-integral ``b_linear_rad`` (rad; a float or an array).

    The result is the fraction of the input power behind the polariser; it is exact for any B in the instantaneous Kerr model (no expansion).
    ``extinction_ratio`` (default infinite) is the polariser's power extinction ratio."""
    v, d = _setup(qwp1_deg, qwp2_deg, input_angle_deg, polarizer_deg, extinction_ratio, retardance1_waves, retardance2_waves)
    b = np.asarray(b_linear_rad, dtype=float)[..., None]
    amp = v[0] * np.exp(1j * b * d[0]) + v[1] * np.exp(1j * b * d[1])
    t = np.sum(np.abs(amp) ** 2, axis=-1)
    return float(t) if np.ndim(t) == 0 else t


def low_b_coefficients(*, qwp1_deg: float, qwp2_deg: float, input_angle_deg: float = 0.0, polarizer_deg: float = 0.0,
                       extinction_ratio: float = math.inf, retardance1_waves: float = 0.25, retardance2_waves: float = 0.25) -> Dict[str, float]:
    """Taylor coefficients ``t0``, ``t1``, ``t2`` of the local transmission, T = t0 + t1 B + t2 B^2 + ... (B in rad), from the Jones algebra.

    ``t0`` is the linear transmission of the two plates and the polariser; ``t1`` vanishes at a crossed setting, where the leading
    term is ``t2 B^2`` (the NER signal grows with the square of the intensity)."""
    v, d = _setup(qwp1_deg, qwp2_deg, input_angle_deg, polarizer_deg, extinction_ratio, retardance1_waves, retardance2_waves)
    v0 = v[0] + v[1]
    v1 = 1j * (d[0] * v[0] + d[1] * v[1])
    v2 = -0.5 * (d[0] ** 2 * v[0] + d[1] ** 2 * v[1])
    t0 = float(np.vdot(v0, v0).real)
    t1 = float(2 * np.vdot(v0, v1).real)
    t2 = float(np.vdot(v1, v1).real + 2 * np.vdot(v0, v2).real)
    return {"t0": t0, "t1": t1, "t2": t2}


def _check_profiles(pulse: str, beam: str) -> None:
    if pulse not in ("gaussian", "sech2"):
        raise ValueError(f'pulse must be "gaussian" or "sech2" (got {pulse!r})')
    if beam not in ("gaussian", "flat"):
        raise ValueError(f'beam must be "gaussian" (radial Gaussian profile) or "flat" (no profile, the 1-D model) (got {beam!r})')


def moment(order: int, *, pulse: str = "gaussian", beam: str = "gaussian") -> float:
    """Energy-weighted mean of f^order (f the intensity relative to its peak) over pulse and beam: sum(f^(order+1)) / sum(f).

    ``order`` 1 gives the familiar 1/sqrt(2) (Gaussian pulse) times 1/2 (Gaussian beam); ``order`` 0 gives 1."""
    _check_profiles(pulse, beam)
    if int(order) != order or order < 0:
        raise ValueError(f"order must be a non-negative integer (got {order!r})")
    k = int(order)
    if pulse == "gaussian":
        tm = 1.0 / math.sqrt(k + 1)
    else:                                                          # int sech^(2m) du = sqrt(pi) Gamma(m) / Gamma(m + 1/2)
        g = lambda m: math.sqrt(math.pi) * math.gamma(m) / math.gamma(m + 0.5)
        tm = g(k + 1) / g(1)
    sm = 1.0 / (k + 1) if beam == "gaussian" else 1.0
    return tm * sm


def efficiency(b_peak_linear_rad: float, *, qwp1_deg: float, qwp2_deg: float, pulse: str = "gaussian", beam: str = "gaussian",
               input_angle_deg: float = 0.0, polarizer_deg: float = 0.0, extinction_ratio: float = math.inf,
               retardance1_waves: float = 0.25, retardance2_waves: float = 0.25, points: int = 801) -> float:
    """Fraction of the pulse energy behind the polariser: the transmission averaged over the pulse and the beam with the energy as weight.

    ``b_peak_linear_rad`` is the peak (on-axis, at the pulse maximum) B-integral of linear light of the same energy.
    ``pulse``: "gaussian" or "sech2" in time (intensity profile); ``beam``: "gaussian" (radial profile, the radial model of the engine)
    or "flat" (the 1-D model: one intensity per time slice). The average is a quadrature of the exact transmission (Gauss-Legendre in the
    beam variable s = I / I0, ``points`` samples in time)."""
    _check_profiles(pulse, beam)
    b0 = float(b_peak_linear_rad)
    if not math.isfinite(b0) or b0 < 0:
        raise ValueError(f"b_peak_linear_rad must be a non-negative finite number (got {b_peak_linear_rad!r})")
    kw = dict(qwp1_deg=qwp1_deg, qwp2_deg=qwp2_deg, input_angle_deg=input_angle_deg, polarizer_deg=polarizer_deg,
              extinction_ratio=extinction_ratio, retardance1_waves=retardance1_waves, retardance2_waves=retardance2_waves)
    half_range = 6.0 if pulse == "gaussian" else 18.0
    u = np.linspace(-half_range, half_range, max(101, int(points)))
    ft = np.exp(-u ** 2) if pulse == "gaussian" else 1.0 / np.cosh(u) ** 2
    if beam == "gaussian":
        xs, ws = np.polynomial.legendre.leggauss(48)
        s = 0.5 * (xs + 1.0)
        ws = 0.5 * ws
    else:
        s = np.array([1.0])
        ws = np.array([1.0])
    f = ft[:, None] * s[None, :]                                   # intensity relative to the peak
    t = transmission(b0 * f, **kw)
    # energy weight f_t(t) s dA = f_t(t) ds for a Gaussian beam (dA ~ ds / s); for the flat 1-D beam s = 1
    wgt = ft[:, None] * ws[None, :]
    du = float(u[1] - u[0])                                         # trapezoid rule on the uniform time grid (the weights vanish at both ends)
    return float(((t * wgt).sum() * du) / (wgt.sum() * du))


def low_b_efficiency(b_peak_linear_rad: float, *, qwp1_deg: float, qwp2_deg: float, pulse: str = "gaussian", beam: str = "gaussian",
                     input_angle_deg: float = 0.0, polarizer_deg: float = 0.0, extinction_ratio: float = math.inf,
                     retardance1_waves: float = 0.25, retardance2_waves: float = 0.25) -> float:
    """Low-B limit of :func:`efficiency`: t0 + t1 B m1 + t2 B^2 m2 with the closed-form moments of :func:`moment`.

    For a Gaussian pulse and beam m1 = 1/(sqrt(2) 2), m2 = 1/(sqrt(3) 3); the series is accurate while B (the peak) is well below 1."""
    c = low_b_coefficients(qwp1_deg=qwp1_deg, qwp2_deg=qwp2_deg, input_angle_deg=input_angle_deg, polarizer_deg=polarizer_deg,
                           extinction_ratio=extinction_ratio, retardance1_waves=retardance1_waves, retardance2_waves=retardance2_waves)
    b = float(b_peak_linear_rad)
    return c["t0"] + c["t1"] * b * moment(1, pulse=pulse, beam=beam) + c["t2"] * b * b * moment(2, pulse=pulse, beam=beam)


__all__ = ["ellipticity", "transmission", "low_b_coefficients", "moment", "efficiency", "low_b_efficiency", "KERR_SIGN"]
