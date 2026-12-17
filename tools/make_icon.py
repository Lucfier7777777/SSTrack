"""Build assets/app.ico and assets/app-preview.png from assets/app-icon.svg.

The mark itself lives in SVG (assets/logo-mark.svg, assets/logo-mark-light.svg,
assets/app-icon.svg). This script rasterises the app icon with a locally installed
Chromium browser (Chrome, Edge or Brave) in headless mode, then writes:

  assets/app-preview.png   512 x 512 preview with transparency
  assets/app.ico           multi-resolution Windows icon (16 - 256 px)

Usage:
    python tools/make_icon.py
Set CHROME_PATH to point at a browser executable if it is not found automatically.
"""
from __future__ import annotations

import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"
SVG_PATH = ASSETS / "app-icon.svg"
ICO_PATH = ASSETS / "app.ico"
PREVIEW_PATH = ASSETS / "app-preview.png"

ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
RENDER_SIZE = 1024

BROWSER_CANDIDATES = [
    os.environ.get("CHROME_PATH", ""),
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe",
    shutil.which("google-chrome") or "",
    shutil.which("chromium") or "",
    shutil.which("chromium-browser") or "",
    shutil.which("chrome") or "",
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
]


def find_browser() -> str:
    for candidate in BROWSER_CANDIDATES:
        if candidate and Path(candidate).exists():
            return candidate
    raise SystemExit(
        "No Chromium browser found. Set CHROME_PATH to chrome.exe / msedge.exe / brave.exe."
    )


def render_svg_png(browser: str, svg: str, out_png: Path) -> None:
    html = (
        "<!doctype html><html><head><meta charset='utf-8'><style>"
        "html,body{margin:0;padding:0;background:transparent;overflow:hidden}"
        f"svg{{display:block;width:{RENDER_SIZE}px;height:{RENDER_SIZE}px}}"
        f"</style></head><body>{svg}</body></html>"
    )
    with tempfile.TemporaryDirectory(prefix="sstrack-icon-") as tmp:
        html_path = Path(tmp) / "icon.html"
        html_path.write_text(html, encoding="utf-8")
        args = [
            browser,
            "--headless=new",
            "--disable-gpu",
            "--hide-scrollbars",
            "--no-first-run",
            "--default-background-color=00000000",
            f"--window-size={RENDER_SIZE},{RENDER_SIZE}",
            "--force-device-scale-factor=1",
            f"--screenshot={out_png}",
            html_path.as_uri(),
        ]
        subprocess.run(
            args,
            check=False,
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            timeout=60,
        )
    if not out_png.exists() or out_png.stat().st_size == 0:
        raise SystemExit("Browser did not produce a screenshot for the icon.")


def main() -> None:
    if not SVG_PATH.exists():
        raise SystemExit(f"Missing {SVG_PATH}")
    browser = find_browser()
    svg = SVG_PATH.read_text(encoding="utf-8")
    with tempfile.TemporaryDirectory(prefix="sstrack-icon-work-") as tmp:
        big_png = Path(tmp) / "app-icon-1024.png"
        render_svg_png(browser, svg, big_png)
        big = Image.open(big_png).convert("RGBA")
        if big.size != (RENDER_SIZE, RENDER_SIZE):
            big = big.resize((RENDER_SIZE, RENDER_SIZE), Image.Resampling.LANCZOS)
        # Sanity check: corners must be transparent (proves the browser used a transparent backdrop).
        if big.getpixel((2, 2))[3] != 0:
            raise SystemExit(
                "Rendered icon has an opaque background; transparent headless rendering failed."
            )

        preview = big.resize((512, 512), Image.Resampling.LANCZOS)
        preview.save(PREVIEW_PATH, format="PNG", optimize=True)

        icon_base = big.resize((256, 256), Image.Resampling.LANCZOS)
        icon_base.save(ICO_PATH, format="ICO", sizes=[(s, s) for s in ICO_SIZES])

    print(f"Wrote {PREVIEW_PATH}")
    print(f"Wrote {ICO_PATH}")


if __name__ == "__main__":
    try:
        main()
    except subprocess.TimeoutExpired:
        print("Browser timed out while rendering the icon.", file=sys.stderr)
        sys.exit(1)
