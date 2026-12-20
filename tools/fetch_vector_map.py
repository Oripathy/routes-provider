"""Скачивает офлайн-набор векторной карты OpenFreeMap для области.

Кладёт в --out:
  tiles/{z}/{x}/{y}.pbf   — векторные тайлы (gzip, как отдаёт сервер);
  glyphs/<шрифт>/<range>.pbf — PBF-глифы (кириллица + латиница);
  sprites/ofm.*           — спрайты (json/png, обычные и @2x);
  style.template.json     — стиль liberty с плейсхолдерами __TILES__/__GLYPHS__/__SPRITE__.

Пример:
  python tools/fetch_vector_map.py --bbox "92.55,55.88,93.15,56.18" --zoom 0-14 \
      --out assets/map
"""
import argparse
import json
import math
import os
import time
import urllib.parse
import urllib.request

TILEJSON_URL = "https://tiles.openfreemap.org/planet"
STYLE_URL = "https://tiles.openfreemap.org/styles/liberty"
DARK_STYLE_URL = "https://tiles.openfreemap.org/styles/dark"
USER_AGENT = "WRoutes/0.1 (offline map builder)"
FONTS = {
    "Noto Sans Regular": "NotoSansRegular",
    "Noto Sans Bold": "NotoSansBold",
    "Noto Sans Italic": "NotoSansItalic",
}
# Наборы, которые запрашивает стиль liberty: латиница, кириллица, пунктуация,
# а также блоки, нужные для подписей на других языках.
GLYPH_RANGES = [0, 256, 512, 768, 1024, 1280, 1536, 1792, 2048, 4096, 4608, 4864,
                8192, 8448, 64256, 65024]


def fetch(url, timeout=30, attempts=3):
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    for attempt in range(attempts):
        try:
            with urllib.request.urlopen(request, timeout=timeout) as response:
                return response.read()
        except Exception:
            time.sleep(0.6 * (attempt + 1))
    return None


def deg2num(lat, lon, zoom):
    n = 2 ** zoom
    return (
        int((lon + 180.0) / 360.0 * n),
        int((1.0 - math.asinh(math.tan(math.radians(lat))) / math.pi) / 2.0 * n),
    )


def build_style(out, tilejson, style, filename="style.template.json"):
    sprite_base = style.get("sprite")
    attribution = tilejson.get("attribution", "")
    style["sources"].pop("ne2_shaded", None)
    style["layers"] = [l for l in style["layers"] if l.get("source") != "ne2_shaded"]
    style["sources"]["openmaptiles"] = {
        "type": "vector",
        "tiles": ["__TILES__"],
        "minzoom": tilejson.get("minzoom", 0),
        "maxzoom": tilejson.get("maxzoom", 14),
        "bounds": tilejson.get("bounds", [-180, -85, 180, 85]),
        "attribution": attribution,
    }
    style["sprite"] = "__SPRITE__"
    style["glyphs"] = "__GLYPHS__/{fontstack}/{range}.pbf"
    text = json.dumps(style, ensure_ascii=False)
    for original, normalized in FONTS.items():
        text = text.replace(original, normalized)
    with open(os.path.join(out, filename), "w", encoding="utf-8") as file:
        file.write(text)
    return sprite_base


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--bbox", required=True, help="minLon,minLat,maxLon,maxLat")
    parser.add_argument("--zoom", required=True, help="min-max, например 0-14")
    parser.add_argument("--out", required=True)
    parser.add_argument("--delay", type=float, default=0.06)
    parser.add_argument("--tilejson", default=TILEJSON_URL)
    parser.add_argument("--style", default=STYLE_URL)
    args = parser.parse_args()

    min_lon, min_lat, max_lon, max_lat = (float(v) for v in args.bbox.split(","))
    zoom_from, zoom_to = (int(v) for v in args.zoom.split("-"))
    out = os.path.abspath(args.out)
    os.makedirs(out, exist_ok=True)

    tilejson = json.loads(fetch(args.tilejson))
    tile_template = tilejson["tiles"][0]
    style = json.loads(fetch(args.style))
    sprite_base = build_style(out, tilejson, style)
    dark_style = json.loads(fetch(DARK_STYLE_URL))
    build_style(out, tilejson, dark_style, "style.dark.template.json")
    print("стили light и dark сохранены", flush=True)
    print("стиль сохранён; тайлы:", tile_template, flush=True)

    # Глифы
    for original, normalized in FONTS.items():
        directory = os.path.join(out, "glyphs", normalized)
        os.makedirs(directory, exist_ok=True)
        for start in GLYPH_RANGES:
            path = os.path.join(directory, f"{start}-{start + 255}.pbf")
            if os.path.exists(path) and os.path.getsize(path) > 0:
                continue
            url = f"https://tiles.openfreemap.org/fonts/{urllib.parse.quote(original)}/{start}-{start + 255}.pbf"
            data = fetch(url)
            if data:
                with open(path, "wb") as file:
                    file.write(data)
            time.sleep(args.delay)
    print("глифы готовы", flush=True)

    # Спрайты
    sprite_directory = os.path.join(out, "sprites")
    os.makedirs(sprite_directory, exist_ok=True)
    for suffix in (".json", ".png", "@2x.json", "@2x.png"):
        path = os.path.join(sprite_directory, "ofm" + suffix)
        if os.path.exists(path) and os.path.getsize(path) > 0:
            continue
        data = fetch(sprite_base + suffix)
        if data:
            with open(path, "wb") as file:
                file.write(data)
        time.sleep(args.delay)
    print("спрайты готовы", flush=True)

    # Тайлы
    downloaded = 0
    skipped = 0
    failed = 0
    for zoom in range(zoom_from, zoom_to + 1):
        x1, y1 = deg2num(max_lat, min_lon, zoom)
        x2, y2 = deg2num(min_lat, max_lon, zoom)
        for x in range(x1, x2 + 1):
            for y in range(y1, y2 + 1):
                path = os.path.join(out, "tiles", str(zoom), str(x), f"{y}.pbf")
                if os.path.exists(path) and os.path.getsize(path) > 0:
                    skipped += 1
                    continue
                os.makedirs(os.path.dirname(path), exist_ok=True)
                data = fetch(tile_template.format(z=zoom, x=x, y=y))
                if not data:
                    failed += 1
                    continue
                with open(path, "wb") as file:
                    file.write(data)
                downloaded += 1
                if downloaded % 100 == 0:
                    print(f"  ... {downloaded} тайлов", flush=True)
                time.sleep(args.delay)
        print(f"zoom {zoom}: скачано {downloaded}, пропущено {skipped}, сбоев {failed}", flush=True)
    print(f"готово: {out}: тайлов {downloaded} (пропущено {skipped}, сбоев {failed})", flush=True)


if __name__ == "__main__":
    main()
