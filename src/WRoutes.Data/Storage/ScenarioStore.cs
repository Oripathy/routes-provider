using System.Text.Json;
using System.Text.Json.Serialization;
using WRoutes.Core;
using WRoutes.Core.Domain;
using WRoutes.Core.Scenarios;
using WRoutes.Core.Units;

namespace WRoutes.Data.Storage;

/// <summary>
/// Состояние рабочего сценария: машина, перекрытия, переопределения ёмкости, точки и файл графа.
/// Это то, что сохраняется на диск между запусками.
/// </summary>
public sealed record ScenarioState(
    Vehicle Vehicle,
    double Load,
    IReadOnlyList<EdgeId> Blocked,
    IReadOnlyDictionary<EdgeId, int> Capacity,
    NodeId? From,
    NodeId? To,
    string? GraphFile,
    GraphBounds? Bounds = null)
{
    /// <summary>Собирает сценарий для расчёта.</summary>
    public Scenario ToScenario()
    {
        var scenario = new Scenario(Vehicle) { Load = Load };
        foreach (var edge in Blocked)
        {
            scenario.Block(edge);
        }

        foreach (var (edge, capacity) in Capacity)
        {
            scenario.SetCapacity(edge, VehiclesPerHour.Create(capacity));
        }

        return scenario;
    }

    /// <summary>
    /// Проверяет, что сценарий применим к графу с указанными размерами: все узлы и рёбра
    /// существуют, ёмкости неотрицательны. Возвращает текст ошибки или null.
    /// </summary>
    public string? Validate(int nodeCount, int edgeCount)
    {
        if (From is { } from && (from.Value < 0 || from.Value >= nodeCount))
        {
            return $"точка А (узел {from.Value}) отсутствует в графе (узлов {nodeCount})";
        }

        if (To is { } to && (to.Value < 0 || to.Value >= nodeCount))
        {
            return $"точка Б (узел {to.Value}) отсутствует в графе (узлов {nodeCount})";
        }

        foreach (var edge in Blocked)
        {
            if (edge.Value < 0 || edge.Value >= edgeCount)
            {
                return $"перекрытое ребро {edge.Value} отсутствует в графе (рёбер {edgeCount})";
            }
        }

        foreach (var (edge, capacity) in Capacity)
        {
            if (edge.Value < 0 || edge.Value >= edgeCount)
            {
                return $"ребро {edge.Value} с ёмкостью отсутствует в графе (рёбер {edgeCount})";
            }

            if (capacity < 0)
            {
                return $"ёмкость ребра {edge.Value} отрицательная ({capacity})";
            }
        }

        return null;
    }
}

/// <summary>Сохранение и загрузка сценария в JSON.</summary>
public static class ScenarioStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(ScenarioState state, string path)
    {
        var dto = new ScenarioDto
        {
            Version = CurrentVersion,
            GraphFile = state.GraphFile,
            Load = state.Load,
            From = state.From?.Value,
            To = state.To?.Value,
            Blocked = state.Blocked.Select(edge => edge.Value).ToArray(),
            Capacity = state.Capacity.ToDictionary(pair => pair.Key.Value, pair => pair.Value),
            Bounds = state.Bounds is { } bounds
                ? new BoundsDto
                {
                    MinLat = bounds.MinLat,
                    MinLon = bounds.MinLon,
                    MaxLat = bounds.MaxLat,
                    MaxLon = bounds.MaxLon,
                }
                : null,
            Vehicle = new VehicleDto
            {
                HeightM = state.Vehicle.Height.Value,
                WidthM = state.Vehicle.Width.Value,
                WeightTonnes = state.Vehicle.WeightTonnes,
                MaxSpeedKph = state.Vehicle.MaxSpeed.Value,
                Count = state.Vehicle.Count,
                HeadwaySeconds = state.Vehicle.Headway.Value,
            },
        };

        File.WriteAllText(path, JsonSerializer.Serialize(dto, Options));
    }

    public static ScenarioState Load(string path)
    {
        var json = File.ReadAllText(path);
        ScenarioDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ScenarioDto>(json, Options);
        }
        catch (JsonException error)
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"сценарий «{path}»: некорректный JSON ({error.Message})");
        }

        if (dto is null)
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"сценарий «{path}» пуст");
        }

        if (dto.Version != CurrentVersion)
        {
            throw new CoreException(
                ErrorCode.InvalidScenario,
                $"сценарий версии {dto.Version}, программа ожидает {CurrentVersion}");
        }

        var vehicle = dto.Vehicle
                      ?? throw new CoreException(ErrorCode.InvalidScenario, "в сценарии нет машины");

        var created = new Vehicle(
            Meters.Create(vehicle.HeightM),
            Meters.Create(vehicle.WidthM),
            vehicle.WeightTonnes,
            Kph.Create(vehicle.MaxSpeedKph),
            count: Math.Max(1, vehicle.Count),
            headway: Seconds.Create(Math.Max(0, vehicle.HeadwaySeconds)));

        var blocked = (dto.Blocked ?? Array.Empty<int>()).Select(value => new EdgeId(value)).ToArray();
        var capacity = (dto.Capacity ?? new Dictionary<int, int>())
            .ToDictionary(pair => new EdgeId(pair.Key), pair => pair.Value);

        return new ScenarioState(
            created,
            Math.Clamp(dto.Load, 0, 1),
            blocked,
            capacity,
            dto.From is { } from ? new NodeId(from) : null,
            dto.To is { } to ? new NodeId(to) : null,
            dto.GraphFile,
            dto.Bounds is { } b
                ? new GraphBounds(b.MinLat, b.MinLon, b.MaxLat, b.MaxLon)
                : null);
    }

    private sealed class ScenarioDto
    {
        public int Version { get; set; }

        public string? GraphFile { get; set; }

        public double Load { get; set; }

        public int? From { get; set; }

        public int? To { get; set; }

        public int[]? Blocked { get; set; }

        public Dictionary<int, int>? Capacity { get; set; }

        public BoundsDto? Bounds { get; set; }

        public VehicleDto? Vehicle { get; set; }
    }

    private sealed class BoundsDto
    {
        public double MinLat { get; set; }

        public double MinLon { get; set; }

        public double MaxLat { get; set; }

        public double MaxLon { get; set; }
    }

    private sealed class VehicleDto
    {
        public double HeightM { get; set; }

        public double WidthM { get; set; }

        public double WeightTonnes { get; set; }

        public double MaxSpeedKph { get; set; }

        public int Count { get; set; } = 1;

        public double HeadwaySeconds { get; set; }
    }
}
