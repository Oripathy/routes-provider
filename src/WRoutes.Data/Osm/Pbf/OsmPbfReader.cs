using System.Buffers.Binary;
using System.IO.Compression;
using WRoutes.Core;
using WRoutes.Core.Units;
using WRoutes.Data.Addressing;

namespace WRoutes.Data.Osm.Pbf;

/// <summary>
/// Минимальный читатель OSM PBF. Работает в два прохода: первый читает только пути
/// (и запоминает нужные узлы), второй — только эти узлы. Так большой регион не требует
/// держать в памяти все узлы файла.
/// </summary>
public static class OsmPbfReader
{
    private const int MaxBlockSize = 64 * 1024 * 1024;

    /// <summary>Первый проход: дороги и идентификаторы узлов, на которые они ссылаются.</summary>
    public static OsmExtract ReadWays(string path)
    {
        var extract = new OsmExtract();
        ReadBlocks(path, extract, readWays: true, readNodes: false, nodeFilter: null);
        return extract;
    }

    /// <summary>Второй проход: координаты только нужных узлов и светофоры среди них.</summary>
    public static OsmExtract ReadNodes(string path, HashSet<long> needed)
    {
        var extract = new OsmExtract();
        ReadBlocks(path, extract, readWays: false, readNodes: true, nodeFilter: needed);
        return extract;
    }

    private static void ReadBlocks(string path, OsmExtract extract, bool readWays, bool readNodes, HashSet<long>? nodeFilter)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        var lengthBytes = new byte[4];

