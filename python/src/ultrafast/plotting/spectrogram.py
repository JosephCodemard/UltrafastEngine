"""Time-wavelength-intensity views of a run: a 3-D spectrogram surface and an animation through the system.

    from ultrafast import plotting as up
    up.spectrogram_3d(result, at="output")                 # surface over (time, wavelength) with a heat-map floor
    up.animate_evolution(result, "evolution.gif")           # spectrum and pulse after every element, input to output

``spectrogram(field, at, kind="gate" | "wigner" | "frog")`` returns the data (time, wavelength, intensity) of a Gaussian-gate short-time transform,
the Wigner distribution or the SHG-FROG trace of the pulse envelope at ``at`` = ``"input"``, ``"output"`` or a probe id (or of a ``(t_s, envelope,
carrier_wavelength_m)`` field). The gate is ``"auto"``: its FWHM is sqrt(transform-limit FWHM x pulse FWHM). The marginal over time reproduces the
spectrum and the marginal over wavelength the pulse (tests compare both); the wavelength axis ascends and ``chirp_from_spectrogram`` reads the tilt as GDD. The envelope convention is the engine's, exp(-i omega t): an up-chirp (positive GDD)
rises in frequency with time, so its ridge runs from long to short wavelength. ``input`` and ``output`` use the stored complex spectral
envelope; a probe stores the spectrum and the spectral phase of the x envelope, from which the envelope is rebuilt on an even frequency grid.

``animate_evolution`` reuses :func:`ultrafast.plotting.animate.animate` (Pillow GIF; MP4 when ffmpeg is installed): one frame per probe, element by
element, with fixed axes so the changes are visible; run the system with ``probes="all"`` (the default).

Main functions: spectrogram(field, at, kind=...) -> dict, chirp_from_spectrogram(d) -> dict, spectrogram_map / spectrogram_3d / evolution_stills(res, ...) -> Figure,
animate_evolution(res, path, layout="classic" | "full") -> dict.
"""
from __future__ import annotations

import warnings
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Union

import numpy as np

from .data import _has, load
from .style import C, _Style, _cmap, _db, _figure, _note, _plt, _si, _theme, fmt


def _prefix(at: str) -> str:
    return at if at in ("input", "output") else f"probe_{at}"


