using System.Diagnostics;
using System.Globalization;
using WRoutes.Core;
using WRoutes.Core.Domain;
using WRoutes.Core.Routing;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;
using WRoutes.Data.Osm;
using WRoutes.Data.Osm.Pbf;
using WRoutes.Data.Storage;
using WRoutes.Data.Addressing;

var graphPath = Argument(args, "--graph");
if (graphPath is not null)
{
    var loadWatch = Stopwatch.StartNew();
    var loaded = GraphStore.Load(graphPath);
    var geometryPoints = 0L;
    for (var i = 0; i < loaded.EdgeCount; i++)
    {
        geometryPoints += loaded.Edge(new EdgeId(i)).GeometryPointCount;
    }

    var fileMb = new FileInfo(graphPath).Length / (1024.0 * 1024.0);
    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    var memoryMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
    Console.WriteLine(
        $"граф загружен: узлов {loaded.NodeCount}, рёбер {loaded.EdgeCount}, точек геометрии {geometryPoints}, " +
        $"файл {fileMb:0.0} МБ за {loadWatch.ElapsedMilliseconds} мс, в памяти {memoryMb:0} МБ");

    var loadFrom = Argument(args, "--route-from");
    var loadTo = Argument(args, "--route-to");
    if (loadFrom is not null && loadTo is not null)
    {
        PrintRoute(loaded, ParsePoint(loadFrom), ParsePoint(loadTo));
    }

    return 0;
}

var pbfPath = Argument(args, "--pbf");
var outputPath = Argument(args, "--out");

if (pbfPath is null || outputPath is null)
{
    Console.Error.WriteLine("usage:");
    Console.Error.WriteLine("  rp-import --pbf <region.osm.pbf> --out <graph.bin> [--route-from lat,lon --route-to lat,lon]");
    Console.Error.WriteLine("  rp-import --graph <graph.bin> [--route-from lat,lon --route-to lat,lon]");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Собирает граф дорог из OSM PBF и печатает статистику качества данных.");
    return 2;
}

if (!File.Exists(pbfPath))
{
    Console.Error.WriteLine($"файл не найден: {pbfPath}");
    return 2;
}

var stopwatch = Stopwatch.StartNew();
Console.WriteLine($"чтение {pbfPath} (проход 1: пути)");

var extract = OsmPbfReader.ReadWays(pbfPath);
Console.WriteLine(
    $"пути: дорог {extract.Ways.Count} из {extract.WayRecords} (не-дорог {extract.SkippedWays}), " +
    $"узлов требуется {extract.NeededNodes.Count} — {stopwatch.ElapsedMilliseconds} мс");

Console.WriteLine($"проход 2: узлы ({extract.NeededNodes.Count} нужных)");
var nodes = OsmPbfReader.ReadNodes(pbfPath, extract.NeededNodes);
extract.Nodes = nodes.Nodes;
extract.Signals = nodes.Signals;
extract.AddressNodes.AddRange(nodes.AddressNodes);
Console.WriteLine(
    $"узлы: прочитано {nodes.NodeRecords}, в памяти {extract.Nodes.Count}, светофоров {extract.Signals.Count}, " +
    $"адресных узлов {nodes.AddressNodes.Count} — " +
    $"{stopwatch.ElapsedMilliseconds} мс");

var (graph, stats) = GraphBuilder.Build(extract);
Console.WriteLine(
    $"граф: узлов {stats.Nodes}, рёбер {stats.Edges}, длиной {stats.LengthKm:0.0} км; " +
    $"путей использовано {stats.WaysUsed}, пропущено {stats.WaysSkipped} — {stopwatch.ElapsedMilliseconds} мс");

var addresses = BuildAddresses(extract, out var nodeAddresses, out var buildingAddresses);
var addressPath = AddressStore.PathForGraph(outputPath);
AddressStore.Save(addresses, addressPath);
Console.WriteLine(
    $"адреса: {addresses.Count} (точек {nodeAddresses}, зданий {buildingAddresses}) " +
    $"→ {addressPath} ({new FileInfo(addressPath).Length / 1024.0:0} КБ) — {stopwatch.ElapsedMilliseconds} мс");

