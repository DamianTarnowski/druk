"""Makes the JPEG files the tests and the judges use, from drawn shapes, so no photo of anybody is needed.

    python eng/make_pictures.py folder [side]
"""
import sys
from pathlib import Path

from PIL import Image, ImageCms, ImageDraw

folder = Path(sys.argv[1])
side = int(sys.argv[2]) if len(sys.argv) > 2 else 200
folder.mkdir(parents=True, exist_ok=True)

width, height = side, side * 3 // 4
picture = Image.linear_gradient("L").resize((width, height))
picture = Image.merge("RGB", (picture, picture.transpose(Image.Transpose.ROTATE_180), Image.radial_gradient("L").resize((width, height))))
draw = ImageDraw.Draw(picture)
draw.rectangle((width // 16, height // 12, width // 3, height // 3), fill=(200, 30, 30))  # the corner that shows which way it is turned
draw.ellipse((width // 2, height // 2, width - 8, height - 8), fill=(20, 90, 200))

picture.save(folder / "plain.jpg", quality=85)
picture.save(folder / "fine.jpg", quality=92, subsampling=0)
picture.save(folder / "progressive.jpg", quality=85, progressive=True)
picture.convert("L").save(folder / "grey.jpg", quality=85)
picture.save(folder / "restart.jpg", quality=85, restart_marker_blocks=4)
picture.save(folder / "profile.jpg", quality=85, icc_profile=ImageCms.ImageCmsProfile(ImageCms.createProfile("sRGB")).tobytes())
picture.convert("CMYK").save(folder / "refused-cmyk.jpg", quality=85)
turns = [None, Image.Transpose.FLIP_LEFT_RIGHT, Image.Transpose.ROTATE_180, Image.Transpose.FLIP_TOP_BOTTOM, Image.Transpose.TRANSPOSE, Image.Transpose.ROTATE_90, Image.Transpose.TRANSVERSE, Image.Transpose.ROTATE_270]
for turn, way in enumerate(turns, 1):
    exif = Image.Exif()
    exif[0x0112] = turn
    exif[0x010E] = "secret description"
    (picture.transpose(way) if way is not None else picture).save(folder / f"turned{turn}.jpg", quality=85, exif=exif)
