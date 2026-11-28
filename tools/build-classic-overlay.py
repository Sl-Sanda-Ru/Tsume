#!/usr/bin/env python3
"""
Builds Tsume's Classic RTSS overlay: the stock MSI Afterburner on-screen display look, as an
OverlayEditor layout covering Tsume's four overlay levels.

Writes src/Tsume.App/Overlays/Classic/classic_tsume.ovl.

The look follows Afterburner's default "modern" OSD layout and RTSS's default Global profile:
  - Unispace font, values in RTSS's default orange (FF8000), framerate values in white.
  - Group names coloured per group: GPU 008040, CPU and RAM 0080C0, the 3D API (framerate) C08080.
  - Units at half size raised to the top of the line, and the GPU index as a half-size subscript.
  - Values right-aligned in a fixed column, alarms (hot temperature) in red.
  - No background box: RTSS's default text outline keeps it readable.
Nothing from Afterburner or RTSS is copied; only those colours and sizes are reproduced.

Each level has exactly the same bounding box as the matching Essential level (see
RtssOverlayMetrics.GetSize), so Tsume's placement, snapping and touch-drag work unchanged. The first
layer of each level is an empty extent of that size, which is how Tsume finds the overlay on screen.
Like Essential, every layer is gated on TSUME_OVERLAY_LEVEL and positioned from TSUME_POS_X /
TSUME_POS_Y, so levels and placement switch live without restarting RTSS.

Uses only the Python standard library. Run from anywhere: python3 tools/build-classic-overlay.py
"""

from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "Tsume.App" / "Overlays" / "Classic"
OVL_NAME = "classic_tsume.ovl"

# Bounding boxes; must match RtssOverlayMetrics.GetSize for Fps, Bar, Detailed and Full.
SIZES = {1: (72, 72), 2: (452, 72), 3: (686, 93), 4: (225, 464)}

# RTSS draws its default OSD in Unispace 9 px at zoom 2; OverlayEditor draws it directly at 18 px.
FONT_FACE = "Unispace"
FONT_HEIGHT = 18
CHAR_W = 11          # Unispace advance at 18 px (monospaced)
LINE_H = 23          # extent height of one 18 px line
UNIT_FIELD = 28      # Afterburner's units field: 5 characters at half size
ITEM_GAP = 8         # space after a unit field before the next value

# Afterburner's default palette (OSDLayout "modern") and RTSS's default base colour.
GROUP_GPU = "008040"
GROUP_CPU = "0080C0"
GROUP_API = "C08080"
VALUE = "FF8000"
VALUE_FPS = "FFFFFF"
TEMP_VALUE = f"{VALUE},,2,FF0000,2,(Temperature tier,1)"   # orange, red once Tsume's hot threshold is reached

DEFAULT_POS = 24     # fallback position when Tsume has not published TSUME_POS_X / TSUME_POS_Y

