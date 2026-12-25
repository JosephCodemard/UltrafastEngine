"""Bulk propagation, backward waves and free-space gaps.

Each CapWords name is an alias of a snake_case builder in :mod:`ultrafast.build` (the same function: signature, typed
return value and docstring are unchanged, so autocompletion is the same).
"""
from ..build import (bulk, bidirectional, gap)

Bulk = bulk
Bidirectional = bidirectional
Gap = gap

__all__ = ["Bulk", "Bidirectional", "Gap", "bulk", "bidirectional", "gap"]
