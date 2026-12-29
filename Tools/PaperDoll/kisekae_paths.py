#!/usr/bin/env python3
"""Where the importer finds the original kisekae installation and the SWF decoders.

The decoders come from the reverse-engineering workspace (`extract.py` reuses the SHAPE decoder that
was validated bit-exactly against FFDec across 21,179 shapes rather than growing a second copy that
would drift), so both roots are named here and can be overridden by environment variable:

    KISEKAE_WORKSPACE   the analysis workspace; its `out/` holds `_collect.py` and `_shapes.py`
                        (default: D:\\workspace\\kisekae)
    KISEKAE_SWF         the directory holding the 39 asset libraries (default: the `k_kisekae2_swf`
                        folder under the installed application)
"""

from __future__ import annotations

import os

WORKSPACE = os.environ.get("KISEKAE_WORKSPACE", r"D:\workspace\kisekae")
SWF_DIR = os.environ.get(
    "KISEKAE_SWF",
    r"D:\Program Files (x86)\kisekae2\k_kisekae2_swf",
)

#: The analysis workspace's decoder modules.
DECODER_DIR = os.path.join(WORKSPACE, "out")
