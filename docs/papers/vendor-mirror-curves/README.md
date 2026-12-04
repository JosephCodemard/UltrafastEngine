# Vendor mirror curves

Digitised manufacturer curves of two mirrors, used by the [coatings reverse-engineering example](../../examples/Components/coatings-reverse-engineering/README.md).
The two `PC1611` files have two columns and no header: wavelength in nm, then the value. The gold file has a header row, wavelength in µm and reflectance in per cent for P, S and unpolarised light.

| file | content |
|---|---|
| `PC1611-Reflectivity.csv` | reflectivity (per cent) of a chirped mirror, 800 to 1199 nm, about 1 nm steps; a 98.2 % dip at 1004 nm, 12 nm wide |
| `PC1611-GDD.csv` | group-delay dispersion (GDD, fs²) of the same mirror, 800 to 1199 nm |
| `TLGoldMirr-aoi45.csv` | reflectance of a gold mirror at 45° incidence, 0.35 µm upwards |

The curves were read from the vendor's published plots, so they carry digitising error of about a pixel width.
