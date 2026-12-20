using System.IO;
using System.IO.Compression;
using System.Text;
using WRoutes.Core;
using WRoutes.Core.Units;

namespace WRoutes.Data.Addressing;

/// <summary>Компактный Brotli-файл адресов: <c>region.addresses.bin</c> рядом с графом.</summary>
public static class AddressStore
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("WRA1");
    private const int MaxAddresses = 20_000_000;

    /// <summary>Для <c>moscow.graph.bin</c> — <c>moscow.addresses.bin</c>.</summary>
    public static string PathForGraph(string graphPath) => Path.ChangeExtension(graphPath, ".addresses.bin");

    public static void Save(IEnumerable<AddressEntry> entries, string path)
    {
        var unique = new Dictionary<string, AddressEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var key = AddressText.Normalize(entry.Text);
            if (key.Length == 0 || unique.ContainsKey(key))
            {
                continue;
            }

            unique[key] = entry;
        }

        var ordered = unique.Values
            .OrderBy(entry => entry.Text, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var temp = path + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var brotli = new BrotliStream(file, CompressionLevel.Optimal))
            using (var writer = new BinaryWriter(brotli, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(ordered.Count);
                foreach (var entry in ordered)
                {
                    writer.Write(entry.Text);
                    writer.Write(entry.Position.Lat);
                    writer.Write(entry.Position.Lon);
                }
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public static List<AddressEntry> Load(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var brotli = new BrotliStream(file, CompressionMode.Decompress);
            using var reader = new BinaryReader(brotli, Encoding.UTF8);
            var magic = reader.ReadBytes(Magic.Length);
            if (!magic.AsSpan().SequenceEqual(Magic))
            {
                throw new CoreException(ErrorCode.InvalidScenario, $"файл адресов «{path}»: неверная подпись");
            }

            var count = reader.ReadInt32();
            if (count < 0 || count > MaxAddresses)
            {
                throw new CoreException(ErrorCode.InvalidScenario, $"файл адресов «{path}»: неверное число записей {count}");
            }

            var entries = new List<AddressEntry>(Math.Min(count, 100_000));
            for (var i = 0; i < count; i++)
            {
                var text = reader.ReadString();
                var lat = reader.ReadDouble();
                var lon = reader.ReadDouble();
                entries.Add(new AddressEntry(text, GeoPoint.Create(lat, lon)));
            }

            return entries;
        }
        catch (CoreException)
        {
            throw;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or IOException or ArgumentException)
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"файл адресов «{path}» повреждён ({error.Message})");
        }
    }
}
