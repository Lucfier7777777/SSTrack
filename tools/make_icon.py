"""Generate the SSTrack application icon (multi-resolution .ico + preview PNG)."""
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"
ASSETS.mkdir(exist_ok=True)

S = 1024


def gradient(size, top_left, bottom_right):
    """Diagonal linear gradient as an RGBA image."""
    y, x = np.mgrid[0:size, 0:size].astype(np.float32)
    t = (x + y) / (2.0 * (size - 1))
    tl = np.array(top_left, dtype=np.float32)
    br = np.array(bottom_right, dtype=np.float32)
    rgb = tl[None, None, :] * (1.0 - t[..., None]) + br[None, None, :] * t[..., None]
    alpha = np.full((size, size, 1), 255, dtype=np.float32)
    return Image.fromarray(np.concatenate([rgb, alpha], axis=2).astype(np.uint8), "RGBA")


def rounded_mask(size, box, radius):
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle(box, radius=radius, fill=255)
    return mask


def main():
    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    # ---- Gradient tile -------------------------------------------------
    tile_box = (64, 64, 960, 960)
    grad = gradient(S, (104, 158, 255), (118, 86, 255))
    tile_mask = rounded_mask(S, tile_box, 214)

    # Soft top-left sheen on the tile.
    sheen = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(sheen).ellipse((-260, -420, 780, 420), fill=(255, 255, 255, 46))
    sheen.putalpha(Image.composite(sheen.getchannel("A"), Image.new("L", (S, S), 0), tile_mask))
    grad = Image.alpha_composite(grad, sheen)
    canvas.paste(grad, (0, 0), tile_mask)

    # ---- Back card -----------------------------------------------------
    back = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(back).rounded_rectangle((238, 238, 690, 690), radius=82, fill=(255, 255, 255, 108))
    # Subtle shadow under the front card.
    shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((300, 326, 806, 802), radius=90, fill=(24, 24, 78, 88))
    shadow = shadow.filter(ImageFilter.GaussianBlur(26))
    canvas = Image.alpha_composite(canvas, Image.composite(shadow, Image.new("RGBA", (S, S), (0, 0, 0, 0)), tile_mask))
    canvas = Image.alpha_composite(canvas, back)

    # ---- Front card ----------------------------------------------------
    front = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    fd = ImageDraw.Draw(front)
    fd.rounded_rectangle((322, 296, 802, 776), radius=96, fill=(255, 255, 255, 255))

    # Thumbnail inside the front card.
    thumb = gradient(S, (112, 170, 255), (132, 102, 255)).convert("RGBA")
    thumb_mask = rounded_mask(S, (386, 360, 738, 590), 48)
    font = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    fdraw = ImageDraw.Draw(font)
    # Little "sun" and mountain ridge: reads as a screenshot/photo thumbnail.
    fdraw.ellipse((640, 400, 696, 456), fill=(255, 255, 255, 235))
    fdraw.polygon([(386, 590), (498, 452), (590, 548), (646, 492), (738, 590)], fill=(255, 255, 255, 225))
    fdraw.polygon([(386, 590), (540, 524), (738, 590)], fill=(214, 227, 255, 235))
    thumb = Image.alpha_composite(thumb, font)
    front.paste(thumb, (0, 0), thumb_mask)

    # Text lines below the thumbnail.
    fd.rounded_rectangle((386, 636, 682, 670), radius=17, fill=(74, 89, 138, 235))
    fd.rounded_rectangle((386, 698, 594, 724), radius=13, fill=(164, 174, 204, 235))

    canvas = Image.alpha_composite(canvas, front)

    # Save a large preview.
    preview = canvas.resize((256, 256), Image.Resampling.LANCZOS)
    preview.save(ASSETS / "app-preview.png")

    # Pillow's ICO writer downsamples the base image for each requested size.
    canvas.resize((256, 256), Image.Resampling.LANCZOS).save(
        ASSETS / "app.ico",
        format="ICO",
        sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)],
    )
    print("Wrote", ASSETS / "app.ico")


if __name__ == "__main__":
    main()
