namespace WRoutes.Core.Checks;

/// <summary>
/// Временный каталог для проверок. Системный Temp в этой среде недоступен,
/// поэтому пишем рядом с исполняемым файлом проверок.
/// </summary>
internal static class CheckTemp
{
    public static string Directory()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "checks-tmp");
        System.IO.Directory.CreateDirectory(path);
        return path;
    }
}
