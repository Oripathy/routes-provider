"""Собирает MBTiles с растровыми тайлами OSM для указанной области.

Использование:
    python make-basemap.py --bbox "7.39,43.71,7.46,43.77" --zoom 12-16 --out assets/monaco.mbtiles

Тайлы качаются один раз и складываются в SQLite-файл MBTiles (схема TMS, row перевёрнут).
Тарифы OSM: скрипт ставит свой User-Agent и делает паузу между запросами; для больших
областей используйте официальные выгрузки, а не этот скрипт.
"""

import argparse
import math
import os
import sqlite3
import time
import urllib.request

USER_AGENT = "WRoutes/0.1 (diploma project)"
TILE_URL = "https://tile.openstreetmap.de/{z}/{x}/{y}.png"


def deg2num(lat, lon, zoom):
    lat_rad = math.radians(lat)
    n = 2 ** zoom
    x = int((lon + 180.0) / 360.0 * n)
    y = int((1.0 - math.asinh(math.tan(lat_rad)) / math.pi) / 2.0 * n)
    return x, y


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--bbox", required=True, help="minLon,minLat,maxLon,maxLat")
    parser.add_argument("--zoom", default="12-16", help="диапазон зумов, например 12-16")
    parser.add_argument("--out", required=True)
    parser.add_argument("--name", default="OSM basemap")
    parser.add_argument("--append", action="store_true", help="дописать тайлы в существующий файл")
    parser.add_argument("--delay", type=float, default=0.15, help="пауза между запросами, секунды")
    args = parser.parse_args()

    min_lon, min_lat, max_lon, max_lat = (float(v) for v in args.bbox.split(","))
    zoom_from, zoom_to = (int(v) for v in args.zoom.split("-"))

    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    appending = args.append and os.path.exists(args.out)

    if not appending and os.path.exists(args.out):
        os.remove(args.out)

    connection = sqlite3.connect(args.out)
    if not appending:
        connection.execute(
            "CREATE TABLE tiles (zoom_level INTEGER, tile_column INTEGER, tile_row INTEGER, tile_data BLOB)")
        connection.execute("CREATE UNIQUE INDEX tile_index ON tiles (zoom_level, tile_column, tile_row)")
        connection.execute("CREATE TABLE metadata (name TEXT, value TEXT)")

    metadata = {
        "name": args.name,
        "format": "png",
        "type": "raster",
        "minzoom": str(zoom_from),
        "maxzoom": str(zoom_to),
        "bounds": f"{min_lon},{min_lat},{max_lon},{max_lat}",
        "attribution": "© OpenStreetMap contributors, ODbL",
    }
    if not appending:
        connection.executemany("INSERT INTO metadata VALUES (?, ?)", metadata.items())


    downloaded = 0
    failed = 0
    total_bytes = 0

    for zoom in range(zoom_from, zoom_to + 1):
        x1, y1 = deg2num(max_lat, min_lon, zoom)
        x2, y2 = deg2num(min_lat, max_lon, zoom)
        for x in range(x1, x2 + 1):
            for y in range(y1, y2 + 1):
                url = TILE_URL.format(z=zoom, x=x, y=y)
                request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
                payload = None
                for attempt in range(2):
                    try:
                        with urllib.request.urlopen(request, timeout=10) as response:
                            content_type = response.headers.get("Content-Type", "")
                            if not content_type.startswith("image/"):
                                raise ValueError(f"не картинка: {content_type}")
                            payload = response.read()
                        break
                    except Exception:
                        time.sleep(0.5 * (attempt + 1))
                if payload is None:
                    failed += 1
                    continue

                tms_row = (2 ** zoom - 1) - y
                connection.execute(
                    "INSERT OR REPLACE INTO tiles VALUES (?, ?, ?, ?)",
                    (zoom, x, tms_row, sqlite3.Binary(payload)))
                downloaded += 1
                total_bytes += len(payload)
                if downloaded % 200 == 0:
                    print(f"  ... {downloaded} тайлов, {total_bytes / 1024 / 1024:.1f} МБ", flush=True)
                time.sleep(max(0.0, args.delay))

        connection.commit()
        print(f"zoom {zoom}: всего тайлов {downloaded}, сбоев {failed}", flush=True)

    connection.commit()

    # Метаданные должны отражать реальные зуммы: приложение (BruTile) берёт диапазон из них
    # и иначе не запрашивает только что добавленные уровни.
    actual_min, actual_max = connection.execute(
        "SELECT MIN(zoom_level), MAX(zoom_level) FROM tiles").fetchone()
    if actual_min is not None:
        connection.execute("DELETE FROM metadata WHERE name IN ('minzoom', 'maxzoom')")
        connection.executemany(
            "INSERT INTO metadata VALUES (?, ?)",
            [("minzoom", str(actual_min)), ("maxzoom", str(actual_max))])
        connection.commit()
        print(f"metadata: зуммы {actual_min}..{actual_max}", flush=True)

    connection.close()
    print(f"готово: {args.out}, тайлов {downloaded}, сбоев {failed}, {total_bytes / 1024 / 1024:.1f} МБ")


if __name__ == "__main__":
    main()