        while (true)
        {
            var read = ReadFully(stream, lengthBytes, 4);
            if (read == 0)
            {
                break;
            }

            var headerLength = BinaryPrimitives.ReadInt32BigEndian(lengthBytes);
            if (headerLength is <= 0 or > MaxBlockSize)
            {
                throw new CoreException(ErrorCode.InvalidScenario, $"PBF: некорректная длина заголовка блока {headerLength}");
            }

            var header = ReadBlock(stream, headerLength);
            var (type, dataSize) = ParseBlobHeader(header);
            var blob = ReadBlock(stream, dataSize);

            if (type != "OSMData")
            {
                continue;
            }

            ParsePrimitiveBlock(DecompressBlob(blob), extract, readWays, readNodes, nodeFilter);
        }
    }

    private static (string Type, int DataSize) ParseBlobHeader(ReadOnlySpan<byte> header)
    {
        var type = string.Empty;
        var dataSize = 0;
        var reader = new ProtoReader(header);

        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1:
                    type = System.Text.Encoding.UTF8.GetString(reader.ReadLengthDelimited());
                    break;
                case 3:
                    dataSize = (int)reader.ReadVarint();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        if (dataSize <= 0 || dataSize > MaxBlockSize)
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"PBF: некорректный размер блока {dataSize}");
        }

        return (type, dataSize);
    }

    private static byte[] DecompressBlob(ReadOnlySpan<byte> blob)
    {
        ReadOnlySpan<byte> raw = default;
        ReadOnlySpan<byte> zlib = default;
        var rawSize = 0;

        var reader = new ProtoReader(blob);
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1:
                    raw = reader.ReadLengthDelimited();
                    break;
                case 2:
                    rawSize = (int)reader.ReadVarint();
                    break;
                case 3:
                    zlib = reader.ReadLengthDelimited();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        if (!raw.IsEmpty)
        {
            return raw.ToArray();
        }

        if (zlib.IsEmpty)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "PBF: блок без данных (поддерживаются raw и zlib)");
        }

        using var input = new MemoryStream(zlib.ToArray());
        using var decompressor = new ZLibStream(input, CompressionMode.Decompress);
        using var output = rawSize > 0 ? new MemoryStream(rawSize) : new MemoryStream();
        decompressor.CopyTo(output);
        return output.ToArray();
    }

    private static void ParsePrimitiveBlock(
        ReadOnlySpan<byte> block,
        OsmExtract extract,
        bool readWays,
        bool readNodes,
        HashSet<long>? nodeFilter)
    {
        var strings = ReadStringTable(block);
        long granularity = 100;
        long latOffset = 0;
        long lonOffset = 0;

        var reader = new ProtoReader(block);
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 17:
                    granularity = (long)reader.ReadVarint();
                    break;
                case 19:
                    latOffset = reader.ReadSInt64();
                    break;
                case 20:
                    lonOffset = reader.ReadSInt64();
                    break;
                case 2:
                    ParseGroup(
                        reader.ReadLengthDelimited(),
                        strings,
                        extract,
                        granularity,
                        latOffset,
                        lonOffset,
                        readWays,
                        readNodes,
                        nodeFilter);
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }
    }

    private static string[] ReadStringTable(ReadOnlySpan<byte> block)
    {
        var reader = new ProtoReader(block);
        while (reader.TryReadTag(out var field, out var wire))
        {
            if (field == 1)
            {
                var list = new List<string>();
                var tableReader = new ProtoReader(reader.ReadLengthDelimited());
                while (tableReader.TryReadTag(out var tableField, out var tableWire))
                {
                    if (tableField == 1)
                    {
                        list.Add(System.Text.Encoding.UTF8.GetString(tableReader.ReadLengthDelimited()));
                    }
                    else
                    {
                        tableReader.Skip(tableWire);
                    }
                }

                return list.ToArray();
            }

            reader.Skip(wire);
        }

        return Array.Empty<string>();
    }

    private static void ParseGroup(
        ReadOnlySpan<byte> group,
        string[] strings,
        OsmExtract extract,
        long granularity,
        long latOffset,
        long lonOffset,
        bool readWays,
        bool readNodes,
        HashSet<long>? nodeFilter)
    {
        var reader = new ProtoReader(group);
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1 when readNodes:
                    ParseNode(reader.ReadLengthDelimited(), strings, extract, granularity, latOffset, lonOffset, nodeFilter);
                    break;
                case 2 when readNodes:
                    ParseDenseNodes(reader.ReadLengthDelimited(), strings, extract, granularity, latOffset, lonOffset, nodeFilter);
                    break;
                case 3 when readWays:
                    ParseWay(reader.ReadLengthDelimited(), strings, extract);
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }
    }

    private static void ParseNode(
        ReadOnlySpan<byte> node,
        string[] strings,
        OsmExtract extract,
        long granularity,
        long latOffset,
        long lonOffset,
        HashSet<long>? nodeFilter)
    {
        long id = 0;
        long lat = 0;
        long lon = 0;
        ReadOnlySpan<byte> keys = default;
        ReadOnlySpan<byte> values = default;

        var reader = new ProtoReader(node);
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1:
                    id = reader.ReadSInt64();
                    break;
                case 2:
                    keys = reader.ReadLengthDelimited();
                    break;
                case 3:
                    values = reader.ReadLengthDelimited();
                    break;
                case 8:
                    lat = reader.ReadSInt64();
                    break;
                case 9:
                    lon = reader.ReadSInt64();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        extract.NodeRecords++;
        var tags = ReadTags(strings, keys, values);
        var address = AddressFromTags(tags);
        var needed = nodeFilter is null || nodeFilter.Contains(id);
        if (!needed && address is null)
        {
            return;
        }

        var position = ToGeoPoint(lat, lon, granularity, latOffset, lonOffset);
        if (needed)
        {
            extract.Nodes[id] = position;
        }

        if (needed && tags.TryGetValue("highway", out var highway) && highway == "traffic_signals")
        {
            extract.Signals.Add(id);
        }

        if (address is not null)
        {
            extract.AddressNodes.Add(new OsmAddressNode(position, address));
        }
    }

    private static void ParseDenseNodes(
        ReadOnlySpan<byte> dense,
        string[] strings,
        OsmExtract extract,
        long granularity,
        long latOffset,
        long lonOffset,
        HashSet<long>? nodeFilter)
    {
        long[] ids = Array.Empty<long>();
        long[] lats = Array.Empty<long>();
        long[] lons = Array.Empty<long>();
        ulong[] keysValues = Array.Empty<ulong>();

        var reader = new ProtoReader(dense);
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1:
                    ids = ReadSInt64Array(reader.ReadLengthDelimited());
                    break;
                case 8:
                    lats = ReadSInt64Array(reader.ReadLengthDelimited());
                    break;
                case 9:
                    lons = ReadSInt64Array(reader.ReadLengthDelimited());
                    break;
                case 10:
                    keysValues = ReadVarintArray(reader.ReadLengthDelimited());
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        if (ids.Length != lats.Length || ids.Length != lons.Length)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "PBF: dense nodes с несогласованными координатами");
        }

        long id = 0;
        long lat = 0;
        long lon = 0;
        var kv = 0;

        for (var i = 0; i < ids.Length; i++)
        {
            id += ids[i];
            lat += lats[i];
            lon += lons[i];
            extract.NodeRecords++;

            var isSignal = false;
            string? house = null;
            string? street = null;
            string? city = null;
            string? place = null;
            string? name = null;
            while (kv < keysValues.Length && keysValues[kv] != 0)
            {
                if (kv + 1 >= keysValues.Length)
                {
                    throw new CoreException(ErrorCode.InvalidScenario, "PBF: оборванные теги узла");
                }

                var keyIndex = (int)keysValues[kv];
                var valueIndex = (int)keysValues[kv + 1];
                if (keyIndex < strings.Length && valueIndex < strings.Length)
                {
                    var key = strings[keyIndex];
                    var value = strings[valueIndex];
                    switch (key)
                    {
                        case "highway":
                            if (value == "traffic_signals")
                            {
                                isSignal = true;
                            }

                            break;
                        case "addr:housenumber":
                            house = value;
                            break;
                        case "addr:street":
                            street = value;
                            break;
                        case "addr:city":
                            city = value;
                            break;
                        case "addr:place":
                            place = value;
                            break;
                        case "name":
                            name = value;
                            break;
                    }
                }

                kv += 2;
            }

            if (kv < keysValues.Length && keysValues[kv] == 0)
            {
                kv++;
            }

            var address = AddressText.Format(city, place, street, house, name);
            var needed = nodeFilter is null || nodeFilter.Contains(id);
            if (!needed && address is null)
            {
                continue;
            }

            var position = ToGeoPoint(lat, lon, granularity, latOffset, lonOffset);
            if (needed)
            {
                extract.Nodes[id] = position;
                if (isSignal)
                {
                    extract.Signals.Add(id);
                }
            }

            if (address is not null)
            {
                extract.AddressNodes.Add(new OsmAddressNode(position, address));
            }
        }
    }

    private static void ParseWay(ReadOnlySpan<byte> way, string[] strings, OsmExtract extract)
    {
        long id = 0;
        long[] refDeltas = Array.Empty<long>();
        ReadOnlySpan<byte> keys = default;
        ReadOnlySpan<byte> values = default;

        var reader = new ProtoReader(way);
        while (reader.TryReadTag(out var field, out var wire))
        {
            switch (field)
            {
                case 1:
                    id = (long)reader.ReadVarint();
                    break;
                case 2:
                    keys = reader.ReadLengthDelimited();
                    break;
                case 3:
                    values = reader.ReadLengthDelimited();
                    break;
                case 8:
                    refDeltas = ReadSInt64Array(reader.ReadLengthDelimited());
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        extract.WayRecords++;
        var tags = ReadTags(strings, keys, values);
        var attributes = TagMapping.ParseRoadWay(tags);
        var address = AddressFromTags(tags);
        if (attributes is null)
        {
            extract.SkippedWays++;
        }

        if (attributes is null && address is null)
        {
            return;
        }

        // Ссылки в пути хранятся как разности: разворачиваем в абсолютные идентификаторы.
        var refs = new long[refDeltas.Length];
        long accumulated = 0;
        for (var i = 0; i < refDeltas.Length; i++)
        {
            accumulated += refDeltas[i];
            refs[i] = accumulated;
            extract.NeededNodes.Add(accumulated);
        }

        if (attributes is { } road)
        {
            extract.Ways.Add(new RoadWay(id, refs, road));
        }

        if (address is not null)
        {
            extract.AddressWays.Add(new OsmAddressWay(id, refs, address));
        }
    }

    private static string? AddressFromTags(IReadOnlyDictionary<string, string> tags)
    {
        if (!tags.TryGetValue("addr:housenumber", out var house))
        {
            return null;
        }

        return AddressText.Format(
            tags.GetValueOrDefault("addr:city"),
            tags.GetValueOrDefault("addr:place"),
            tags.GetValueOrDefault("addr:street"),
            house,
            tags.GetValueOrDefault("name"));
    }

    private static Dictionary<string, string> ReadTags(string[] strings, ReadOnlySpan<byte> keys, ReadOnlySpan<byte> values)
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        if (keys.IsEmpty || values.IsEmpty)
        {
            return tags;
        }

        var keyArray = ReadVarintArray(keys);
        var valueArray = ReadVarintArray(values);
        var count = Math.Min(keyArray.Length, valueArray.Length);

        for (var i = 0; i < count; i++)
        {
            var keyIndex = (int)keyArray[i];
            var valueIndex = (int)valueArray[i];
            if (keyIndex >= strings.Length || valueIndex >= strings.Length)
            {
                continue;
            }

            tags[strings[keyIndex]] = strings[valueIndex];
        }

        return tags;
    }

    private static bool IsTrafficSignal(string[] strings, int keyIndex, int valueIndex) =>
        keyIndex < strings.Length
        && valueIndex < strings.Length
        && strings[keyIndex] == "highway"
        && strings[valueIndex] == "traffic_signals";

    private static GeoPoint ToGeoPoint(long rawLat, long rawLon, long granularity, long latOffset, long lonOffset)
    {
        var lat = 1e-9 * (latOffset + (granularity * rawLat));
        var lon = 1e-9 * (lonOffset + (granularity * rawLon));
        return GeoPoint.Create(lat, lon);
    }

    private static long[] ReadSInt64Array(ReadOnlySpan<byte> packed)
    {
        var values = new List<long>();
        var reader = new ProtoReader(packed);
        while (!reader.Eof)
        {
            values.Add(reader.ReadSInt64());
        }

        return values.ToArray();
    }

    private static ulong[] ReadVarintArray(ReadOnlySpan<byte> packed)
    {
        var values = new List<ulong>();
        var reader = new ProtoReader(packed);
        while (!reader.Eof)
        {
            values.Add(reader.ReadVarint());
        }

        return values.ToArray();
    }

    private static byte[] ReadBlock(Stream stream, int size)
    {
        var buffer = new byte[size];
        var read = ReadFully(stream, buffer, size);
        if (read != size)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "PBF: файл обрывается на блоке");
        }

        return buffer;
    }

    private static int ReadFully(Stream stream, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var read = stream.Read(buffer, total, count - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