SOURCES = [
    ("Tsume level 1 visible", "", "%.0f", "x == 1", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("Tsume level 2 visible", "", "%.0f", "x == 2", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("Tsume level 3 visible", "", "%.0f", "x == 3", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("Tsume level 4 visible", "", "%.0f", "x == 4", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("CPU temperature", "°C", "%.0f", "", "AIDA", "TSUME_CPU_TEMP"),
    ("CPU power", "W", "%.0f", "", "AIDA", "TSUME_CPU_POWER"),
    ("CPU clock", "MHz", "%.0f", "", "AIDA", "TSUME_CPU_CLOCK"),
    ("GPU1 power", "W", "%.0f", "", "AIDA", "TSUME_GPU_POWER"),
    ("GPU1 memory usage", "MB", "%.0f", "", "AIDA", "TSUME_GPU_VRAM"),
    ("Temp warn threshold", "°C", "%.0f", "validate(x) ? x : 75", "AIDA", "TSUME_TEMP_WARN"),
    ("Temp hot threshold", "°C", "%.0f", "validate(x) ? x : 85", "AIDA", "TSUME_TEMP_HOT"),
    ("Temperature tier", "", "%.0f",
     'validate("CPU temperature") ? ("CPU temperature" >= "Temp hot threshold" ? 2 : '
     '("CPU temperature" >= "Temp warn threshold" ? 1 : 0)) : 0',
     "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("CPU usage", "%", "%.0f", "", "HAL", "CPU usage"),
    ("GPU1 usage", "%", "%.0f", "", "HAL", "GPU1 usage"),
    ("GPU1 clock", "MHz", "%.0f", "", "HAL", "GPU1 clock"),
    ("RAM usage", "MB", "%.0f", "", "HAL", "RAM usage"),
    ("Framerate 1 Low", "FPS", "%.0f", '1000 / percentile("Frametime", 99)', "HAL", "Stub"),
    ("Framerate 01 Low", "FPS", "%.0f", '1000 / percentile("Frametime", 99.9)', "HAL", "Stub"),
]

# Group labels, as Afterburner names them (GPU and MEM carry the adapter index as a subscript).
GPU_LABEL = "GPU<S=-50>1<S>"
MEM_LABEL = "MEM<S=-50>1<S>"

# Readings: (layer name, source macro, value width in characters, unit, value colour, unit colour).
GPU_USAGE = ("GPU usage", "%GPU1 usage%", 4, "%", VALUE, VALUE)
GPU_CLOCK = ("GPU clock", "%GPU1 clock%", 4, "MHz", VALUE, VALUE)
GPU_POWER = ("GPU power", "%GPU1 power%", 4, "W", VALUE, VALUE)
VRAM = ("VRAM", "%GPU1 memory usage%", 5, "MB", VALUE, VALUE)
CPU_USAGE = ("CPU usage", "%CPU usage%", 4, "%", VALUE, VALUE)
CPU_TEMP = ("Temperature", "%CPU temperature%", 4, "°C", TEMP_VALUE, VALUE)
CPU_CLOCK = ("CPU clock", "%CPU clock%", 4, "MHz", VALUE, VALUE)
CPU_POWER = ("CPU power", "%CPU power%", 4, "W", VALUE, VALUE)
RAM = ("RAM", "%RAM usage%", 5, "MB", VALUE, VALUE)
FPS = ("Framerate", "%Framerate%", 4, "FPS", VALUE_FPS, VALUE_FPS)
FRAMETIME = ("Frametime", "<FT>", 4, "ms", VALUE_FPS, VALUE_FPS)
LOW_1 = ("1% low", "%Framerate 1 Low%", 4, "1%", VALUE_FPS, VALUE_FPS)
LOW_01 = ("0.1% low", "%Framerate 01 Low%", 4, "0.1%", VALUE_FPS, VALUE_FPS)


class Layout:
    def __init__(self):
        self.layers = []
        self.offsets_x = set()
        self.offsets_y = set()

    def add(self, level, name, x, y, body, color=None):
        x, y = int(round(x)), int(round(y))
        self.offsets_x.add(x)
        self.offsets_y.add(y)
        index = len(self.layers)
        lines = [
            f"Name={name}",
            f"VisibilitySource=Tsume level {level} visible",
            f"Text=<P=%PX_{x}%,%PY_{y}%><L{index}>{body}",
            "PositionX=0",
            "PositionY=0",
            "ExtentX=0",
            "ExtentY=0",
            "ExtentOrigin=0",
        ]
        if color is not None:
            lines.append(f"TextColor={color}")
        self.layers.append(lines)

    def bounds(self, level):
        """Empty extent the size of the level: Tsume finds the drawn overlay by this tag."""
        w, h = SIZES[level]
        self.add(level, "Bounds", 0, 0, f"<E={w},{h}>")

    def label(self, level, markup, x, y, color, width=6 * CHAR_W, align=None):
        tag = f"<E={width},{LINE_H},{align}>" if align is not None else f"<E={width},{LINE_H}>"
        self.add(level, "Group name", x, y, f"{tag}{markup}\\r", color=color)

    def reading(self, level, reading, x, y):
        """A right-aligned value and its raised half-size unit; returns where the next reading starts."""
        name, source, chars, unit, value_color, unit_color = reading
        width = chars * CHAR_W
        self.add(level, name, x, y, f"<E={width},{LINE_H},2>{source}\\r", color=value_color)
        self.add(level, f"{name} units", x + width + 2, y, f"<S=50>{unit}<S>", color=unit_color)
        return x + width + 2 + UNIT_FIELD + ITEM_GAP

    def row(self, level, y, label, label_color, readings, x=0):
        self.label(level, label, x, y, label_color)
        cursor = x + 6 * CHAR_W + 6
        for reading in readings:
            cursor = self.reading(level, reading, cursor, y)
        return cursor

    def graph(self, level, x, y, width, height, color):
        self.add(level, "Frametime graph", x, y, f"<E={width},{height}><G=Frametime,0,0,1,0,40,0>", color=color)


def build_layout():
    o = Layout()

    # Level 1, FPS (72 x 72): the 3D API over the frame rate.
    o.bounds(1)
    o.label(1, "<API>", 0, 12, GROUP_API, width=72, align=4)
    o.reading(1, FPS, 2, 36)

    # Level 2, Bar (452 x 72): GPU, CPU and framerate lines.
    o.bounds(2)
    o.row(2, 2, GPU_LABEL, GROUP_GPU, [GPU_USAGE, GPU_CLOCK, GPU_POWER])
    o.row(2, 25, "CPU", GROUP_CPU, [CPU_USAGE, CPU_TEMP, CPU_CLOCK, CPU_POWER])
    o.row(2, 48, "<API>", GROUP_API, [FPS, FRAMETIME])

    # Level 3, Detail (686 x 93): adds VRAM, RAM, the lows and a frametime graph.
    o.bounds(3)
    o.row(3, 0, GPU_LABEL, GROUP_GPU, [GPU_USAGE, GPU_CLOCK, GPU_POWER, VRAM])
    o.row(3, 23, "CPU", GROUP_CPU, [CPU_USAGE, CPU_TEMP, CPU_CLOCK, CPU_POWER, RAM])
    o.row(3, 46, "<API>", GROUP_API, [FPS, FRAMETIME, LOW_1, LOW_01])
    o.graph(3, 6 * CHAR_W + 6, 71, 320, 20, GROUP_API)

    # Level 4, Full (225 x 464): one reading per line, group name on each group's first line.
    # Its default anchor is the right edge, so the column sits against the right of the box.
    o.bounds(4)
    x = 56
    pitch = 32
    groups = [
        (GPU_LABEL, GROUP_GPU, [GPU_USAGE, GPU_CLOCK, GPU_POWER]),
        (MEM_LABEL, GROUP_GPU, [VRAM]),
        ("CPU", GROUP_CPU, [CPU_USAGE, CPU_TEMP, CPU_CLOCK, CPU_POWER]),
        ("RAM", GROUP_CPU, [RAM]),
        ("<API>", GROUP_API, [FPS, FRAMETIME, LOW_1, LOW_01]),
    ]
    y = 6
    for label, color, readings in groups:
        o.label(4, label, x, y, color)
        for reading in readings:
            # Five-character values (MB) start one character earlier so every unit lines up.
            value_x = x + 6 * CHAR_W + 6 + (5 - reading[2]) * CHAR_W
            o.reading(4, reading, value_x, y)
            y += pitch
    o.graph(4, x, y + 4, 225 - x - 4, 22, GROUP_API)

    return o


def position_sources(axis, offsets):
    name, source_id = ("PX", "TSUME_POS_X") if axis == "x" else ("PY", "TSUME_POS_Y")
    sources = []
    for offset in sorted(offsets):
        formula = (f"validate(x) ? x : {DEFAULT_POS}" if offset == 0
                   else f"(validate(x) ? x : {DEFAULT_POS}) + {offset}")
        sources.append((f"{name}_{offset}", "", "%.0f", formula, "AIDA", source_id))
    return sources


def check_fits(layout):
    """Every positioned layer must start inside its level's box."""
    for lines in layout.layers:
        level = int(lines[1].rsplit(" ", 2)[1])
        text = lines[2]
        x = int(text.split("%PX_")[1].split("%")[0])
        y = int(text.split("%PY_")[1].split("%")[0])
        w, h = SIZES[level]
        if not (0 <= x < w and 0 <= y < h):
            raise SystemExit(f"{lines[0]} at {x},{y} is outside level {level} ({w}x{h})")


def write_ovl(layout):
    sources = SOURCES + position_sources("x", layout.offsets_x) + position_sources("y", layout.offsets_y)
    if len(layout.layers) > 256:
        raise SystemExit(f"{len(layout.layers)} layers is over OverlayEditor's limit of 256")
    check_fits(layout)

    lines = [
        "[Master]", "Implementation=2", f"FontFace={FONT_FACE}", f"FontHeight=-{FONT_HEIGHT}",
        "FontWeight=400", "ZoomRatio=1",
        "[Settings]", "Name=Tsume Classic", "EnvVars=", "RefreshPeriod=1000", "LockUserSettings=1",
        "EmbeddedImage=", "PingAddr=127.0.0.1",
        "[General]", f"Sources={len(sources)}", "Tables=0", f"Layers={len(layout.layers)}",
    ]
    for i, (name, units, fmt, formula, provider, source_id) in enumerate(sources):
        lines += [f"[Source{i}]", f"Name={name}", f"Units={units}", f"Format={fmt}",
                  f"Formula={formula}", f"Provider={provider}", f"ID={source_id}"]
    for i, layer in enumerate(layout.layers):
        lines += [f"[Layer{i}]"] + layer

    # Windows-1252, like the Essential layout, so OverlayEditor reads the degree sign correctly.
    (OUT_DIR / OVL_NAME).write_bytes(("\n".join(lines) + "\n").encode("cp1252"))
    return len(sources), len(layout.layers)


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    layout = build_layout()
    source_count, layer_count = write_ovl(layout)
    print(f"Classic -> {OVL_NAME} ({source_count} sources, {layer_count}/256 layers)")


if __name__ == "__main__":
    main()
