"""Draws the app icon. Run from the repository root: python tools/make-icon.py (needs Pillow 9.1 or newer)."""
from PIL import Image, ImageDraw

PC, PC_SCREEN = "#1F85E8", "#D9EAFF"
LAPTOP, LAPTOP_SCREEN = "#12A97F", "#D2F7E8"  # mid tones, so both stay visible on light and dark taskbars
CLEAR = (0, 0, 0, 0)

# (left, top, right, bottom, corner radius, colour); CLEAR cuts a gap around the laptop.
LARGE = (256, [
    (74, 14, 250, 160, 22, PC), (92, 32, 232, 142, 8, PC_SCREEN),
    (146, 156, 182, 200, 0, PC), (112, 190, 216, 210, 10, PC),
    (10, 92, 164, 218, 26, CLEAR), (0, 192, 176, 246, 24, CLEAR),
    (20, 102, 154, 206, 18, LAPTOP), (37, 119, 137, 189, 6, LAPTOP_SCREEN),
    (6, 210, 168, 238, 14, LAPTOP),
])
SMALL = (16, [
    (5, 1, 16, 10, 1.5, PC), (7, 3, 14, 8, 0, PC_SCREEN), (9, 10, 14, 12, 0, PC),
    (0, 5, 10, 16, 0, CLEAR), (0, 12, 11, 16, 0, CLEAR),
    (1, 6, 9, 12, 1, LAPTOP), (2, 7, 8, 11, 0, LAPTOP_SCREEN), (0, 13, 10, 15, 0.8, LAPTOP),
])


def draw(size):
    grid, shapes = SMALL if size <= 24 else LARGE
    big = size * 8
    image = Image.new("RGBA", (big, big), CLEAR)
    pen, k = ImageDraw.Draw(image), big / grid
    for left, top, right, bottom, radius, colour in shapes:
        pen.rounded_rectangle((left * k, top * k, right * k - 1, bottom * k - 1), radius * k, fill=colour)
    # Premultiplied, so the gap does not pick up dark edges.
    return image.convert("RGBa").resize((size, size), Image.Resampling.BOX).convert("RGBA")


if __name__ == "__main__":
    sizes = [256, 128, 64, 48, 32, 24, 20, 16]
    images = [draw(s) for s in sizes]
    images[0].save("src/Connector.App/Assets/Deskmate.ico", sizes=[(s, s) for s in sizes], append_images=images[1:])
    images[0].save("docs/images/icon.png")
