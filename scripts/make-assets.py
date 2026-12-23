"""Draws LiangYiLiang's own icon: a little T-shirt hanging from a clothesline.

The artwork is created from scratch here with Pillow. Nothing is copied from
Tendedero's artwork, as required by the original project's license.
"""

from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "assets"
ASSETS.mkdir(exist_ok=True)
S = 1024


def lerp(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def points(coords):
    return [(round(x * S), round(y * S)) for x, y in coords]


def gradient_tile():
    """A handmade-looking lavender to warm pink tile."""
    small = 128
    start = (127, 148, 244)
    end = (246, 178, 213)
    tile = Image.new("RGBA", (small, small), (0, 0, 0, 0))
    px = tile.load()
    for y in range(small):
        for x in range(small):
            # Diagonal blend with a very gentle curved band of lightness.
            t = (x + y) / (2 * (small - 1))
            color = lerp(start, end, t)
            lift = max(0.0, 1.0 - (((x - 34) / 78) ** 2 + ((y - 25) / 70) ** 2))
            color = lerp(color, (255, 255, 255), lift * 0.11)
            px[x, y] = color + (255,)
    return tile.resize((S, S), Image.Resampling.BICUBIC)


def make_icon():
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    tile = gradient_tile()
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        (26, 26, S - 26, S - 26), radius=int(S * 0.225), fill=255
    )
    img.paste(tile, (0, 0), mask)
    draw = ImageDraw.Draw(img)

    # The clothesline: a soft sag with slightly thicker rounded ends.
    rope = points([(0.09, 0.205), (0.28, 0.235), (0.50, 0.252),
                   (0.72, 0.235), (0.91, 0.205)])
    draw.line(rope, fill=(255, 247, 229, 240), width=int(S * 0.020), joint="curve")
    for x, y in (rope[0], rope[-1]):
        r = S * 0.011
        draw.ellipse((x - r, y - r, x + r, y + r), fill=(255, 247, 229, 240))

    # T-shirt silhouette: broad shoulders, short sleeves, gently rounded body.
    shirt = [
        (0.385, 0.285), (0.300, 0.312), (0.145, 0.452), (0.235, 0.560),
        (0.328, 0.500), (0.318, 0.825),
        (0.682, 0.825), (0.672, 0.500), (0.765, 0.560), (0.855, 0.452),
        (0.700, 0.312), (0.615, 0.285), (0.580, 0.312), (0.540, 0.346),
        (0.500, 0.356), (0.460, 0.346), (0.420, 0.312),
    ]
    shirt_px = points(shirt)
    shirt_mask = Image.new("L", (S, S), 0)
    sm = ImageDraw.Draw(shirt_mask)
    # A thick round-joined border rounds every corner of the polygon.
    sm.line(shirt_px + [shirt_px[0]], fill=255, width=int(S * 0.026), joint="curve")
    sm.polygon(shirt_px, fill=255)
    for x, y in shirt_px:
        r = S * 0.013
        sm.ellipse((x - r, y - r, x + r, y + r), fill=255)
    # The neck opening shows the tile through the shirt.
    sm.ellipse((S * 0.402, S * 0.208, S * 0.598, S * 0.325), fill=0)

    # Soft shadow so the white shirt lifts off the purple tile.
    shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    shifted = Image.new("L", (S, S), 0)
    shifted.paste(shirt_mask, (int(S * 0.010), int(S * 0.020)))
    shadow.paste((44, 37, 90, 105), (0, 0), shifted)
    shadow = shadow.filter(ImageFilter.GaussianBlur(S * 0.020))
    img.alpha_composite(shadow)

    # Cream shirt with a slight top-to-bottom warm gradient.
    shirt_fill = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sf = ImageDraw.Draw(shirt_fill)
    for y in range(S):
        t = y / (S - 1)
        color = lerp((255, 252, 243), (250, 232, 211), t)
        sf.line((0, y, S, y), fill=color + (255,))
    img.paste(shirt_fill, (0, 0), shirt_mask)
    draw = ImageDraw.Draw(img)

    # Coral collar and a little coral pocket on the chest.
    coral = (242, 142, 111, 255)
    draw.arc((S * 0.392, S * 0.200, S * 0.608, S * 0.342), start=8, end=172,
             fill=coral, width=int(S * 0.017))
    draw.rounded_rectangle((S * 0.592, S * 0.492, S * 0.668, S * 0.578),
                           radius=int(S * 0.018), fill=(255, 218, 195, 170),
                           outline=(236, 163, 132, 190), width=int(S * 0.007))
    # A tiny stitched line at the hem, visible in larger icon sizes.
    draw.line(points([(0.342, 0.790), (0.658, 0.790)]), fill=(232, 198, 171, 180),
              width=int(S * 0.007), joint="curve")

    # Two wooden pegs pin the shirt to the rope.
    for cx in (0.362, 0.638):
        width, height = S * 0.058, S * 0.152
        x0, y0 = S * cx - width / 2, S * 0.192
        draw.rounded_rectangle((x0, y0, x0 + width, y0 + height),
                               radius=int(width * 0.42), fill=(255, 230, 194, 255),
                               outline=(147, 107, 75, 255), width=int(S * 0.008))
        draw.line((S * cx, y0 + height * 0.27, S * cx, y0 + height * 0.63),
                  fill=(111, 82, 57, 235), width=int(S * 0.012))
    return img


master = make_icon()
master.save(ASSETS / "app.png")
project_assets = ROOT / "src" / "LiangYiLiang.App" / "Assets"
project_assets.mkdir(parents=True, exist_ok=True)
master.save(project_assets / "app.png")
installer_assets = ROOT / "src" / "LiangYiLiang.Installer" / "Assets"
installer_assets.mkdir(parents=True, exist_ok=True)
master.save(installer_assets / "app.png")

sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
frames = [master.resize((n, n), Image.Resampling.LANCZOS) for n in sizes]
frames[-1].save(ASSETS / "app.ico", format="ICO", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
frames[-1].save(installer_assets / "app.ico", format="ICO", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
print("wrote", ASSETS / "app.png", ASSETS / "app.ico", "and project copies")
