"""Generate LocalConverter brand images from one small geometric symbol."""

from pathlib import Path
from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parent.parent
BRANDING = ROOT / "branding"
APP_ASSETS = ROOT / "src" / "LocalConverter.App" / "Assets"
PACKAGE_ASSETS = ROOT / "packaging" / "windows11" / "Assets"

TEAL = "#067D72"
MINT = "#A9E6DD"
MINT_LIGHT = "#D9F5F0"
WHITE = "#FFFFFF"
NAVY = "#153B43"

SHAPES = [
    (MINT, [(111, 42), (181, 42), (208, 69), (208, 181), (111, 181)]),
    (MINT_LIGHT, [(181, 42), (181, 69), (208, 69)]),
    (WHITE, [(48, 71), (132, 71), (165, 104), (165, 214), (48, 214)]),
    (MINT_LIGHT, [(132, 71), (132, 104), (165, 104)]),
    (NAVY, [(75, 131), (123, 131), (123, 116), (156, 149), (123, 182), (123, 167), (75, 167)]),
]


def symbol(size: int) -> Image.Image:
    scale = size / 256
    canvas = Image.new("RGBA", (size, size), TEAL)
    draw = ImageDraw.Draw(canvas)
    for color, points in SHAPES:
        draw.polygon([(round(x * scale), round(y * scale)) for x, y in points], fill=color)
    return canvas


def write_svg() -> None:
    parts = [
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" role="img" aria-label="LocalConverter logo">',
        f'<rect width="256" height="256" fill="{TEAL}"/>',
    ]
    for color, points in SHAPES:
        coordinates = " ".join(f"{x},{y}" for x, y in points)
        parts.append(f'<polygon points="{coordinates}" fill="{color}"/>')
    parts.append("</svg>")
    (BRANDING / "LocalConverter-symbol.svg").write_text("\n".join(parts) + "\n", encoding="utf-8")


def write_wordmark(mark: Image.Image) -> None:
    scale = 3
    canvas = Image.new("RGBA", (1400 * scale, 360 * scale), (0, 0, 0, 0))
    canvas.alpha_composite(mark.resize((280 * scale, 280 * scale), Image.Resampling.LANCZOS), (40 * scale, 40 * scale))
    font_path = Path(r"C:\Windows\Fonts\segoeuib.ttf")
    font = ImageFont.truetype(str(font_path), 94 * scale)
    draw = ImageDraw.Draw(canvas)
    text = "LocalConverter"
    bounds = draw.textbbox((0, 0), text, font=font)
    text_height = bounds[3] - bounds[1]
    draw.text((365 * scale, (360 * scale - text_height) // 2 - bounds[1]), text, font=font, fill=NAVY)
    canvas.resize((1400, 360), Image.Resampling.LANCZOS).save(BRANDING / "LocalConverter-logo.png")


def main() -> None:
    for directory in (BRANDING, APP_ASSETS, PACKAGE_ASSETS):
        directory.mkdir(parents=True, exist_ok=True)

    mark = symbol(1024)
    mark.save(BRANDING / "LocalConverter-symbol.png")
    write_svg()
    write_wordmark(mark)

    for size in (44, 150):
        mark.resize((size, size), Image.Resampling.LANCZOS).save(PACKAGE_ASSETS / f"Logo{size}.png")
    mark.resize((64, 64), Image.Resampling.LANCZOS).save(APP_ASSETS / "Logo64.png")
    mark.save(APP_ASSETS / "App.ico", format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])


if __name__ == "__main__":
    main()
