# Coatings

Multilayer mirrors and anti-reflection coats: design and analysis with the [coatings plugin](../../plugins/coatings.md), and the
same stacks on the elements of a run ([surfaces and losses](../../reference/coatings.md)).

| start here | example |
|---|---|
| linear response | [Bragg mirror and AR coat](bragg-ar/README.md), [Gires-Tournois](gires-tournois/README.md), [chirped mirror](chirped-mirror-nonlinear/README.md) |
| manufacturing and measurement | [tolerances](monte-carlo-tolerance/README.md), [reverse engineering](coatings-reverse-engineering/README.md) |
| nonlinear | [cavity mirrors](nonlinear-mirror-mpc/README.md), [ellipse rotation](coating-in-ner/README.md), [Kerr lens](coating-kerr-lens/README.md), [AR-coated crystal](ar-coated-crystal/README.md) |
| time-dependent and thermal | [voltage over a capacitor stack](capacitor-stack-voltage/README.md), [thermal mirror](thermal-mirror/README.md) |

Surfaces that are not multilayer designs: [polarisation and coatings](../Components/polarization-coatings/README.md) and the
[Brewster polariser](../Components/brewster-polariser/README.md). The examples need the engine built with the `coatings` plugin
(`python3 python/tools/build_engine.py`).
