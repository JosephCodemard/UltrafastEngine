"""Design calculators of the coatings plugin in pure Python: admittance locus and phase-thickness table, ellipsometry,
angle x wavelength maps, band averages and bandwidth, cone averages, per-layer loss budget and a LIDT ranking.

Everything is built on :func:`ultrafast_coatings.response` and :func:`ultrafast_coatings.field_map` (the engine does the transfer matrices);
only the admittance functions evaluate the characteristic matrices themselves, with the convention of the core: time dependence exp(-i omega t),
complex index N = n + i k, tilted optical admittance eta = N cos(theta) (s) or N / cos(theta) (p), characteristic matrix of a layer
``[[cos d, -i sin d / eta], [-i eta sin d, cos d]]`` with ``d = 2 pi N t cos(theta) / lambda``, and ``r = (eta0 - Y) / (eta0 + Y)``.
Catalogue materials give n from the tabulated ``materials.show`` values (quadratic interpolation in 1 / lambda^2, good to about 1e-4 for the
film catalogue); the catalogue holds no extinction coefficient, so a catalogue layer has k = 0 here unless the layer is given as ``n`` and ``k``.
The absorbed fractions of :func:`layer_loss_budget` come from the engine and do include the k of every layer.
"""
from __future__ import annotations

import functools
import re
from typing import Any, Dict, List, Mapping, Optional, Sequence

import numpy as np

from . import StackSpec, _cmd, field_map, response

#: A layer rule from ``ultrafast.build.override(..., layer=...)``: the type of the ``overrides`` argument of every helper below.
OverrideRules = Optional[Sequence[Mapping[str, Any]]]

__all__ = ["admittance_locus", "phase_thickness_table", "ellipsometry", "angle_wavelength_map", "band_average", "bandwidth_above",
           "cone_average", "layer_loss_budget", "lidt_ranking", "BANDGAP_EV_UNVERIFIED"]

_QUANTITY = {"R": "reflectance", "T": "transmittance", "A": "absorptance", "GD": "group_delay_fs", "GDD": "gdd_fs2", "TOD": "tod_fs3"}


# ----------------------------------------------------------------------------------------------------------------------------------
# helpers

@functools.lru_cache(maxsize=64)
def _table(name: str):
    import ultrafast as uf
    t = uf.command({"command": "materials.show", "name": name})["table"]
    return np.array([x["wavelengthM"] for x in t]), np.array([x["n"] for x in t])


def _complex_index(material: Any, wavelength_m: float) -> complex:
    """n + i k of a catalogue name or of ``{"n": .., "k": ..}`` at a wavelength."""
    if isinstance(material, Mapping):
        return complex(float(material["n"]), float(material.get("k", 0.0)))
    wl, n = _table(str(material))
    x = 1.0 / wl ** 2
    x0 = 1.0 / wavelength_m ** 2
    idx = np.argsort(np.abs(x - x0))[:3]
    return complex(float(np.polynomial.polynomial.polyval(x0, np.polynomial.polynomial.polyfit(x[idx], n[idx], 2))), 0.0)


def _expand_design(design: str) -> List[tuple]:
    """``"(HL)^2 H"`` to ``[("H", 1.0), ("L", 1.0), ("H", 1.0), ("L", 1.0), ("H", 1.0)]`` (a leading number multiplies one layer)."""
    s = design.replace(" ", "")
    pos = 0

    def seq(stop_at_paren: bool) -> List[tuple]:
        nonlocal pos
        out: List[tuple] = []
        while pos < len(s):
            ch = s[pos]
            if ch == ")":
                if not stop_at_paren:
                    raise ValueError("unbalanced ')' in design " + design)
                return out
            if ch == "(":
                pos += 1
                inner = seq(True)
                pos += 1
                rep = 1
                m = re.match(r"\^(\d+)", s[pos:])
                if m:
                    rep = int(m.group(1))
                    pos += m.end()
                out += inner * rep
                continue
            m = re.match(r"(\d*\.?\d*)([A-Za-z])", s[pos:])
            if not m:
                raise ValueError("cannot read design string at: " + s[pos:])
            out.append((m.group(2).upper(), float(m.group(1)) if m.group(1) else 1.0))
            pos += m.end()
        return out

    return seq(False)


