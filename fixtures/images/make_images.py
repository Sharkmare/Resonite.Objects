"""Writes the image fixtures the decoder tests read, and images.json with the values each one stores.

PNGs are written byte by byte here, so every stored value is known exactly, 16-bit channels included. The JPEG is
written by Pillow from one flat colour; a JPEG stores an approximation, so its expected values carry a tolerance.

    python fixtures/images/make_images.py [--out DIR]
"""
import argparse
import json
import struct
import zlib
from pathlib import Path

PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"
COLOUR_TYPES = {"grey": 0, "rgb": 2, "rgba": 6}
CHANNELS = {"grey": 1, "rgb": 3, "rgba": 4}
JPEG_QUALITY = 100
JPEG_TOLERANCE = 2

# Width, height, colour type, bit depth and the stored rows. 16-bit values are picked off multiples of 257, so a
# decoder that narrows to 8 bits and widens again cannot reproduce them.
PNG_FIXTURES = {
    "rgba_8bit.png": (3, 2, "rgba", 8, [[(255, 0, 0, 255), (0, 128, 0, 64), (1, 2, 3, 0)],
                                         [(10, 20, 30, 40), (254, 253, 252, 251), (0, 0, 0, 255)]]),
    "rgba_16bit.png": (2, 2, "rgba", 16, [[(1, 2, 65534, 65535), (12345, 54321, 32768, 1000)],
                                           [(0, 65535, 300, 7), (40000, 3, 258, 65535)]]),
    "grey_16bit.png": (3, 1, "grey", 16, [[(1,), (32769,), (65535,)]]),
}

JPEG_FIXTURE = ("flat_colour.jpg", 8, 8, (128, 64, 200))


def png_chunk(kind: bytes, payload: bytes) -> bytes:
    return struct.pack(">I", len(payload)) + kind + payload + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF)


def encode_png(width: int, height: int, colour: str, depth: int, rows: list) -> bytes:
    sample = ">H" if depth == 16 else ">B"
    raw = b"".join(b"\x00" + b"".join(struct.pack(sample, value) for pixel in row for value in pixel) for row in rows)
    header = struct.pack(">IIBBBBB", width, height, depth, COLOUR_TYPES[colour], 0, 0, 0)
    return PNG_SIGNATURE + png_chunk(b"IHDR", header) + png_chunk(b"IDAT", zlib.compress(raw)) + png_chunk(b"IEND", b"")


# What a decoder asked for RGBA gives: grey copied into red, green and blue; a missing alpha at its maximum.
def as_rgba(pixel: tuple, colour: str, depth: int) -> list:
    maximum = (1 << depth) - 1
    if colour == "grey":
        return [pixel[0]] * 3 + [maximum]
    if colour == "rgb":
        return list(pixel) + [maximum]
    return list(pixel)


def write_fixtures(out: Path) -> dict:
    out.mkdir(parents=True, exist_ok=True)
    expected = {}
    for name, (width, height, colour, depth, rows) in PNG_FIXTURES.items():
        (out / name).write_bytes(encode_png(width, height, colour, depth, rows))
        expected[name] = {"width": width, "height": height, "bits": depth, "tolerance": 0,
                          "rgba": [as_rgba(pixel, colour, depth) for row in rows for pixel in row]}

    from PIL import Image
    name, width, height, colour = JPEG_FIXTURE
    Image.new("RGB", (width, height), colour).save(out / name, quality=JPEG_QUALITY, subsampling=0)
    expected[name] = {"width": width, "height": height, "bits": 8, "tolerance": JPEG_TOLERANCE,
                      "rgba": [list(colour) + [255]] * (width * height)}
    return expected


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", type=Path, default=Path(__file__).resolve().parent)
    arguments = parser.parse_args()
    expected = write_fixtures(arguments.out)
    (arguments.out / "images.json").write_text(json.dumps(expected, indent=1) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {len(expected)} images to {arguments.out}")


if __name__ == "__main__":
    main()