var byClass = new Dictionary<RoadClass, int>();
var withHeight = 0;
var tunnels = 0;
var bridges = 0;

var signalsOnEdges = 0;
var signalEdges = 0;

for (var i = 0; i < graph.EdgeCount; i++)
{
    var edge = graph.Edge(new EdgeId(i));
    byClass[edge.Class] = byClass.GetValueOrDefault(edge.Class) + 1;
    if (edge.Signals > 0)
    {
        signalEdges++;
        signalsOnEdges += edge.Signals;
    }

    if (edge.MaxHeight is not null)
    {
        withHeight++;
    }

    if (edge.Flags.HasFlag(EdgeFlags.Tunnel))
    {
        tunnels++;
    }

    if (edge.Flags.HasFlag(EdgeFlags.Bridge))
    {
        bridges++;
    }
}

Console.WriteLine($"светофоров на участках: {signalsOnEdges} (на {signalEdges} рёбрах)");
Console.WriteLine($"рёбер с ограничением высоты: {withHeight} ({Share(withHeight, graph.EdgeCount)}), тоннелей: {tunnels}, мостов: {bridges}");

foreach (var pair in byClass.OrderByDescending(p => p.Value))
{
    Console.WriteLine($"  {pair.Key,-12} {pair.Value,7} ({Share(pair.Value, graph.EdgeCount)})");
}

GraphStore.Save(graph, outputPath);
var sizeMb = new FileInfo(outputPath).Length / (1024.0 * 1024.0);
Console.WriteLine($"сохранено {outputPath}: {sizeMb:0.0} МБ за {stopwatch.ElapsedMilliseconds} мс");

var routeFrom = Argument(args, "--route-from");
var routeTo = Argument(args, "--route-to");
if (routeFrom is not null && routeTo is not null)
{
    PrintRoute(graph, ParsePoint(routeFrom), ParsePoint(routeTo));
}

return 0;

static void PrintRoute(RoadGraph graph, GeoPoint from, GeoPoint to)
{
    var scenario = new Scenario(new Vehicle(Meters.Create(3.0), Meters.Create(2.5), 10, Kph.Create(60)));
    var start = PathFinder.NearestNode(graph, from);
    var end = PathFinder.NearestNode(graph, to);
    var route = PathFinder.Shortest(graph, scenario, new CostModel(), start, end);

    if (route is null)
    {
        Console.WriteLine("проверочный маршрут: пути нет");
        return;
    }

    Console.WriteLine(
        $"проверочный маршрут: {route.Distance.Kilometers:0.0} км, " +
        $"{route.Time.Minutes:0.0} мин, участков {route.EdgeCount}");
}

static List<AddressEntry> BuildAddresses(OsmExtract extract, out int nodeCount, out int wayCount)
{
    var entries = new List<AddressEntry>(extract.AddressNodes.Count + extract.AddressWays.Count);
    foreach (var node in extract.AddressNodes)
    {
        entries.Add(new AddressEntry(node.Text, node.Position));
    }

    nodeCount = extract.AddressNodes.Count;
    wayCount = 0;
    foreach (var way in extract.AddressWays)
    {
        var lat = 0.0;
        var lon = 0.0;
        var count = 0;
        foreach (var id in way.Refs)
        {
            if (extract.Nodes.TryGetValue(id, out var point))
            {
                lat += point.Lat;
                lon += point.Lon;
                count++;
            }
        }

        if (count == 0)
        {
            continue;
        }

        entries.Add(new AddressEntry(way.Text, GeoPoint.Create(lat / count, lon / count)));
        wayCount++;
    }

    return entries;
}

static GeoPoint ParsePoint(string value)
{
    var parts = value.Split(',');
    if (parts.Length != 2
        || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
        || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
    {
        throw new CoreException(ErrorCode.InvalidScenario, $"точка должна быть в формате «широта,долгота»: {value}");
    }

    return GeoPoint.Create(lat, lon);
}

static string? Argument(string[] values, string name)
{
    for (var i = 0; i < values.Length - 1; i++)
    {
        if (values[i] == name)
        {
            return values[i + 1];
        }
    }

    return null;
}

static string Share(int part, int total) =>
    total == 0 ? "0%" : $"{100.0 * part / total:0.0}%";