def _layers(stack: StackSpec) -> List[Dict[str, Any]]:
    """Layer descriptions from the incident side: ``name``, ``material`` (catalogue name or n / k mapping)."""
    if stack.get("layers"):
        out = []
        for i, l in enumerate(stack["layers"]):
            mat = l.get("material", {"n": l.get("n"), "k": l.get("k", 0.0)} if "n" in l else None)
            if mat is None:
                raise ValueError("layer %d has neither material nor n" % i)
            out.append({"name": l.get("name") or (mat if isinstance(mat, str) else "n=%g" % mat["n"]), "material": mat})
        return out
    if stack.get("kind") == "quarterWave":
        keys = {"H": stack.get("H"), "L": stack.get("L"), "M": stack.get("M")}
        out = []
        for ch, _mult in _expand_design(stack["design"]):
            if keys.get(ch) is None:
                raise ValueError("design letter %s has no material in the stack" % ch)
            out.append({"name": ch, "material": keys[ch]})
        return out
    raise ValueError("stack has neither 'layers' nor a quarter-wave design")


def _cos_theta(n_inc: complex, aoi_deg: float, n: complex) -> complex:
    s = n_inc * np.sin(np.radians(aoi_deg)) / n
    c = np.sqrt(1.0 - s * s + 0j)
    return -c if (n * c).imag < 0 else c


def _admittance(n: complex, cos_t: complex, pol: str) -> complex:
    return n * cos_t if pol == "s" else n / cos_t


def _ruled_indices(stack: StackSpec, wavelength_m: float, aoi_deg: float, pol: str, overrides: OverrideRules, n_layers: int) -> List[complex]:
    """Complex index n + i k of every layer after the layer rules ``overrides``, from the engine command ``coatings.admittance`` (the rules are applied
    by the engine, not re-implemented here; the rules are static, a rule that reads time is an error of the engine)."""
    req: Dict[str, Any] = {"command": "coatings.admittance", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol,
                           "pointsPerLayer": 0, "overrides": [dict(o) for o in (overrides or [])]}
    rows = _cmd(req)["layers"]
    if len(rows) != n_layers:
        raise ValueError("the layer rules cut the stack into %d layers (a depth profile on z_layer slices a layer) and this helper needs one admittance per "
                         "layer (%d): use a rule without z_layer, or call the engine command coatings.admittance" % (len(rows), n_layers))
    return [complex(float(r["n"]), float(r["k"])) for r in rows]


def _setup(stack: StackSpec, wavelength_m: float, aoi_deg: float, pol: str, overrides: OverrideRules = None):
    if pol not in ("s", "p"):
        raise ValueError('pol must be "s" or "p"')
    layers = _layers(stack)
    fm = field_map(stack, wavelength_m, aoi_deg=aoi_deg, pol=pol, points_per_layer=2)
    d = [float(l["thickness_m"]) for l in fm["layers"]]
    if len(d) != len(layers):
        raise ValueError("stack description gives %d layers, the engine %d" % (len(layers), len(d)))
    n0 = _complex_index(stack.get("incident", "Air"), wavelength_m)
    ns = _complex_index(stack.get("substrate", "FusedSilica"), wavelength_m)
    nl = [_complex_index(l["material"], wavelength_m) for l in layers]
    if overrides:
        nl = _ruled_indices(stack, wavelength_m, aoi_deg, pol, overrides, len(layers))
    cos_l = [_cos_theta(n0, aoi_deg, n) for n in nl]
    cos_0 = _cos_theta(n0, aoi_deg, n0)
    cos_s = _cos_theta(n0, aoi_deg, ns)
    return layers, d, n0, ns, nl, cos_0, cos_s, cos_l


def _delta(n: complex, d: float, cos_t: complex, wavelength_m: float) -> complex:
    return 2.0 * np.pi * n * d * cos_t / wavelength_m


def _lift(y_in: complex, delta: np.ndarray, eta: complex) -> np.ndarray:
    b = np.cos(delta) - 1j * np.sin(delta) / eta * y_in
    c = -1j * eta * np.sin(delta) + np.cos(delta) * y_in
    return c / b


# ----------------------------------------------------------------------------------------------------------------------------------
# (1) admittance

