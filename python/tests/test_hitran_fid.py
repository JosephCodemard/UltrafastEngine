"""The request of the hitran FID diagnostics (the physics is tested in C#: HitranFidTests)."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "plugins" / "hitran" / "python"))
import ultrafast_hitran as hit  # noqa: E402


def test_fid_request_carries_every_option():
    air = hit.air(humidity=0.45)
    r = hit.fid_request(air, 10.0, {"centerWavelengthM": 1.03e-6, "durationFwhmS": 1e-13}, window_s=2e-9, windows_s=[(1e-11, 1e-10)],
                        bands=[{"name": "w", "rangeNm": [930, 980]}], pressures_pa=[1e5, 2e5], fit_window_s=(1e-11, 5e-11))
    assert r["command"] == "hitran.fid" and r["lengthM"] == 10.0 and r["windowS"] == 2e-9
    assert r["windowsS"] == [[1e-11, 1e-10]] and r["fitWindowS"] == [1e-11, 5e-11]
    assert r["bands"][0]["rangeNm"] == [930, 980] and r["pressuresPa"] == [1e5, 2e5]
    assert r["air"]["kind"] == "hitran" and "dtS" not in r
