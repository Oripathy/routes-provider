using System.Buffers.Binary;
using System.Text;

namespace WRoutes.Core.Checks;

/// <summary>Минимальный писатель OSM PBF для проверок: dense nodes и пути, raw-блоки.</summary>
internal static class PbfFixture
{
    internal sealed record Node(long Id, double Lat, double Lon, bool Signal);

    internal sealed record Way(long Id, long[] Refs, Dictionary<string, string> Tags);

    private const long Granularity = 100;

    public static string Write(string directory, IReadOnlyList<Node> nodes, IReadOnlyList<Way> ways)
    {
        var strings = new List<string> { string.Empty };

        int Index(string value)
        {
            var index = strings.IndexOf(value);
            if (index >= 0)
            {
                return index;
            }

            strings.Add(value);
            return strings.Count - 1;
        }

        var groups = new List<byte>();
        WriteDenseNodes(groups, nodes, Index);
        foreach (var way in ways)
        {
            WriteWay(groups, way, Index);
        }

        var block = new List<byte>();
        WriteBytes(block, 1, BuildStringTable(strings));
        WriteBytes(block, 2, groups.ToArray());

        var blob = new List<byte>();
        WriteBytes(blob, 1, block.ToArray());
        WriteVarintField(blob, 2, (ulong)block.Count);

        var header = new List<byte>();
        WriteBytes(header, 1, Encoding.UTF8.GetBytes("OSMData"));
        WriteVarintField(header, 3, (ulong)blob.Count);

        var file = new List<byte>();
        var headerBytes = header.ToArray();
        var lengthPrefix = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lengthPrefix, headerBytes.Length);
        file.AddRange(lengthPrefix);
        file.AddRange(headerBytes);
        file.AddRange(blob.ToArray());

        var path = Path.Combine(directory, $"fixture-{Guid.NewGuid():N}.osm.pbf");
        File.WriteAllBytes(path, file.ToArray());
        return path;
    }

    private static byte[] BuildStringTable(List<string> strings)
    {
        var table = new List<byte>();
        foreach (var value in strings)
        {
            WriteBytes(table, 1, Encoding.UTF8.GetBytes(value));
        }

        return table.ToArray();
    }

    private static void WriteDenseNodes(List<byte> groups, IReadOnlyList<Node> nodes, Func<string, int> index)
    {
        var ids = new List<ulong>();
        var lats = new List<ulong>();
        var lons = new List<ulong>();
        var keysValues = new List<ulong>();

        long previousId = 0;
        long previousLat = 0;
        long previousLon = 0;

        foreach (var node in nodes)
        {
            var lat = (long)Math.Round(node.Lat * 1e9 / Granularity);
            var lon = (long)Math.Round(node.Lon * 1e9 / Granularity);

            ids.Add(ZigZag(node.Id - previousId));
            lats.Add(ZigZag(lat - previousLat));
            lons.Add(ZigZag(lon - previousLon));
            previousId = node.Id;
            previousLat = lat;
            previousLon = lon;

            if (node.Signal)
            {
                keysValues.Add((ulong)index("highway"));
                keysValues.Add((ulong)index("traffic_signals"));
            }

            keysValues.Add(0);
        }

        var dense = new List<byte>();
        WritePacked(dense, 1, ids);
        WritePacked(dense, 8, lats);
        WritePacked(dense, 9, lons);
        WritePacked(dense, 10, keysValues);
        WriteBytes(groups, 2, dense.ToArray());
    }

    private static void WriteWay(List<byte> groups, Way way, Func<string, int> index)
    {
        var refs = new List<ulong>();
        long previous = 0;
        foreach (var reference in way.Refs)
        {
            refs.Add(ZigZag(reference - previous));
            previous = reference;
        }

        var keys = way.Tags.Keys.Select(index).Select(v => (ulong)v).ToList();
        var values = way.Tags.Values.Select(index).Select(v => (ulong)v).ToList();

        var message = new List<byte>();
        WriteVarintField(message, 1, (ulong)way.Id);
        WritePacked(message, 2, keys);
        WritePacked(message, 3, values);
        WritePacked(message, 8, refs);
        WriteBytes(groups, 3, message.ToArray());
    }

    private static ulong ZigZag(long value) => (ulong)((value << 1) ^ (value >> 63));

    private static void WritePacked(List<byte> buffer, int field, IReadOnlyList<ulong> values)
    {
        var payload = new List<byte>();
        foreach (var value in values)
        {
            WriteVarint(payload, value);
        }

        WriteBytes(buffer, field, payload.ToArray());
    }

    private static void WriteBytes(List<byte> buffer, int field, byte[] payload)
    {
        WriteVarint(buffer, (ulong)((field << 3) | 2));
        WriteVarint(buffer, (ulong)payload.Length);
        buffer.AddRange(payload);
    }

    private static void WriteVarintField(List<byte> buffer, int field, ulong value)
    {
        WriteVarint(buffer, (ulong)(field << 3));
        WriteVarint(buffer, value);
    }

    private static void WriteVarint(List<byte> buffer, ulong value)
    {
        while (value >= 0x80)
        {
            buffer.Add((byte)(value | 0x80));
            value >>= 7;
        }

        buffer.Add((byte)value);
    }
}