def _envelope(res, at: str):
    """Complex time envelope a(t) (engine convention exp(-i omega t)) and its time axis at a location."""
    pre = _prefix(at)
    if _has(res, f"{pre}_ax_re"):
        spec = np.asarray(res[f"{pre}_ax_re"], float) + 1j * np.asarray(res[f"{pre}_ax_im"], float)
        a = np.fft.fftshift(np.fft.fft(np.fft.ifftshift(spec)))                # documented in docs/reference/results.md
        t = np.asarray(res[f"{pre}_time_s"], float)
        return t, a
    if all(_has(res, f"{pre}_{k}") for k in ("spectrum", "phase_x_rad", "wavelength_m")):
        # a probe stores the spectrum and the spectral phase (arg of the x envelope) on a wavelength axis: rebuild A(omega) on an even
        # frequency grid and transform. The time axis is centred on t = 0 of the transform; a group delay in the stored phase moves the pulse off centre.
        lam, sp, ph = (np.asarray(res[f"{pre}_{k}"], float) for k in ("wavelength_m", "spectrum", "phase_x_rad"))
        ok = np.isfinite(lam) & (lam > 0) & np.isfinite(sp) & np.isfinite(ph)
        om = 2 * np.pi * C / lam[ok]
        o = np.argsort(om)
        om, sp, ph = om[o], sp[ok][o], np.unwrap(ph[ok][o])
        n = 4096
        grid = np.linspace(om[0], om[-1], n)
        A = np.sqrt(np.maximum(np.interp(grid, om, sp), 0)) * np.exp(1j * np.interp(grid, om, ph))
        dt = 2 * np.pi / (n * (grid[1] - grid[0]))
        return (np.arange(n) - n // 2) * dt, np.fft.fftshift(np.fft.fft(np.fft.ifftshift(A)))
    raise ValueError(f"no time-domain data at '{at}': use 'input', 'output' or a probe id (probes: {res.summary.get('probes', [])})")


def _carrier_wavelength(res, at: str, t: np.ndarray) -> float:
    pre = _prefix(at)
    lam, s = np.asarray(res[f"{pre}_wavelength_m"], float), np.asarray(res[f"{pre}_spectrum"], float)
    ok = np.isfinite(lam) & (lam > 0) & np.isfinite(s) & (s > 0)
    return float(np.sum(lam[ok] * s[ok]) / np.sum(s[ok]))


_FWHM = 2.0 * np.sqrt(2.0 * np.log(2.0))               # FWHM / rms of a Gaussian
KINDS = ("gate", "wigner", "frog")


def _field_arrays(field, at: str):
    """``(t_s, envelope, carrier_wavelength_m, result_or_None)`` from a run result (location ``at``) or a ``(t_s, envelope, carrier_wavelength_m)`` tuple."""
    if isinstance(field, (tuple, list)) and len(field) == 3 and not isinstance(field, str):
        t, a, lam0 = np.asarray(field[0], float), np.asarray(field[1], complex), float(field[2])
        if t.ndim != 1 or t.shape != a.shape or t.size < 8:
            raise ValueError("a field is (t_s, envelope, carrier_wavelength_m): two 1-D arrays of the same length (>= 8) and a wavelength")
        if not np.allclose(np.diff(t), t[1] - t[0], rtol=1e-6, atol=0) or t[1] <= t[0]:
            raise ValueError("the time axis of a field must be evenly spaced and increasing")
        return t, a, lam0, None
    res = load(field)
    t, a = _envelope(res, at)
    return t, a, _carrier_wavelength(res, at, t), res


def _baseband(t0: float, dt: float, a: np.ndarray, f_lo: float, f_hi: float, n_min: int):
    """Keep the spectral band [f_lo, f_hi] of the envelope, move it to the centre and resample on a finer grid (>= 4 samples per bandwidth and
    >= ``n_min`` points). Returns ``(t, b, f_c, W)``: the time axis, the baseband envelope (``a = b exp(-2 pi i f_c t)``), the centre and width of the band."""
    n = a.size
    A = np.fft.fftshift(np.fft.ifft(a))                         # A(f) = sum a exp(+2 pi i f t): ascending frequency offsets
    f = np.fft.fftshift(np.fft.fftfreq(n, dt))
    sel = np.nonzero((f >= f_lo) & (f <= f_hi))[0]
    if sel.size < 4:
        sel = np.arange(max(0, n // 2 - 2), min(n, n // 2 + 2))
    K = sel.size
    N = int(max(4 * K, n_min, 8))
    N = min(N, 1 << 17)
    X = np.zeros(N, complex)
    X[(np.arange(K) - K // 2) % N] = A[sel]
    b = np.fft.fft(X)                                            # sum_j A_j exp(-2 pi i g_j t): the sign of the envelope convention
    dtp = n * dt / N
    return t0 + np.arange(N) * dtp, b, float(f[sel][K // 2]), K / (n * dt)


def _gate_fwhm_auto(t: np.ndarray, a: np.ndarray) -> float:
    """sqrt(transform-limited FWHM x pulse FWHM) from the rms widths of the pulse and of its spectrum (Gaussian relation)."""
    dt = float(t[1] - t[0])
    p = np.abs(a) ** 2
    w = p / p.sum()
    st = float(np.sqrt(np.sum(w * (t - np.sum(w * t)) ** 2)))
    ps = np.abs(np.fft.fftshift(np.fft.ifft(a))) ** 2
    f = np.fft.fftshift(np.fft.fftfreq(a.size, dt))
    ws = ps / ps.sum()
    sf = float(np.sqrt(np.sum(ws * (f - np.sum(ws * f)) ** 2)))
    sf = max(sf, 1e-3 / (a.size * dt))
    if st <= 0:
        return 5 * dt * _FWHM
    return float(np.sqrt(_FWHM * st * _FWHM / (4 * np.pi * sf)))


def spectrogram(field, at: str = "output", n_time: int = 120, n_wavelength: int = 120, level: float = 1e-3, *, kind: str = "gate",
                gate_s: Union[str, float] = "auto", axis: str = "wavelength", centre: bool = False,
                time_range_s: Optional[Sequence[float]] = None, wavelength_range_m: Optional[Sequence[float]] = None) -> Dict[str, object]:
    """Time-frequency distribution of a pulse, for your own plot. ``field`` is a run result (the pulse at ``at``: ``"input"``, ``"output"`` or
    a probe id) or a tuple ``(t_s, envelope, carrier_wavelength_m)`` (evenly spaced time, complex envelope in the engine's ``exp(-i omega t)``
    convention, carrier wavelength of the envelope's zero frequency).

    ``kind``: ``"gate"`` (default) is the spectrogram with a Gaussian gate: |FT of envelope x gate|^2, peak 1. ``gate_s`` is the intensity FWHM of the
    gate in seconds, or ``"auto"`` for sqrt(transform-limit FWHM x pulse FWHM) (about the best compromise between time and frequency resolution;
    a shorter gate smears the wavelength axis, a longer one the time axis). ``"wigner"`` is the Wigner distribution (peak |W| = 1; negative values
    are interference terms; the marginals are exact, no gate). ``"frog"`` is the SHG-FROG trace |FT of a(t) a(t - tau)|^2 at the second-harmonic
    wavelength (about half the carrier), peak 1; ``time_s`` is then the delay tau and the trace is symmetric in tau.

    Returns ``{"kind", "time_s", "wavelength_m" (or "frequency_hz" with ``axis="frequency"``), "intensity", "gate_s", "window_sigma_s"}``. ``intensity`` has
    shape (n_axis, n_time) and the spectral axis ascends: the wavelength (or the optical frequency) increases with the row index, so with
    ``imshow(..., origin="lower")`` it increases upward. ``n_wavelength`` is the number of rows. The default crop is where the pulse and its
    spectrum exceed ``level`` of their peaks; ``time_range_s`` / ``wavelength_range_m`` (low, high) override it (used to give animation frames
    common axes); ``centre=True`` shifts the time axis to the intensity centroid of the pulse. For a positive GDD (normal dispersion, the
    engine's convention) the long wavelengths come first: the ridge of ``gate`` and ``wigner`` falls from long to short wavelength with time
    (rises in frequency, slope dt/d(omega) = GDD; see :func:`chirp_from_spectrogram`)."""
    if kind not in KINDS:
        raise ValueError(f"unknown spectrogram kind '{kind}': use one of {', '.join(KINDS)}")
    if axis not in ("wavelength", "frequency"):
        raise ValueError("axis is 'wavelength' or 'frequency'")
    t, a, lam0, res = _field_arrays(field, at)
    dt = float(t[1] - t[0])
    n = a.size
    p = np.abs(a) ** 2
    if not np.any(p > 0):
        raise ValueError(f"the pulse at '{at}' has no energy")
    w = p / p.sum()
    tm = float(np.sum(w * t))
    if isinstance(gate_s, str):
        if gate_s != "auto":
            raise ValueError("gate_s is 'auto' or a time in seconds")
        gate = _gate_fwhm_auto(t, a)
    else:
        gate = float(gate_s)
        if not gate > 0:
            raise ValueError("gate_s must be positive")
    sigma = gate / _FWHM
    A = np.fft.fftshift(np.fft.ifft(a))
    f = np.fft.fftshift(np.fft.fftfreq(n, dt))
    ps = np.abs(A) ** 2
    if time_range_s is not None:
        t_lo, t_hi = float(time_range_s[0]) + (tm if centre else 0.0), float(time_range_s[1]) + (tm if centre else 0.0)
        tc = np.linspace(t_lo, t_hi, int(n_time))
    else:
        keep = np.nonzero(p >= level * p.max())[0]
        span = t[keep[-1]] - t[keep[0]]
        tc = np.linspace(t[keep[0]] - 0.05 * span, t[keep[-1]] + 0.05 * span, int(n_time))
    nu0 = C / lam0
    mult = 2.0 if kind == "frog" else 1.0                          # SHG: the trace sits at twice the carrier frequency
    if wavelength_range_m is not None:
        lo, hi = sorted(float(x) for x in wavelength_range_m)
        f_lo, f_hi = C / hi - mult * nu0, C / lo - mult * nu0      # offsets of the output band
        f_lo, f_hi = f_lo / mult, f_hi / mult
    else:
        fk = np.nonzero(ps >= level * ps.max())[0]
        fspan = f[fk[-1]] - f[fk[0]]
        f_lo, f_hi = f[fk[0]] - 0.15 * fspan, f[fk[-1]] + 0.15 * fspan
    f_lo, f_hi = max(f_lo, f[0]), min(f_hi, f[-1])
    span_t = max(float(tc[-1] - tc[0]), dt)
    tb, b, fc, W = _baseband(float(t[0]), dt, a, f_lo, f_hi, int(np.ceil(4 * n_time * (t[-1] - t[0]) / span_t)))
    dtb = float(tb[1] - tb[0])
    nb = b.size
    f_out = np.linspace(f_lo, f_hi, int(n_wavelength))             # envelope-frequency offsets of the output rows (before the SHG doubling)
    if kind == "gate":
        S = np.empty((f_out.size, tc.size))
        ph = np.exp(1j * 2 * np.pi * np.outer(f_out - fc, tb - tb[0]))
        for k, c in enumerate(tc):
            g = b * np.exp(-((tb - c) ** 2) / (4 * sigma ** 2))
            S[:, k] = np.abs(ph @ g) ** 2
        row_f = f_out
    elif kind == "wigner":
        idx = np.unique(np.clip(np.rint((tc - tb[0]) / dtb).astype(int), 0, nb - 1))
        tc = tb[idx]
        g_ax = np.fft.fftshift(np.fft.fftfreq(nb, 2 * dtb))
        Wg = np.empty((nb, idx.size))
        for k, i in enumerate(idx):
            M = min(i, nb - 1 - i, nb // 2 - 1)
            m = np.arange(0, M + 1)
            r = b[i + m] * np.conj(b[i - m])
            Y = np.zeros(nb, complex)
            Y[m] = r
            Y[(-m[1:]) % nb] = np.conj(r[1:])
            Wg[:, k] = np.fft.fftshift(np.real(np.fft.ifft(Y) * nb))
        S = np.stack([np.interp(f_out - fc, g_ax, Wg[:, k]) for k in range(idx.size)], axis=1)
        S = S / np.abs(S).max()
        row_f = f_out
    else:
        tau_max = 0.6 * (t[-1] - t[0]) if time_range_s is None else max(abs(float(time_range_s[0])), abs(float(time_range_s[1])))
        shifts = np.unique(np.rint(np.linspace(-tau_max, tau_max, int(n_time)) / dtb).astype(int))
        tc = shifts * dtb
        g_ax = np.fft.fftshift(np.fft.fftfreq(nb, dtb))
        T = np.empty((nb, shifts.size))
        for k, sft in enumerate(shifts):
            P = np.zeros(nb, complex)
            if sft >= 0:
                P[sft:] = b[sft:] * b[: nb - sft]
            else:
                P[: nb + sft] = b[: nb + sft] * b[-sft:]
            T[:, k] = np.abs(np.fft.fftshift(np.fft.ifft(P) * nb)) ** 2
        # SHG band: offsets g about 2 fc; rows span twice the fundamental band, centred on 2 fc
        row_f = np.linspace(2 * f_lo, 2 * f_hi, int(n_wavelength))
        S = np.stack([np.interp(row_f - 2 * fc, g_ax, T[:, k]) for k in range(shifts.size)], axis=1)
    if kind != "wigner":
        S = S / S.max()
    nu = mult * nu0 + row_f                                      # absolute optical frequency of each row
    if centre and kind != "frog":
        tc = tc - tm
    out: Dict[str, object] = {"kind": kind, "time_s": tc, "intensity": S, "gate_s": np.array(gate if kind == "gate" else np.nan),
                              "window_sigma_s": np.array(sigma if kind == "gate" else np.nan)}
    if axis == "frequency":
        out["frequency_hz"] = nu
        return out
    lam = C / nu
    order = np.argsort(lam)
    lam, S = lam[order], S[order]
    lam_grid = np.linspace(lam[0], lam[-1], int(n_wavelength))
    Sg = np.stack([np.interp(lam_grid, lam, S[:, k]) for k in range(S.shape[1])], axis=1)
    out["wavelength_m"] = lam_grid
    out["intensity"] = Sg / (np.abs(Sg).max() if kind == "wigner" else Sg.max())
    return out


def chirp_from_spectrogram(d: Dict[str, object]) -> Dict[str, float]:
    """Linear chirp of a ``gate`` or ``wigner`` distribution: ``gddFs2``, the group-delay dispersion in fs^2 (sign as in the engine: positive GDD
    = long wavelengths first), from the second moments, GDD = cov(t, omega) / var(omega of the pulse). The variance of the Gaussian gate (1 / (4 sigma^2))
    is subtracted for a ``gate`` spectrogram (its covariance with time is zero). Exact for a Gaussian pulse with a quadratic spectral phase; for other
    pulses it is the best linear fit of the group delay. Also returns ``tiltSPerRadS`` (the same in s^2) and the centroids."""
    if d.get("kind") not in ("gate", "wigner"):
        raise ValueError("chirp_from_spectrogram needs a 'gate' or 'wigner' distribution (a FROG trace is symmetric in delay)")
    S = np.asarray(d["intensity"], float)
    t = np.asarray(d["time_s"], float)
    if "frequency_hz" in d:
        nu = np.asarray(d["frequency_hz"], float)
        wt = np.ones_like(nu)
    else:
        lam = np.asarray(d["wavelength_m"], float)
        nu = C / lam
        wt = nu ** 2 / C                                         # |d nu / d lambda|: rows are even in wavelength
    om = 2 * np.pi * nu
    Wt = S * wt[:, None]
    tot = Wt.sum()
    tm = float((Wt.sum(axis=0) * t).sum() / tot)
    om_m = float((Wt.sum(axis=1) * om).sum() / tot)
    cov = float(np.einsum("ij,i,j->", Wt, om - om_m, t - tm) / tot)
    var = float(np.einsum("ij,i->", Wt, (om - om_m) ** 2) / tot)
    if d["kind"] == "gate":
        var -= 1.0 / (4.0 * float(d["window_sigma_s"]) ** 2)
    if var <= 0:
        raise ValueError("the spectral variance of the pulse is not positive (is the gate longer than the pulse? pass gate_s='auto')")
    tilt = cov / var
    return {"gddFs2": tilt * 1e30, "tiltSPerRadS": tilt, "centroidTimeS": tm, "centroidOmegaRadS": om_m}


def spectrogram_3d(res, at: str = "output", n_time: int = 90, n_wavelength: int = 90, floor: bool = True, elev: float = 28, azim: float = -58,
                   level: float = 1e-3):
    """3-D surface of the spectrogram at ``at`` (``"input"``, ``"output"`` or a probe id): time on x, wavelength on y, intensity (normalised) on z,
    with the square root of the intensity as a heat map on the floor (so the faint tails show; the surface is drawn where the intensity is above 1 %). Returns the Figure."""
    res = load(res)
    d = spectrogram(res, at, n_time=n_time, n_wavelength=n_wavelength, level=level)
    ts, tp = _si(max(abs(d["time_s"][0]), abs(d["time_s"][-1])))
    if tp not in ("f", "p", "n", "µ", "m", ""):
        ts, tp = 1.0, ""
    T, L = np.meshgrid(d["time_s"] / ts, d["wavelength_m"] * 1e9)
    Z = d["intensity"]
    fig = _figure(7.5, 5.8)
    with _Style():
        ax = fig.add_subplot(111, projection="3d")
        ax.set_facecolor(_theme["surface"])
        ax.computed_zorder = False                              # draw in the order given: floor first, surface over it
        matplotlib, _ = _plt()                                  # the ramp without its surface-coloured first step, so low values stay visible
        cm = matplotlib.colors.LinearSegmentedColormap.from_list("uf_seq3d", list(_theme["seq"])[1:])
        if floor:
            ax.contourf(T, L, np.sqrt(Z), zdir="z", offset=-0.06, levels=24, cmap=cm, vmin=0, vmax=1, zorder=1)   # sqrt: shows the faint tails of the ridge
        ax.plot_surface(T, L, np.where(Z < 0.01, np.nan, Z), cmap=cm, rstride=1, cstride=1, linewidth=0, antialiased=True, rasterized=True, alpha=0.95, vmin=0, vmax=1, zorder=2)
        ax.set_xlabel(f"time ({tp}s)", labelpad=6)
        ax.set_ylabel("wavelength (nm)", labelpad=8)
        ax.set_zlabel("intensity (norm.)", labelpad=2)
        ax.set_zlim(-0.06 if floor else 0, 1.0)
        ax.view_init(elev=elev, azim=azim)
        for axis in (ax.xaxis, ax.yaxis, ax.zaxis):
            axis.set_pane_color((1, 1, 1, 0) if _theme.get("name") != "ultrafast-dark" else (0, 0, 0, 0))
            axis._axinfo["grid"]["color"] = _theme["grid"]
        ax.set_title(f"Spectrogram at {at} · {res.summary.get('system', '')}", loc="left")
    return fig


def _draw_map(ax, d, cmap, lam_lim=None, t_lim=None):
    ts, tp = _si(max(abs(d["time_s"][0]), abs(d["time_s"][-1])))
    if tp not in ("f", "p", "n", "µ", "m", ""):
        ts, tp = 1.0, ""
    ax_lab = "wavelength (nm)" if "wavelength_m" in d else "frequency (THz)"
    y = d["wavelength_m"] * 1e9 if "wavelength_m" in d else d["frequency_hz"] * 1e-12
    S = np.asarray(d["intensity"])
    signed = d["kind"] == "wigner"
    ax.pcolormesh(d["time_s"] / ts, y, S, cmap=cmap, vmin=-1 if signed else 0, vmax=1, shading="auto", rasterized=True)
    ax.set_xlabel(f"{'delay' if d['kind'] == 'frog' else 'time'} ({tp}s)")
    ax.set_ylabel(ax_lab)
    return ts, tp


def spectrogram_map(res, at: str = "output", kind: str = "gate", gate_s: Union[str, float] = "auto", n_time: int = 120, n_wavelength: int = 120,
                    level: float = 1e-3):
    """2-D heat map of :func:`spectrogram` (``kind`` ``"gate"``, ``"wigner"`` or ``"frog"``) with time (delay for FROG) across and wavelength
    upward (increasing). The Wigner map uses a diverging colour scale (negative values are interference terms). Returns the Figure."""
    res = load(res)
    d = spectrogram(res, at, n_time=n_time, n_wavelength=n_wavelength, level=level, kind=kind, gate_s=gate_s)
    fig = _figure(6.0, 4.2)
    with _Style():
        ax = fig.add_subplot(111)
        cm = "RdBu_r" if kind == "wigner" else _cmap()
        _draw_map(ax, d, cm)
        ax.set_title(f"{ {'gate': 'Spectrogram', 'wigner': 'Wigner distribution', 'frog': 'SHG-FROG trace'}[kind] } at {at} · {res.summary.get('system', '')}", loc="left")
    return fig


def _locations(res, probes: Union[str, Sequence[str]]) -> List[str]:
    names = [p for p in res.summary.get("probes", []) if _has(res, f"probe_{p}_spectrum")]
    if probes != "all":
        want = [probes] if isinstance(probes, str) else list(probes)
        missing = [p for p in want if p not in names]
        if missing:
            raise ValueError(f"no probe data for {missing}; probes recorded: {names}")
        names = want
    return names


def _trace_values(locs, pulse_of, res):
    """Duration (s, main-lobe FWHM when the summary has it), spectral FWHM (m) and cumulative B integral (rad) at each location (nan if missing)."""
    id_of = {e["id"]: e for e in res.summary.get("elements", [])}
    dur, bw, bint = [], [], []
    for k in locs:
        p = pulse_of[k]
        dur.append(p.get("mainLobeFwhmS", p.get("fwhmS", np.nan)))
        bw.append(p.get("spectralFwhmM", np.nan))
        bint.append(0.0 if k == "input" else float(id_of.get(k, {}).get("cumulativeBIntegralRad", np.nan)) if k != "output"
                    else float((res.summary.get("totals") or {}).get("bIntegralRad", np.nan)))
    return np.array(dur, float), np.array(bw, float), np.array(bint, float)


def _common_ranges(res, locs, data):
    """Time range (relative to the pulse centroid) and wavelength range that hold every location: the widest crop at 1e-3 of the peak."""
    half, lo, hi = 0.0, np.inf, 0.0
    for k in locs:
        lam, s, t, pw = data[k]
        w = pw / pw.sum()
        tm = float(np.sum(w * t))
        keep = np.nonzero(pw >= 1e-3 * pw.max())[0]
        half = max(half, abs(t[keep[0]] - tm), abs(t[keep[-1]] - tm))
        kk = np.nonzero(s >= 1e-3 * s.max())[0]
        lo, hi = min(lo, lam[kk[0]]), max(hi, lam[kk[-1]])
    pad = 0.15 * (hi - lo)
    return (-1.1 * half, 1.1 * half), (lo - pad, hi + pad)


def evolution_stills(res, n: int = 4, probes: Union[str, Sequence[str]] = "all", kind: str = "gate", gate_s: Union[str, float] = "auto"):
    """Figure with ``n`` stills of the evolution, picked evenly from the locations (always the input and the output): the spectrogram on top and the
    temporal power below, with common axes and one colour scale. For a paper figure of what :func:`animate_evolution` shows. Returns the Figure."""
    from .spectral import _sorted_spectrum
    res = load(res)
    locs = ["input"] + _locations(res, probes) + ["output"]
    n = max(2, min(int(n), len(locs)))
    pick = [locs[i] for i in sorted(set(np.rint(np.linspace(0, len(locs) - 1, n)).astype(int)))]
    pre = {k: (k if k in ("input", "output") else f"probe_{k}") for k in pick}
    data = {k: (np.asarray(res[pre[k] + "_wavelength_m"], float),) + tuple(np.asarray(res[pre[k] + f"_{q}"], float) for q in ("spectrum", "time_s", "power_w")) for k in pick}
    ranges = _common_ranges(res, pick, {k: (*_sorted_spectrum(d[0], d[1]), d[2], d[3]) for k, d in data.items()})
    maps = {k: spectrogram(res, k, n_time=70, n_wavelength=70, kind=kind, gate_s=gate_s, centre=True, time_range_s=ranges[0], wavelength_range_m=ranges[1]) for k in pick}
    id_of = {e["id"]: e for e in res.summary.get("elements", [])}
    fig = _figure(2.2 * len(pick) + 0.6, 4.2)
    with _Style():
        axes = fig.subplots(2, len(pick), sharex="row", sharey="row", squeeze=False)
        for j, k in enumerate(pick):
            ts_, tp_ = _draw_map(axes[0, j], maps[k], "RdBu_r" if kind == "wigner" else _cmap())
            axes[0, j].set_title("input" if k == "input" else "output" if k == "output" else f"after {k}", fontsize=8, loc="left")
            t, pw = data[k][2], data[k][3]
            tm = float(np.sum(pw * t) / pw.sum())
            axes[1, j].plot((t - tm) / ts_, pw / max(d[3].max() for d in data.values()), color=_theme["series"][1])
            axes[1, j].set_xlim(ranges[0][0] / ts_, ranges[0][1] / ts_)
            axes[1, j].set_xlabel(f"time ({tp_}s)")
            if j:
                axes[0, j].set_ylabel("")
                axes[1, j].set_ylabel("")
            else:
                axes[1, j].set_ylabel("power (norm.)")
    return fig


def animate_evolution(res, path: Union[str, Path] = "evolution.gif", probes: Union[str, Sequence[str]] = "all", db: bool = False, fps: float = 3,
                      dpi: int = 80, mp4: bool = False, floor_db: float = -40.0, layout: str = "classic", kind: str = "gate", **kw) -> Dict[str, object]:
    """Animation of the spectrum and the pulse through the system, one frame per location: the input, every probe (``probes="all"`` or a list
    of element ids, in element order), the output. Axes are fixed over all frames. ``path`` is a ``.gif`` (``mp4=True`` adds an MP4 when ffmpeg
    is on the path). Extra keywords go to :func:`ultrafast.plotting.animate.animate`; returns its result dict with ``locations``.

    Each frame notes the pulse FWHM: the main-lobe FWHM (``mainLobeFwhmS``) when the summary has it, with the outer-crossing ``fwhmS`` beside
    it when a satellite crosses half maximum (``fwhmS`` alone then reads far longer than the main peak).

    ``layout="full"`` draws four panels per frame: the spectrogram of the pulse at that location (``kind`` ``"gate"`` or ``"wigner"``, the time axis
    centred on the pulse, common time and wavelength axes and the colour scale 0 to 1 in every frame, so the changes are visible), the spectrum, the
    temporal power, and the duration and bandwidth (FWHM) at every location with the current one marked and the cumulative B integral in the note.
    ``"classic"`` is the two-panel frame."""
    from .animate import animate
    from .spectral import _sorted_spectrum

    res = load(res)
    names = _locations(res, probes)
    locs = ["input"] + names + ["output"]
    pre = {k: (k if k in ("input", "output") else f"probe_{k}") for k in locs}
    data = {}
    for k in locs:
        lam, s = _sorted_spectrum(np.asarray(res[pre[k] + "_wavelength_m"], float), np.asarray(res[pre[k] + "_spectrum"], float))
        t, pw = np.asarray(res[pre[k] + "_time_s"], float), np.asarray(res[pre[k] + "_power_w"], float)
        data[k] = (lam, s, t, pw)
    # common axes
    lam_lo = min(d[0][np.nonzero(d[1] >= 1e-3 * d[1].max())[0][0]] for d in data.values())
    lam_hi = max(d[0][np.nonzero(d[1] >= 1e-3 * d[1].max())[0][-1]] for d in data.values())
    t_lo = min(d[2][np.nonzero(d[3] >= 1e-3 * d[3].max())[0][0]] for d in data.values())
    t_hi = max(d[2][np.nonzero(d[3] >= 1e-3 * d[3].max())[0][-1]] for d in data.values())
    sp_max = max(d[1].max() for d in data.values())
    p_max = max(d[3].max() for d in data.values())
    ts, tp = _si(max(abs(t_lo), abs(t_hi)))
    if tp not in ("f", "p", "n", "µ", "m", ""):
        ts, tp = 1.0, ""
    ps, pp = _si(p_max)
    span_l, span_t = lam_hi - lam_lo, t_hi - t_lo
    ts_scale, ts_unit = ts, tp
    id_of = {e["id"]: e for e in res.summary.get("elements", [])}
    pulse_of = {k: (res.summary.get("input") if k == "input" else res.summary.get("output") if k == "output" else id_of.get(k, {}).get("pulse")) or {}
                for k in locs}

    def width_note(p):
        main, outer = p.get("mainLobeFwhmS"), p.get("fwhmS")
        if main is None:
            return f"FWHM {fmt(outer, 's')}" if outer is not None else ""
        if p.get("satellitePeakCount", 0) and outer is not None:
            return f"main lobe {fmt(main, 's')}\nfwhmS {fmt(outer, 's')} (with satellites)"
        return f"FWHM {fmt(main, 's')}"

    if layout not in ("classic", "full"):
        raise ValueError("layout is 'classic' or 'full'")
    if layout == "full":
        ranges = _common_ranges(res, locs, data)
        # the time axis is relative to the pulse centroid; the spectrogram is drawn once per location
        maps = {k: spectrogram(res, k, n_time=70, n_wavelength=70, kind=kind, centre=True, time_range_s=ranges[0], wavelength_range_m=ranges[1]) for k in locs}
        track = _trace_values(locs, pulse_of, res)

    def frame_full(k):
        fig = _figure(6.8, 5.2)
        with _Style():
            (a0, a1), (a2, a3) = fig.subplots(2, 2)
            d = maps[k]
            ts_, tp_ = _draw_map(a0, d, "RdBu_r" if kind == "wigner" else _cmap())
            a0.set_title(f"{'Wigner' if kind == 'wigner' else 'spectrogram'}", loc="left", fontsize=8)
            lam, s, t, pw = data[k]
            ref = data["input"]
            a1.plot(ref[0] * 1e9, ref[1] / sp_max, color=_theme["ref"], ls="--", lw=1.0)
            a1.plot(lam * 1e9, s / sp_max, color=_theme["series"][0])
            a1.set_xlim((lam_lo - 0.1 * span_l) * 1e9, (lam_hi + 0.1 * span_l) * 1e9)
            a1.set_ylim(0, 1.05)
            a1.set_xlabel("wavelength (nm)")
            a1.set_ylabel("spectrum (norm.)")
            a2.plot(ref[2] / ts, ref[3] / ps, color=_theme["ref"], ls="--", lw=1.0)
            a2.plot(t / ts, pw / ps, color=_theme["series"][1])
            a2.set_xlim((t_lo - 0.1 * span_t) / ts, (t_hi + 0.1 * span_t) / ts)
            a2.set_ylim(0, 1.05 * p_max / ps)
            a2.set_xlabel(f"time ({tp}s)")
            a2.set_ylabel(f"power ({pp}W)")
            x = np.arange(len(locs))
            i = locs.index(k)
            dur, bw, bint = track
            a3.plot(x, dur / ts_scale, "-o", ms=3, color=_theme["series"][1])
            a3.plot(x[i], dur[i] / ts_scale, "o", ms=8, mfc="none", color=_theme["text"])
            a3.set_ylabel(f"duration ({ts_unit}s)", color=_theme["series"][1])
            a3.set_xticks(x, [("in" if q == "input" else "out" if q == "output" else q) for q in locs], rotation=45, ha="right", fontsize=6)
            a3b = a3.twinx()
            a3b.plot(x, bw * 1e9, "-s", ms=3, color=_theme["series"][0])
            a3b.set_ylabel("bandwidth FWHM (nm)", color=_theme["series"][0])
            _note(a3, f"B = {bint[i]:.2f} rad" if np.isfinite(bint[i]) else "")
            what = "input" if k == "input" else "output" if k == "output" else f"after {k} ({id_of.get(k, {}).get('type', '')})"
            fig.suptitle(f"{res.summary.get('system', '')} · {what}", x=0.01, ha="left", fontsize=9, fontweight="bold", color=_theme["text"])
        return fig

    def frame(k):
        if layout == "full":
            return frame_full(k)
        fig = _figure(6.4, 3.0)
        with _Style():
            a1, a2 = fig.subplots(1, 2)
            lam, s, t, pw = data[k]
            ref = data["input"]
            a1.plot(ref[0] * 1e9, (_db(ref[1] / sp_max, floor_db) if db else ref[1] / sp_max), color=_theme["ref"], ls="--", lw=1.0, label="input")
            a1.plot(lam * 1e9, (_db(s / sp_max, floor_db) if db else s / sp_max), color=_theme["series"][0], label=k)
            a1.set_xlim((lam_lo - 0.1 * span_l) * 1e9, (lam_hi + 0.1 * span_l) * 1e9)
            a1.set_ylim(floor_db, 3) if db else a1.set_ylim(0, 1.05)
            a1.set_xlabel("wavelength (nm)")
            a1.set_ylabel("spectrum (dB)" if db else "spectrum (norm.)")
            a2.plot(ref[2] / ts, ref[3] / ps, color=_theme["ref"], ls="--", lw=1.0)
            a2.plot(t / ts, pw / ps, color=_theme["series"][1])
            a2.set_xlim((t_lo - 0.1 * span_t) / ts, (t_hi + 0.1 * span_t) / ts)
            a2.set_ylim(0, 1.05 * p_max / ps)
            a2.set_xlabel(f"time ({tp}s)")
            a2.set_ylabel(f"power ({pp}W)")
            note = width_note(pulse_of[k])
            if note:
                _note(a2, note)
            what = "input" if k == "input" else "output" if k == "output" else f"after {k} ({id_of.get(k, {}).get('type', '')})"
            fig.suptitle(f"{res.summary.get('system', '')} · {what}", x=0.01, ha="left", fontsize=9, fontweight="bold", color=_theme["text"])
            a1.legend(loc="upper right", fontsize=6.5)
        return fig

    kw.setdefault("pause_last_s", 1.5)
    out = animate(frame, locs, path, fps=fps, dpi=dpi, mp4=mp4, **kw)
    out["locations"] = locs
    if out.get("overBudget"):
        warnings.warn(f"animate_evolution: {out['gif']} is {out['bytes'] / 1e6:.1f} MB, above the 2.5 MB budget of the documentation; "
                      "use fewer locations (probes=[...]), a lower dpi or fewer colours (colors=64).", stacklevel=2)
    return out
