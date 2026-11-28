#!/usr/bin/env python3
"""
Builds Tsume's Classic RTSS overlay: an MSI Afterburner-style text layout (colored group labels,
large green values, small units) for RTSS's OverlayEditor plugin.

Writes src/Tsume.App/Overlays/Classic/classic_tsume.ovl and classic_tsume_atlas.png.

Each level has exactly the same bounding box as the matching Essential level (see
RtssOverlayMetrics.GetSize), so Tsume's placement, snapping and touch-drag code works unchanged for
both themes. Like Essential, every layer is gated on TSUME_OVERLAY_LEVEL and positioned from
TSUME_POS_X / TSUME_POS_Y, so levels and placement switch live without restarting RTSS.

The atlas is a single translucent black rectangle. Each level's backing box crops its own size
from the top-left corner, so no image is ever stretched.

Uses only the Python standard library. Run from anywhere: python3 tools/build-classic-overlay.py
"""

import struct
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = ROOT / "src" / "Tsume.App" / "Overlays" / "Classic"
OVL_NAME = "classic_tsume.ovl"
ATLAS_NAME = "classic_tsume_atlas.png"

# Bounding boxes; must match RtssOverlayMetrics.GetSize for Fps, Bar, Detailed and Full.
SIZES = {1: (72, 72), 2: (452, 72), 3: (686, 93), 4: (225, 464)}

# Backing box colour (RGBA). Light enough to keep the classic "text over the game" look.
BOX_RGBA = (0, 0, 0, 96)

# Afterburner-style palette.
CPU = "3399FF"       # blue group labels
GPU = "FFD800"       # yellow group labels
FPS = "40FF40"       # green frame-rate labels
VALUE = "40FF40"     # green values and units
NEUTRAL = "E0E0E0"   # labels that belong to no group
TEMP_VALUE = f"{VALUE},,1,FF9F0A,1,2,FF453A,2,(Temperature tier,1)"  # green, orange at warn, red at hot

DEFAULT_POS = 24     # fallback position when Tsume has not published TSUME_POS_X / TSUME_POS_Y
UNIT_RISE = 4        # small units sit this far below the top of a large row, like superscripts
BIG_H = 36           # extent height for 28 px (Size=200) text
SMALL_H = 19         # extent height for 14 px text