def admittance_locus(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", points_per_layer: int = 64, *, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Admittance diagram (Macleod): the optical admittance Y = C / B seen looking into the stack, traced layer by layer from the substrate up.

    Returns ``substrate_admittance`` (eta_s), ``incident_admittance`` (eta_0), ``interface_admittance`` (complex, one per layer, from the incident
    side: entry ``i`` is Y at the top surface of layer ``i``, so entry 0 is the Y of the whole stack), ``locus`` (a list per layer of complex
    arrays, traced from the bottom to the top of the layer: the curve to draw in the Y plane, Re Y against Im Y), ``reflectance`` from
    ``(eta_0 - Y)^2 / (eta_0 + Y)^2`` and ``r`` (complex, same convention as ``response``). A quarter-wave layer of index n on a substrate of
    admittance eta_s ends at Y = n^2 / eta_s.

    ``overrides``: static layer rules (``ultrafast.build.override("coating:*", "index", 0.01, mode="add", layer="H")``; docs/reference/overriding.md)
    applied to the layers' index before the admittance is traced; the engine applies them (``coatings.admittance``).
    Example: ``admittance_locus(stack, 1.03e-6, overrides=[b.override("coating:*", "index", 0.01, mode="add", layer="H")])``."""
    layers, d, n0, ns, nl, cos_0, cos_s, cos_l = _setup(stack, wavelength_m, aoi_deg, pol, overrides)
    eta0, eta_s = _admittance(n0, cos_0, pol), _admittance(ns, cos_s, pol)
    y = eta_s
    iface = [0j] * len(layers)
    locus: List[np.ndarray] = [np.zeros(0)] * len(layers)
    for i in range(len(layers) - 1, -1, -1):
        eta = _admittance(nl[i], cos_l[i], pol)
        delta = _delta(nl[i], d[i], cos_l[i], wavelength_m)
        path = _lift(y, delta * np.linspace(0.0, 1.0, points_per_layer), eta)
        locus[i] = path
        y = path[-1]
        iface[i] = y
    r = (eta0 - y) / (eta0 + y)
    return {"wavelength_m": wavelength_m, "aoi_deg": aoi_deg, "pol": pol, "incident_admittance": eta0, "substrate_admittance": eta_s,
            "interface_admittance": np.array(iface), "locus": locus, "stack_admittance": y, "r": r, "reflectance": float(abs(r) ** 2)}


def phase_thickness_table(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", *, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Per layer, from the incident side: index (``n``, ``k``), ``thickness_m``, ``optical_thickness_m`` (n t), ``qwot`` (4 n t cos(theta) /
    lambda, quarter-waves in the layer at this angle), ``delta_rad`` (real part of the phase thickness 2 pi N t cos(theta) / lambda; ``delta`` is
    the complex value), ``eta`` (tilted admittance) and ``matrix`` (shape (layers, 2, 2), the characteristic matrix of each layer), plus the total
    ``matrix_total`` (product, incident side first) whose columns give B and C of the stack: ``Y = C / B`` with ``[B, C] = M [1, eta_s]``. ``overrides``: static layer rules, as for :func:`admittance_locus`."""
    layers, d, n0, ns, nl, cos_0, cos_s, cos_l = _setup(stack, wavelength_m, aoi_deg, pol, overrides)
    eta_s = _admittance(ns, cos_s, pol)
    mats = []
    for i in range(len(layers)):
        eta = _admittance(nl[i], cos_l[i], pol)
        dl = _delta(nl[i], d[i], cos_l[i], wavelength_m)
        mats.append(np.array([[np.cos(dl), -1j * np.sin(dl) / eta], [-1j * eta * np.sin(dl), np.cos(dl)]]))
    total = np.eye(2, dtype=complex)
    for m in mats:
        total = total @ m
    delta = np.array([_delta(nl[i], d[i], cos_l[i], wavelength_m) for i in range(len(layers))])
    bc = total @ np.array([1.0, eta_s])
    return {"names": [l["name"] for l in layers], "n": np.array([x.real for x in nl]), "k": np.array([x.imag for x in nl]),
            "thickness_m": np.array(d), "optical_thickness_m": np.array([nl[i].real * d[i] for i in range(len(d))]),
            "qwot": np.array([4.0 * (nl[i] * d[i] * cos_l[i]).real / wavelength_m for i in range(len(d))]),
            "delta": delta, "delta_rad": delta.real, "eta": np.array([_admittance(nl[i], cos_l[i], pol) for i in range(len(d))]),
            "matrix": np.array(mats), "matrix_total": total, "stack_admittance": bc[1] / bc[0]}


# ----------------------------------------------------------------------------------------------------------------------------------
# (2) ellipsometry

def ellipsometry(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float, time_convention: str = "exp(-iwt)", *, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Ellipsometric angles psi and delta (degrees) from rho = r_p / r_s = tan(psi) exp(i Delta) of :func:`response`.

    Sign convention: the engine's r_p is defined so that r_p = r_s at normal incidence (the reflected and incident p axes are mirror images), as
    in the core transfer-matrix code; the ellipsometry convention (Azzam and Bashara, Fujiwara) defines r_p with the opposite sign, so that a bare
    dielectric has Delta = 180 degrees below and 0 above the Brewster angle and rho = -1 at normal incidence. This function uses the ellipsometry
    convention, rho = -r_p(engine) / r_s(engine), with the engine's time dependence exp(-i omega t) (``time_convention="exp(-iwt)"``, Delta in
    [-180, 180]); ``"exp(+iwt)"`` conjugates rho (Delta changes sign), the convention of most commercial instruments. Returns ``psi_deg``, ``delta_deg``,
    ``rho`` (complex), ``r_s`` and ``r_p`` (complex, engine sign).

    ``overrides``: layer rules passed to :func:`response` (``ultrafast.build.override("coating:*", "index", 0.01, mode="add", layer="H")``;
    docs/reference/overriding.md); ``None`` changes nothing.
    Example: ``ellipsometry(stack, wl, 65.0, overrides=[b.override("coating:*", "index", 0.01, mode="add", layer="H")])``."""
    if time_convention not in ("exp(-iwt)", "exp(+iwt)"):
        raise ValueError('time_convention must be "exp(-iwt)" or "exp(+iwt)"')
    r = response(stack, wavelengths_m, aoi_deg=aoi_deg, pol="both", overrides=overrides)
    rs = r["s"]["r_re"] + 1j * r["s"]["r_im"]
    rp = r["p"]["r_re"] + 1j * r["p"]["r_im"]
    with np.errstate(divide="ignore", invalid="ignore"):
        rho = -rp / rs
    if time_convention == "exp(+iwt)":
        rho = np.conj(rho)
    return {"wavelengths_m": np.asarray(wavelengths_m, float), "aoi_deg": aoi_deg, "psi_deg": np.degrees(np.arctan(np.abs(rho))),
            "delta_deg": np.degrees(np.angle(rho)), "rho": rho, "r_s": rs, "r_p": rp}


# ----------------------------------------------------------------------------------------------------------------------------------
# (3) maps

def _pol_quantity(r: Dict[str, Any], key: str, pol: str) -> np.ndarray:
    if pol == "avg":
        return 0.5 * (r["s"][key] + r["p"][key])
    return r[pol][key]


def angle_wavelength_map(stack: StackSpec, wavelengths_m: Sequence[float], aoi_degs: Sequence[float], quantities: Sequence[str] = ("R", "GD", "GDD"),
                         pol: str = "s", hold_kx: bool = False, *, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Maps over angle and wavelength, one :func:`response` call per angle. ``quantities`` from R, T, A, GD (fs), GDD (fs^2), TOD (fs^3); ``pol`` is
    ``"s"``, ``"p"`` or ``"avg"`` (mean of s and p). Returns ``wavelengths_m``, ``aoi_deg`` and one array of shape (angles, wavelengths) per
    quantity under its short name. ``overrides``: layer rules passed to every :func:`response` call (``ultrafast.build.override("coating:*",
    "index", 0.01, mode="add", layer="H")``; docs/reference/overriding.md).
    Example: ``angle_wavelength_map(stack, wl, [0, 45], overrides=[b.override("coating:*", "index", 0.01, mode="add", layer="H")])``."""
    if pol not in ("s", "p", "avg"):
        raise ValueError('pol must be "s", "p" or "avg"')
    for q in quantities:
        if q not in _QUANTITY:
            raise ValueError("unknown quantity %r; choose from %s" % (q, ", ".join(_QUANTITY)))
    wl = np.asarray(wavelengths_m, float)
    out: Dict[str, Any] = {"wavelengths_m": wl, "aoi_deg": np.asarray(aoi_degs, float), "pol": pol}
    rows = {q: [] for q in quantities}
    for a in aoi_degs:
        r = response(stack, wl, aoi_deg=float(a), pol="both" if pol == "avg" else pol, hold_kx=hold_kx, overrides=overrides)
        for q in quantities:
            rows[q].append(_pol_quantity(r, _QUANTITY[q], pol))
    for q in quantities:
        out[q] = np.array(rows[q])
    return out


# ----------------------------------------------------------------------------------------------------------------------------------
# (4) band numbers

def band_average(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float = 0.0, pol: str = "s", weights: Optional[Sequence[float]] = None,
                 quantity: str = "R", *, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Weighted mean of a quantity over a band: ``integral w q d(lambda) / integral w d(lambda)`` by the trapezoid rule on ``wavelengths_m``
    (ascending, as many points as needed to resolve the spectrum). ``weights`` (default flat) are a spectral density on the same points, for example
    a pulse spectrum; ``pol`` s, p or avg; ``quantity`` as in :func:`angle_wavelength_map`. Returns ``mean``, ``minimum``, ``maximum`` and the
    sampled ``values``. ``overrides``: layer rules, as for :func:`angle_wavelength_map`.
    Example: ``band_average(stack, wl, overrides=[b.override("coating:*", "index", 0.01, mode="add", layer="H")])["mean"]``."""
    wl = np.asarray(wavelengths_m, float)
    q = angle_wavelength_map(stack, wl, [aoi_deg], (quantity,), pol, overrides=overrides)[quantity][0]
    w = np.ones_like(wl) if weights is None else np.asarray(weights, float)
    if w.shape != wl.shape:
        raise ValueError("weights must have one value per wavelength")
    return {"mean": float(np.trapezoid(w * q, wl) / np.trapezoid(w, wl)), "minimum": float(q.min()), "maximum": float(q.max()), "values": q,
            "wavelengths_m": wl}


def bandwidth_above(stack: StackSpec, threshold: float, wavelengths_m: Sequence[float], aoi_deg: float = 0.0, pol: str = "s",
                    centre_m: Optional[float] = None, quantity: str = "R") -> Dict[str, Any]:
    """Width and edges of the contiguous band around ``centre_m`` (default: the wavelength of the maximum) where the quantity exceeds ``threshold``;
    the edges are linear interpolations between the samples. Returns ``width_m``, ``lower_m``, ``upper_m``, ``centre_m``; the width is 0 and the
    edges are NaN when the quantity at the centre is below the threshold, and an edge is NaN when the band reaches the end of ``wavelengths_m``."""
    wl = np.asarray(wavelengths_m, float)
    q = angle_wavelength_map(stack, wl, [aoi_deg], (quantity,), pol)[quantity][0]
    i0 = int(np.argmax(q)) if centre_m is None else int(np.argmin(np.abs(wl - centre_m)))
    c = float(wl[i0] if centre_m is None else centre_m)
    if q[i0] <= threshold:
        return {"width_m": 0.0, "lower_m": float("nan"), "upper_m": float("nan"), "centre_m": c}
    lo = i0
    while lo > 0 and q[lo - 1] > threshold:
        lo -= 1
    hi = i0
    while hi < len(wl) - 1 and q[hi + 1] > threshold:
        hi += 1
    lower = float("nan") if lo == 0 else float(wl[lo - 1] + (threshold - q[lo - 1]) * (wl[lo] - wl[lo - 1]) / (q[lo] - q[lo - 1]))
    upper = float("nan") if hi == len(wl) - 1 else float(wl[hi] + (threshold - q[hi]) * (wl[hi + 1] - wl[hi]) / (q[hi + 1] - q[hi]))
    return {"width_m": upper - lower, "lower_m": lower, "upper_m": upper, "centre_m": c}


# ----------------------------------------------------------------------------------------------------------------------------------
# (5) cone

def cone_average(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float, half_angle_deg: float, pol: str = "s", n_angles: int = 21,
                 weight: str = "uniform") -> Dict[str, Any]:
    """R, GD and GDD averaged over the incidence angles of a cone of rays around the central angle ``aoi_deg``.

    A ray at polar offset beta from the central ray and azimuth phi meets the surface at theta with cos(theta) = cos(theta0) cos(beta) - sin(theta0)
    sin(beta) cos(phi). ``weight="uniform"`` weights the rays uniformly in solid angle (sin(beta) d beta d phi, beta up to ``half_angle_deg``);
    ``"gaussian"`` multiplies this by exp(-2 beta^2 / half_angle^2), the intensity of a Gaussian beam whose 1/e^2 half divergence is
    ``half_angle_deg`` (rays out to twice that angle). The response is evaluated on ``n_angles`` incidence angles and interpolated linearly in theta,
    each ray keeping its s or p label (the mixing of s and p for skew rays is neglected, a good approximation for half angles of a few degrees).
    GD and GDD are plain weighted means of the group delay and GDD of each angle (not weighted by R). With ``half_angle_deg`` = 0 the central values
    are returned. Returns ``R``, ``GD``, ``GDD`` (arrays over ``wavelengths_m``), ``central`` (same keys at ``aoi_deg``), ``aoi_min_deg``, ``aoi_max_deg``."""
    if weight not in ("uniform", "gaussian"):
        raise ValueError('weight must be "uniform" or "gaussian"')
    if half_angle_deg < 0 or n_angles < 2:
        raise ValueError("half_angle_deg must be >= 0 and n_angles >= 2")
    wl = np.asarray(wavelengths_m, float)
    centre = angle_wavelength_map(stack, wl, [aoi_deg], ("R", "GD", "GDD"), pol)
    central = {k: centre[k][0] for k in ("R", "GD", "GDD")}
    if half_angle_deg == 0:
        return {**central, "central": central, "aoi_min_deg": aoi_deg, "aoi_max_deg": aoi_deg, "wavelengths_m": wl}
    a = np.radians(half_angle_deg)
    bmax = a if weight == "uniform" else 2.0 * a
    xb, wb = np.polynomial.legendre.leggauss(48)
    beta = 0.5 * bmax * (xb + 1.0)
    wbeta = 0.5 * bmax * wb * np.sin(beta) * (np.exp(-2.0 * beta ** 2 / a ** 2) if weight == "gaussian" else 1.0)
    phi = (np.arange(48) + 0.5) * 2.0 * np.pi / 48
    th0 = np.radians(aoi_deg)
    ct = np.cos(th0) * np.cos(beta)[:, None] - np.sin(th0) * np.sin(beta)[:, None] * np.cos(phi)[None, :]
    theta = np.degrees(np.arccos(np.clip(ct, -1.0, 1.0)))
    w = np.broadcast_to(wbeta[:, None], theta.shape)
    lo, hi = float(theta.min()), float(theta.max())
    grid = np.linspace(lo, hi, n_angles)
    m = angle_wavelength_map(stack, wl, grid, ("R", "GD", "GDD"), pol)
    out: Dict[str, Any] = {}
    # distribution of the incidence angle: weighted histogram on the grid by linear (hat function) deposition
    pos = (theta - lo) / (hi - lo) * (n_angles - 1)
    i0 = np.clip(np.floor(pos).astype(int), 0, n_angles - 2)
    f = pos - i0
    gw = np.zeros(n_angles)
    np.add.at(gw, i0.ravel(), (w * (1 - f)).ravel())
    np.add.at(gw, (i0 + 1).ravel(), (w * f).ravel())
    gw /= gw.sum()
    for k in ("R", "GD", "GDD"):
        out[k] = gw @ m[k]
    return {**out, "central": central, "aoi_min_deg": lo, "aoi_max_deg": hi, "wavelengths_m": wl, "angle_weights": gw, "aoi_grid_deg": grid}


# ----------------------------------------------------------------------------------------------------------------------------------
# (6) loss budget

def layer_loss_budget(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", *, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Absorbed fraction of the incident power in each layer (from the field map: k |E|^2 integrated over the layer, so it includes the k of every
    layer, and the closed form of the core), the share of each layer and the closure against the total absorptance of :func:`response`.
    Returns ``layers`` (``name``, ``thickness_m``, ``absorbed_fraction``, ``share``), ``total_absorbed``, ``absorptance`` (from ``response``),
    ``closure`` (their difference; below 1e-6 for a correct engine), ``reflectance`` and ``transmittance``. Roughness scatter (TIS) is not
    included: it is a surface property of the core mirror, not of the layer matrices. ``overrides``: layer rules passed to :func:`field_map` and :func:`response` (an ``extinction`` rule moves
    the absorbed fraction of its layer; ``ultrafast.build.override("coating:*", "extinction", 1e-4, mode="add", layer="H")``).
    Example: ``layer_loss_budget(stack, 1.03e-6, overrides=[b.override("coating:*", "extinction", 1e-4, mode="add", layer="H")])``."""
    fm = field_map(stack, wavelength_m, aoi_deg=aoi_deg, pol=pol, points_per_layer=4, overrides=overrides)
    r = response(stack, [wavelength_m], aoi_deg=aoi_deg, pol=pol, overrides=overrides)[pol]
    rows = [{"name": l["material"], "thickness_m": float(l["thickness_m"]), "absorbed_fraction": float(l["absorbed_fraction"])} for l in fm["layers"]]
    total = float(sum(x["absorbed_fraction"] for x in rows))
    for x in rows:
        x["share"] = x["absorbed_fraction"] / total if total > 0 else 0.0
    a = float(r["absorptance"][0])
    return {"layers": rows, "total_absorbed": total, "absorptance": a, "closure": total - a, "reflectance": float(r["reflectance"][0]),
            "transmittance": float(r["transmittance"][0])}


# ----------------------------------------------------------------------------------------------------------------------------------
# (7) LIDT ranking

#: Typical literature band gaps (eV) of common film materials, used only where the materials catalogue has no band gap. NOT verified against a primary source for the
#: films of any particular deposition process (amorphous films differ by up to ~1 eV from the crystal); replace them with your own values through
#: ``bandgap_ev`` for anything but a first look.
BANDGAP_EV_UNVERIFIED: Dict[str, float] = {"SiO2": 9.0, "MgF2": 11.0, "Al2O3": 7.0, "HfO2": 5.5, "ZrO2": 5.0, "Ta2O5": 4.2, "Nb2O5": 3.4, "TiO2": 3.2,
                                           "Sc2O3": 6.0, "Y2O3": 5.6}


@functools.lru_cache(maxsize=64)
def _catalogue_bandgap(name: str) -> Optional[Dict[str, Any]]:
    """The band gap of a catalogue material (``value_ev``, ``status``, ...) from ``coatings.material``, or None when the catalogue has none."""
    import ultrafast_coatings as co
    try:
        return co.material(name, [1.0e-6])["bandgap"]
    except Exception:
        return None


def lidt_ranking(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", pulse_s: float = 1e-12, *,
                 bandgap_ev: Optional[Mapping[str, float]] = None, damage_fluence_j_cm2: Optional[Mapping[str, float]] = None,
                 tau_exponent: float = 0.3, bandgap_exponent: float = 1.0, fluence_scale_j_cm2_per_ev: float = 1.0,
                 reference_pulse_s: float = 1e-12, overrides: OverrideRules = None) -> Dict[str, Any]:
    """Rank the layers by how early they would reach their damage threshold: a ranking tool, NOT a damage prediction.

    Model (``source``, returned as ``model_source``): the damage fluence of a layer is ``F_th = c Eg^p (tau / tau_ref)^q`` with ``q = tau_exponent`` =
    0.3, the scaling of the femtosecond to picosecond range, and ``Eg^p`` with ``p = bandgap_exponent`` = 1, the roughly linear growth of the threshold
    with the band gap, both from Mero et al., Phys. Rev. B 71, 115109 (2005) (bulk dielectrics, 25 fs to 1 ps; films, defects, coating process and
    wavelength shift absolute values by factors of several). The scale ``c`` (``fluence_scale_j_cm2_per_ev``, default 1) is arbitrary: only ratios
    between layers are meaningful until you calibrate it. A layer's ``damage_fluence_j_cm2`` entry (by layer name or material name) replaces the model.
    The field of each layer is ``peak_local_intensity_rel`` of :func:`field_map` (largest local |E|^2 over the incident one), so the incident fluence
    at which the layer reaches its threshold is ``F_th / peak``. Band gaps come from ``bandgap_ev`` (a mapping of layer or material name, in eV, status ``"user"``),
    else from the materials catalogue (status ``"catalogue (unverified)"`` etc., as the catalogue flags it), else from the table
    :data:`BANDGAP_EV_UNVERIFIED` of materials the catalogue lacks (flagged ``"table (unverified)"``); a layer with neither is flagged ``"missing"``
    and left out of the ranking.

    Returns ``ranking`` (layers, lowest allowed incident fluence first: ``index``, ``name``, ``peak_local_intensity_rel``, ``bandgap_ev``,
    ``bandgap_status``, ``damage_fluence_j_cm2``, ``allowed_incident_fluence_j_cm2``, ``relative_to_limit`` (1 for the limiting layer)),
    ``limiting`` (the first entry or None), ``unranked`` (layers without a band gap), ``model_source`` and ``disclaimer``.

    ``overrides``: layer rules passed to :func:`field_map`, so the field in each layer is that of the ruled stack (``ultrafast.build.override(
    "coating:*", "index", 0.01, mode="add", layer="H")``; docs/reference/overriding.md); band gaps and thresholds are not changed by a rule.
    Example: ``lidt_ranking(stack, 1.03e-6, overrides=[b.override("coating:*", "index", 0.01, mode="add", layer="H")])["limiting"]``."""
    layers = _layers(stack)
    fm = field_map(stack, wavelength_m, aoi_deg=aoi_deg, pol=pol, points_per_layer=64, overrides=overrides)
    bg = dict(bandgap_ev or {})
    fth = dict(damage_fluence_j_cm2 or {})
    rows, unranked = [], []
    for i, (spec, fl) in enumerate(zip(layers, fm["layers"])):
        mat = spec["material"]
        keys = [spec["name"]] + ([mat, re.sub(r"_film$", "", mat)] if isinstance(mat, str) else [])
        peak = float(fl["peak_local_intensity_rel"])
        status, eg, f = "", None, None
        for k in keys:
            if k in fth:
                f, status = float(fth[k]), "user damage fluence"
                break
        if f is None:
            for k in keys:
                if k in bg:
                    eg, status = float(bg[k]), "user"
                    break
            if eg is None and isinstance(mat, str):
                cat = _catalogue_bandgap(mat)
                if cat is not None:
                    eg, status = cat["value_ev"], "catalogue (%s)" % cat["status"]
            if eg is None:
                for k in keys:
                    if k in BANDGAP_EV_UNVERIFIED:
                        eg, status = BANDGAP_EV_UNVERIFIED[k], "table (unverified)"
                        break
            if eg is not None:
                f = fluence_scale_j_cm2_per_ev * eg ** bandgap_exponent * (pulse_s / reference_pulse_s) ** tau_exponent
        entry = {"index": i, "name": spec["name"], "peak_local_intensity_rel": peak, "bandgap_ev": eg, "bandgap_status": status or "missing"}
        if f is None or peak <= 0:
            unranked.append(entry)
            continue
        entry.update({"damage_fluence_j_cm2": f, "allowed_incident_fluence_j_cm2": f / peak})
        rows.append(entry)
    rows.sort(key=lambda e: e["allowed_incident_fluence_j_cm2"])
    for e in rows:
        e["relative_to_limit"] = e["allowed_incident_fluence_j_cm2"] / rows[0]["allowed_incident_fluence_j_cm2"]
    return {"ranking": rows, "limiting": rows[0] if rows else None, "unranked": unranked,
            "model_source": "F_th = c Eg^p (tau/tau_ref)^q; q = 0.3 and F_th roughly linear in Eg from Mero et al. 2005, PRB 71, 115109; "
                           "c arbitrary unless calibrated; band gaps from the user or an unverified literature table",
            "disclaimer": "Ranking tool, not a damage prediction: absolute thresholds depend on the film, process, wavelength, spot size and defects."}
