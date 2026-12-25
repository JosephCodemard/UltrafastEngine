"""Pulses, beams and measured spectra: everything that describes the light entering a system.

    from ultrafast.sources import Pulse, GaussianBeam, MeasuredSpectrum

CapWords aliases of the builders in :mod:`ultrafast.build` (same functions, typed returns, docstrings).
"""
from .build import (aux_beam, cell_mode_beam, constant_beam, cw, gaussian_beam, initial_profile, measured_field, measured_spectrum, measured_spectrum_csv,
                    pedestal, profile_noise, profile_ripple, pulse, sampled_beam, tiles_profile)

Pulse = pulse
Cw = cw
MeasuredSpectrum = measured_spectrum
MeasuredSpectrumCsv = measured_spectrum_csv
MeasuredField = measured_field
Pedestal = pedestal
GaussianBeam = gaussian_beam
ConstantBeam = constant_beam
SampledBeam = sampled_beam
CellModeBeam = cell_mode_beam
AuxBeam = aux_beam
InitialProfile = initial_profile
ProfileRipple = profile_ripple
ProfileNoise = profile_noise
TilesProfile = tiles_profile

__all__ = ["Pulse", "Cw", "MeasuredSpectrum", "MeasuredSpectrumCsv", "MeasuredField", "Pedestal", "GaussianBeam", "ConstantBeam", "SampledBeam", "CellModeBeam", "AuxBeam",
           "InitialProfile", "ProfileRipple", "ProfileNoise", "TilesProfile", "pulse", "cw", "measured_spectrum", "measured_spectrum_csv", "measured_field", "pedestal",
           "gaussian_beam", "constant_beam", "sampled_beam", "cell_mode_beam", "aux_beam", "initial_profile", "profile_ripple", "profile_noise", "tiles_profile"]
