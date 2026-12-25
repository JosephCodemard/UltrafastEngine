"""Find the runnable Python blocks ("snippets") of a Markdown page: the Python tab of an example's "Run it" section.

A snippet is a ```python fence directly preceded by a marker line, at the same indentation (inside a content tab, four spaces)::

    === "Python"

        <!-- snippet -->
        ```python
        import ultrafast as uf
        ...
        ```

The marker is an HTML comment, so it does not show on the site. ``<!-- snippet slow -->`` marks a block that takes more than about a
minute at quick fidelity: ``python/tests/test_readme_snippets.py`` runs it only with ``ULTRAFAST_SLOW=1``. ``<!-- snippet hitran -->`` marks a
block that needs the HITRAN line files (H2O.par or H2O.csv, which the repository does not hold): it runs only where they are found
(``hitran_data_dir``), and ``build/example_check.py`` skips its page otherwise. Options combine (``<!-- snippet slow hitran -->``). Blank lines between the
marker and the fence are allowed; anything else is an error (a marker that does not mark a block). A ```python block without a marker
is not run (use that for fragments that are not complete programs).

    find_snippets(text) -> list[Snippet]     # raises SnippetError on a marker without its block or an unknown option
    Snippet(line, code, slow, hitran)        # line: 1-based line of the opening fence; code: dedented source
    hitran_data_dir(cwd=None) -> str | None  # where the engine finds H2O line data (cwd, $ULTRAFAST_HITRAN_DIR, ~/.ultrafast/hitran), or None

Used by ``python/tests/test_readme_snippets.py`` (runs every snippet at quick fidelity), ``build/example_lint.py`` (an example whose
``example.json`` has ``"python": true`` must have one) and ``build/example_check.py`` (runs them at the page's own fidelity and checks
the output the README quotes).
"""
from __future__ import annotations

import os
import re
import textwrap
from dataclasses import dataclass
from typing import List, Optional

MARKER = re.compile(r"^(?P<indent>[ \t]*)<!--\s*snippet(?P<opts>(?:\s+[\w-]+)*)\s*-->\s*$")
OPTIONS = {"slow", "hitran"}


class SnippetError(ValueError):
    pass


@dataclass
class Snippet:
    line: int        # 1-based line number of the opening ```python fence
    code: str        # the block's source, dedented
    slow: bool = False
    hitran: bool = False   # needs the HITRAN line files


def hitran_data_dir(cwd: Optional[str] = None) -> Optional[str]:
    """The folder where the hitran plugin would find the H2O lines (the order it searches: the working directory, $ULTRAFAST_HITRAN_DIR,
    ~/.ultrafast/hitran), or None when there are none."""
    for d in (cwd or os.getcwd(), os.environ.get("ULTRAFAST_HITRAN_DIR"), os.path.join(os.path.expanduser("~"), ".ultrafast", "hitran")):
        if d and any(os.path.isfile(os.path.join(d, "H2O" + ext)) for ext in (".par", ".csv")):
            return d
    return None


def find_snippets(text: str) -> List[Snippet]:
    lines = text.splitlines()
    out: List[Snippet] = []
    i = 0
    while i < len(lines):
        m = MARKER.match(lines[i])
        if not m:
            i += 1
            continue
        opts = m.group("opts").split()
        bad = [o for o in opts if o not in OPTIONS]
        if bad:
            raise SnippetError("line %d: unknown snippet option(s) %s (known: %s)" % (i + 1, ", ".join(bad), ", ".join(sorted(OPTIONS))))
        indent = m.group("indent")
        j = i + 1
        while j < len(lines) and not lines[j].strip():
            j += 1
        if j >= len(lines) or lines[j].rstrip() not in (indent + "```python", indent + "```py"):
            raise SnippetError("line %d: <!-- snippet --> must be followed by a ```python fence at the same indentation" % (i + 1))
        k = j + 1
        while k < len(lines) and lines[k].rstrip() != indent + "```":
            k += 1
        if k >= len(lines):
            raise SnippetError("line %d: the ```python block is not closed" % (j + 1))
        body = "\n".join(lines[j + 1:k])
        out.append(Snippet(line=j + 1, code=textwrap.dedent(body) + "\n", slow="slow" in opts, hitran="hitran" in opts))
        i = k + 1
    return out
