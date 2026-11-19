"""Export the approved icon artwork to Windows resources (requires Pillow)."""
import argparse
from pathlib import Path

from PIL import Image, ImageOps


def main():
    assets = Path(__file__).resolve().parents[1] / 'NcerLauncher' / 'Assets'
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=assets / 'AppIcon.png')
    args = parser.parse_args()
    with Image.open(args.source) as artwork:
        source = artwork.convert('RGBA')

    def export(size):
        image = ImageOps.contain(source, size, Image.Resampling.LANCZOS)
        canvas = Image.new('RGBA', size, (0, 0, 0, 0))
        canvas.alpha_composite(image, ((size[0] - image.width) // 2, (size[1] - image.height) // 2))
        return canvas

    resources = {
        'AppIcon.png': (1024, 1024),
        'LockScreenLogo.scale-200.png': (48, 48),
        'SplashScreen.scale-200.png': (1240, 600),
        'Square150x150Logo.scale-200.png': (300, 300),
        'Square44x44Logo.scale-200.png': (88, 88),
        'Square44x44Logo.targetsize-24_altform-unplated.png': (24, 24),
        'Square44x44Logo.targetsize-48_altform-lightunplated.png': (48, 48),
        'StoreLogo.png': (50, 50),
        'Wide310x150Logo.scale-200.png': (620, 300),
    }
    for name, size in resources.items():
        export(size).save(assets / name)
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    export((256, 256)).save(assets / 'AppIcon.ico', sizes=[(s, s) for s in sizes])
    print(f'Exported {len(resources)} PNG resources and {len(sizes)} ICO sizes to {assets}')


if __name__ == '__main__':
    main()
