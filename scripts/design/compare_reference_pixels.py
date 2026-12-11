"""Measure native layout captures against equally sized renders of the private reference.

Pass PNG directories whose files are named by screen ID. For Windows, render
both sides without the operating-system title bar. The comparison never
resizes, shifts or masks a capture. Keep the output outside Git.
"""

import argparse
import json
from pathlib import Path

from PIL import Image, ImageChops, ImageOps


MANIFEST = Path(__file__).resolve().parents[2] / 'packages/maqtoop_ui/assets/screens.json'


def flatten(path):
    with Image.open(path) as image:
        rgba = image.convert('RGBA')
        return Image.alpha_composite(Image.new('RGBA', rgba.size, 'white'), rgba).convert('RGB')


def compare(reference_path, native_path, heatmap):
    reference = flatten(reference_path)
    native = flatten(native_path)
    if reference.size != native.size:
        return {'status': 'differentSize', 'referenceSize': reference.size, 'nativeSize': native.size}

    delta = ImageChops.difference(reference, native)
    red, green, blue = delta.split()
    peak_delta = ImageChops.lighter(ImageChops.lighter(red, green), blue)
    counts = peak_delta.histogram()
    different = sum(counts[1:])
    if different:
        amplified = peak_delta.point(lambda value: min(255, value * 4))
        ImageOps.colorize(amplified, '#141627', '#ff3758').save(heatmap)

    return {
        'status': 'differentPixels' if different else 'exact',
        'size': reference.size,
        'totalPixels': sum(counts),
        'differentPixels': different,
        'pixelsAboveEight': sum(counts[9:]),
        'meanMaxChannelDelta': round(sum(level * count for level, count in enumerate(counts)) / sum(counts), 4),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--reference', type=Path, required=True)
    parser.add_argument('--native', type=Path, action='append', required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--platform', choices=('mobile', 'windows', 'all'), default='all')
    parser.add_argument('--role', choices=('admin', 'customer', 'courier', 'merchant'),
                        action='append', help='Limit comparisons to selected roles.')
    parser.add_argument('--require-exact', action='store_true')
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)

    manifest = json.loads(MANIFEST.read_text(encoding='utf-8'))
    screens = []
    for screen in manifest['screens']:
        if args.platform not in ('all', screen['platform']):
            continue
        if args.role and screen['role'] not in args.role:
            continue
        name = screen['id']
        reference = args.reference / f'{name}.png'
        native = [directory / f'{name}.png' for directory in args.native]
        captures = [path for path in native if path.is_file()]
        if screen.get('planExtension'):
            result = {'status': 'planExtension', 'nativeCapture': bool(captures)}
        elif len(captures) > 1:
            raise ValueError(f'Duplicate native capture for {name}')
        elif not reference.is_file() or not captures:
            result = {'status': 'missing', 'referenceCapture': reference.is_file(), 'nativeCapture': bool(captures)}
        else:
            result = compare(reference, captures[0], args.output / f'{name}-delta.png')
        screens.append({'id': name, 'role': screen['role'], 'platform': screen['platform'], **result})

    summary = {status: sum(item['status'] == status for item in screens) for status in (
        'exact', 'differentPixels', 'differentSize', 'missing', 'planExtension',
    )}
    report = {'sourceSha256': manifest['sourceSha256'], 'summary': summary, 'screens': screens}
    (args.output / 'pixel-report.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(summary))
    if summary['missing'] or summary['differentSize'] or not (summary['exact'] or summary['differentPixels']):
        return 1
    return int(args.require_exact and summary['differentPixels'] > 0)


if __name__ == '__main__':
    raise SystemExit(main())