# Data sources shared with the Essential layout (same names, so the two layouts read the same data).
BASE_SOURCES = [
    ("Tsume level 1 visible", "", "%.0f", "x == 1", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("Tsume level 2 visible", "", "%.0f", "x == 2", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("Tsume level 3 visible", "", "%.0f", "x == 3", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("Tsume level 4 visible", "", "%.0f", "x == 4", "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("CPU temperature", "°C", "", "", "AIDA", "TSUME_CPU_TEMP"),
    ("CPU power", "W", "", "", "AIDA", "TSUME_CPU_POWER"),
    ("CPU clock", "GHz", "%.2f", "x / 1000", "AIDA", "TSUME_CPU_CLOCK"),
    ("GPU1 power", "W", "", "", "AIDA", "TSUME_GPU_POWER"),
    ("GPU1 memory usage", "GB", "%.1f", "x / 1024", "AIDA", "TSUME_GPU_VRAM"),
    ("Temp warn threshold", "°C", "%.0f", "validate(x) ? x : 75", "AIDA", "TSUME_TEMP_WARN"),
    ("Temp hot threshold", "°C", "%.0f", "validate(x) ? x : 85", "AIDA", "TSUME_TEMP_HOT"),
    ("Temperature tier", "", "%.0f",
     'validate("CPU temperature") ? ("CPU temperature" >= "Temp hot threshold" ? 2 : '
     '("CPU temperature" >= "Temp warn threshold" ? 1 : 0)) : 0',
     "AIDA", "TSUME_OVERLAY_LEVEL"),
    ("CPU usage", "%", "", "", "HAL", "CPU usage"),
    ("GPU1 usage", "%", "", "", "HAL", "GPU1 usage"),
    ("GPU clock", "GHz", "%.2f", "x / 1000", "HAL", "GPU1 clock"),
    ("RAM usage", "GB", "%.1f", "x / 1024", "HAL", "RAM usage"),
    ("Framerate 1 Low", "FPS", "%.0f", '1000 / percentile("Frametime", 99)', "HAL", "Stub"),
    ("Framerate 01 Low", "FPS", "%.0f", '1000 / percentile("Frametime", 99.9)', "HAL", "Stub"),
]


class Layout:
    def __init__(self):
        self.layers = []
        self.offsets_x = set()
        self.offsets_y = set()

    def _pos(self, x, y):
        self.offsets_x.add(x)
        self.offsets_y.add(y)
        return f"<P=%PX_{x}%,%PY_{y}%>"

    def add(self, level, name, x, y, body, color=None, size=None):
        index = len(self.layers)
        lines = [
            f"Name={name}",
            f"VisibilitySource=Tsume level {level} visible",
            f"Text={self._pos(x, y)}<L{index}>{body}",
            "PositionX=0",
            "PositionY=0",
            "ExtentX=0",
            "ExtentY=0",
            "ExtentOrigin=0",
        ]
        if size is not None:
            lines.append(f"Size={size}")
        if color is not None:
            lines.append(f"TextColor={color}")
        self.layers.append(lines)

    def box(self, level):
        w, h = SIZES[level]
        self.add(level, "Box", 0, 0, f"<E={w},{h}><I={w},{h},0,0,{w},{h}>")

    def label(self, level, text, x, y, color):
        self.add(level, f"{text} label", x, y, text, color=color, size=200)

    def value(self, level, name, source, x, y, width, unit=None, unit_gap=3, color=VALUE):
        """Large value right-aligned in [x, x + width), with an optional small unit after it."""
        self.add(level, name, x, y, f"<E={width},{BIG_H},2>{source}\\r", color=color, size=200)
        if unit:
            self.add(level, f"{name} unit", x + width + unit_gap, y + UNIT_RISE, unit, color=VALUE)


def build_layout():
    o = Layout()

    # Level 1, FPS (72 x 72): the frame rate, with "FPS" under it.
    o.box(1)
    o.add(1, "FPS", 0, 10, f"<E=72,{BIG_H},4>%Framerate%\\r", color=VALUE, size=200)
    o.add(1, "FPS unit", 0, 44, f"<E=72,{SMALL_H},4>FPS\\r", color=VALUE)

    # Level 2, Bar (452 x 72): two rows.
    #   CPU  usage %  power W  |  frame rate FPS  1% low
    #   GPU  usage %  power W  |  temperature °C  frametime ms
    o.box(2)
    top, bottom = 6, 36
    o.label(2, "CPU", 10, top, CPU)
    o.value(2, "CPU usage", "%CPU usage%", 66, top, 54, "%")
    o.value(2, "CPU power", "%CPU power%", 150, top, 60, "W")
    o.value(2, "FPS", "%Framerate%", 262, top, 62, "FPS")
    o.value(2, "1% low", "%Framerate 1 Low%", 366, top, 54, "1%")
    o.label(2, "GPU", 10, bottom, GPU)
    o.value(2, "GPU usage", "%GPU1 usage%", 66, bottom, 54, "%")
    o.value(2, "GPU power", "%GPU1 power%", 150, bottom, 60, "W")
    o.value(2, "Temperature", "%CPU temperature%", 262, bottom, 62, "°C", color=TEMP_VALUE)
    o.value(2, "Frametime", "<FT>", 366, bottom, 54, "ms")

    # Level 3, Detail (686 x 93): three rows, like Afterburner's default OSD.
    #   CPU  usage %   clock GHz   power W   temperature °C   RAM GB
    #   GPU  usage %   clock GHz   power W                    VRAM GB
    #   FPS  rate FPS  frametime   1% low    0.1% low         frametime graph
    o.box(3)
    rows = (0, 30, 60)
    c1, c2, c3, c4, c5 = 76, 180, 294, 400, 506
    o.label(3, "CPU", 10, rows[0], CPU)
    o.value(3, "CPU usage", "%CPU usage%", c1, rows[0], 60, "%")
    o.value(3, "CPU clock", "%CPU clock%", c2, rows[0], 66, "GHz")
    o.value(3, "CPU power", "%CPU power%", c3, rows[0], 60, "W")
    o.value(3, "Temperature", "%CPU temperature%", c4, rows[0], 60, "°C", color=TEMP_VALUE)
    o.value(3, "RAM", "%RAM usage%", c5, rows[0], 70, "GB")
    o.label(3, "GPU", 10, rows[1], GPU)
    o.value(3, "GPU usage", "%GPU1 usage%", c1, rows[1], 60, "%")
    o.value(3, "GPU clock", "%GPU clock%", c2, rows[1], 66, "GHz")
    o.value(3, "GPU power", "%GPU1 power%", c3, rows[1], 60, "W")
    o.value(3, "VRAM", "%GPU1 memory usage%", c5, rows[1], 70, "GB")
    o.label(3, "FPS", 10, rows[2], FPS)
    o.value(3, "FPS", "%Framerate%", c1, rows[2], 60, "FPS")
    o.value(3, "Frametime", "<FT>", c2, rows[2], 66, "ms")
    o.value(3, "1% low", "%Framerate 1 Low%", c3, rows[2], 60, "1%")
    o.value(3, "0.1% low", "%Framerate 01 Low%", c4, rows[2], 60, "0.1%")
    o.add(3, "Frametime graph", c5, rows[2] + 8, "<E=170,22><G=Frametime,0,0,1,0,40,0>", color=VALUE)

    # Level 4, Full (225 x 464): one reading per row, grouped like Afterburner.
    o.box(4)
    label_x, value_x, value_w = 8, 88, 74
    full_rows = [
        ("FPS", FPS, "FPS", "%Framerate%", None, 4),
        ("1%", FPS, "1% low", "%Framerate 1 Low%", "FPS", 34),
        ("0.1%", FPS, "0.1% low", "%Framerate 01 Low%", "FPS", 64),
        ("FT", FPS, "Frametime", "<FT>", "ms", 94),
        ("CPU", CPU, "CPU usage", "%CPU usage%", "%", 160),
        ("CLK", CPU, "CPU clock", "%CPU clock%", "GHz", 190),
        ("PWR", CPU, "CPU power", "%CPU power%", "W", 220),
        ("RAM", CPU, "RAM", "%RAM usage%", "GB", 250),
        ("GPU", GPU, "GPU usage", "%GPU1 usage%", "%", 284),
        ("CLK", GPU, "GPU clock", "%GPU clock%", "GHz", 314),
        ("PWR", GPU, "GPU power", "%GPU1 power%", "W", 344),
        ("MEM", GPU, "VRAM", "%GPU1 memory usage%", "GB", 374),
        ("TEMP", NEUTRAL, "Temperature", "%CPU temperature%", "°C", 408),
    ]
    for text, color, name, source, unit, y in full_rows:
        o.label(4, text, label_x, y, color)
        value_color = TEMP_VALUE if name == "Temperature" else VALUE
        o.value(4, name, source, value_x, y, value_w, unit, color=value_color)
    o.add(4, "Frametime graph", label_x, 130, "<E=209,22><G=Frametime,0,0,1,0,40,10>", color=VALUE)

    return o


def position_sources(axis, offsets):
    name, source_id = ("PX", "TSUME_POS_X") if axis == "x" else ("PY", "TSUME_POS_Y")
    sources = []
    for offset in sorted(offsets):
        formula = (f"validate(x) ? x : {DEFAULT_POS}" if offset == 0
                   else f"(validate(x) ? x : {DEFAULT_POS}) + {offset}")
        sources.append((f"{name}_{offset}", "", "%.0f", formula, "AIDA", source_id))
    return sources


def write_ovl(layout):
    sources = BASE_SOURCES + position_sources("x", layout.offsets_x) + position_sources("y", layout.offsets_y)
    if len(layout.layers) > 256:
        raise SystemExit(f"{len(layout.layers)} layers is over OverlayEditor's limit of 256")

    lines = [
        "[Master]", "Implementation=2", "FontFace=Segoe UI", "FontHeight=-14", "FontWeight=700", "ZoomRatio=1",
        "[Settings]", "Name=Tsume Classic", "EnvVars=", "RefreshPeriod=1000", "LockUserSettings=1",
        f"EmbeddedImage={ATLAS_NAME}", "PingAddr=127.0.0.1",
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


def write_atlas():
    width = max(w for w, _ in SIZES.values())
    height = max(h for _, h in SIZES.values())
    row = b"\x00" + bytes(BOX_RGBA) * width
    raw = row * height

    def chunk(kind, data):
        body = kind + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    png = (b"\x89PNG\r\n\x1a\n"
           + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
           + chunk(b"IDAT", zlib.compress(raw, 9))
           + chunk(b"IEND", b""))
    (OUT_DIR / ATLAS_NAME).write_bytes(png)
    return width, height


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    layout = build_layout()
    source_count, layer_count = write_ovl(layout)
    width, height = write_atlas()
    print(f"Classic -> {OVL_NAME} ({source_count} sources, {layer_count}/256 layers) + {ATLAS_NAME} ({width}x{height})")


if __name__ == "__main__":
    main()
