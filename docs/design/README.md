# docs/design: internal design documents

**This folder is for internal use: the people and agents developing UltrafastEngine. It is not user documentation.**
It is excluded from the documentation site (`mkdocs.yml`, `exclude_docs`), and user pages do not link into it. What a user needs
is in the rest of `docs/`: [capabilities and limitations](../capabilities.md), the [roadmap](../roadmap.md), the [testing page](../contributing/testing.md)
(with the verified status), and the reference pages.

| file | holds | kept current by |
|---|---|---|
| [architecture.md](architecture.md) | the current architecture in one page, the invariants a change must keep, and the design rationale of the Metal back-end and the propagated single-shot correlator; points to `docs/architecture/` for files and processes | whoever changes a layer or an invariant |
| [decisions.md](decisions.md) | every owner decision still in force, numbered, with its reason; superseded ones struck through with what replaced them; the rationale of the coatings and multipass-cell work | the session in which the owner decides |
| [limitations.md](limitations.md) | known limitations with their cause, a repro or test, and whether they are planned or accepted | every session that finds or removes one |
| [future-plugins.md](future-plugins.md) | designs that are not scheduled: separate plugins (coating design, crystal design, fibres) and larger core updates | when a design is refined or scheduled |
| [hardware-checklists.md](hardware-checklists.md) | step-by-step checks that need hardware the development machines may lack (GPU); Zemax has its own in `plugins/zemax/HARDWARE-CHECKLIST.md` | after each hardware run |
| [history.md](history.md) | what was built, stage by stage, with the key result and the open items of each stage | at the end of every session |

Rules:

* One fact lives in one file. The public roadmap (`docs/roadmap.md`, copied to `ROADMAP.md`) is the user-facing summary of
  `future-plugins.md`; `docs/capabilities.md` is the user-facing summary of `limitations.md`.
* An open item lives in `limitations.md` (a limit of the engine) or `future-plugins.md` (a design that is not scheduled). Scheduled work
  is not recorded here; `history.md` records what was built.
* Rules of `CLAUDE.md` apply: physics changes need an analytic or published reference in a test; a disagreement is a finding, never tuned away;
  tags, releases and PyPI uploads only on the owner's explicit go-ahead.
