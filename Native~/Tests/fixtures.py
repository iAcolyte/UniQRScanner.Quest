from pathlib import Path
import qrcode

out = Path("QrFixtures")
out.mkdir(exist_ok=True)
for name, values in {
    "plain": ["example://v1/operation/123"],
    "two": ["example://v1/operation/123", "SECOND"],
    "badge": ["  000AbC-123  "],
    "unicode": ["Привет, мир!"],
}.items():
    frame = bytearray([255]) * (1280 * 960)
    for i, value in enumerate(values):
        qr = qrcode.QRCode(border=4)
        qr.add_data(value)
        matrix = qr.get_matrix()
        center = 640 if len(values) == 1 else 500 + i * 280
        half = len(matrix) * 3
        for y, row in enumerate(matrix):
            pixels = bytes(0 if dark else 255 for dark in row for _ in range(6))
            for dy in range(6):
                start = (480 - half + y * 6 + dy) * 1280 + center - half
                frame[start:start + len(pixels)] = pixels
    (out / (name + ".y")).write_bytes(frame)
