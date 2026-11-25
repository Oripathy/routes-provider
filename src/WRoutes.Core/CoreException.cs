namespace WRoutes.Core;

/// <summary>Код ошибки, по которому интерфейс выбирает текст и подсказку.</summary>
public enum ErrorCode
{
    NotFinite,
    Negative,
    OutOfRange,
    EmptyGraph,
    NoPath,
    InvalidScenario,
}

/// <summary>Ошибка ядра. Внешние, человеческие тексты формирует слой приложения.</summary>
public sealed class CoreException : Exception
{
    public CoreException(ErrorCode code, string message, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
    }

    public ErrorCode Code { get; }
}
