using WRoutes.Core.Geo;
using WRoutes.Core.Units;

namespace WRoutes.Core.Domain;

/// <summary>Идентификатор перекрёстка: индекс в массиве узлов.</summary>
public readonly record struct NodeId(int Value);

/// <summary>Идентификатор участка дороги: индекс в массиве рёбер.</summary>
public readonly record struct EdgeId(int Value);

/// <summary>Класс дороги. Влияет на скорость и ёмкость по умолчанию.</summary>
public enum RoadClass
{
    Motorway,
    Trunk,
    Primary,
    Secondary,
    Tertiary,
    Residential,
    Service,
    Track,
    Other,
}

/// <summary>Особенности участка.</summary>
[Flags]
public enum EdgeFlags
{
    None = 0,
    Tunnel = 1 << 0,
    Bridge = 1 << 1,
    Unpaved = 1 << 2,
    Roundabout = 1 << 3,
}

/// <summary>Перекрёсток или точка на дороге.</summary>
public readonly record struct Node(GeoPoint Position, byte Signals);

/// <summary>Направленный участок дороги между двумя узлами.</summary>
public readonly record struct Edge(
    NodeId From,
    NodeId To,
    Meters Length,
    Kph SpeedLimit,
    byte Lanes,
    byte Signals,
    VehiclesPerHour Capacity,
    Meters? MaxHeight,
    double? MaxWeight,
    RoadClass Class,
    EdgeFlags Flags,
    int FirstGeometryPoint,
    int GeometryPointCount);
