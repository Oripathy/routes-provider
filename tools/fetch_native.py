"""Скачивает нативную библиотеку MapLibre Native FFI (Windows x64) в .tools.

Использование: python tools\\fetch_native.py
Версия зафиксирована; при отсутствии файла папка .tools создаётся скриптом.
"""
import argparse
import hashlib
import os
import shutil
import tarfile
import urllib.request

TAG = "v0.202612.5"
EXPECTED_SHA256 = "d075e369e0366df5195e7380279f38652596d4889d9ace82b199370c58934c8b"
URL = (
    "https://github.com/maplibre/maplibre-native-ffi/releases/download/"
    f"{TAG}/maplibre-native-c-windows-x64.tar.gz"
)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", default=".tools/maplibre-native-c")
    parser.add_argument("--tag", default=TAG)
    args = parser.parse_args()

    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = args.out if os.path.isabs(args.out) else os.path.join(root, args.out)
    target = os.path.join(out, "maplibre-native-c-windows-x64")
    dll = os.path.join(target, "bin", "maplibre-native-c.dll")
    if os.path.exists(dll):
        print("уже есть:", dll, flush=True)
        return

    os.makedirs(out, exist_ok=True)
    archive = os.path.join(out, "maplibre-native-c-windows-x64.tar.gz")
    url = URL.replace(TAG, args.tag)
    print("скачиваю", url, flush=True)
    request = urllib.request.Request(url, headers={"User-Agent": "WRoutes/0.1 (native fetch)"})
    with urllib.request.urlopen(request, timeout=300) as response, open(archive, "wb") as file:
        shutil.copyfileobj(response, file)
    if args.tag == TAG:
        digest = hashlib.sha256()
        with open(archive, "rb") as file:
            for chunk in iter(lambda: file.read(1 << 20), b""):
                digest.update(chunk)
        if digest.hexdigest().lower() != EXPECTED_SHA256:
            os.remove(archive)
            raise SystemExit("контрольная сумма архива не совпала — загрузка отменена")
    with tarfile.open(archive, "r:gz") as tar:
        try:
            tar.extractall(out, filter="data")
        except TypeError:
            tar.extractall(out)
    print("готово:", dll, flush=True)


if __name__ == "__main__":
    main()
