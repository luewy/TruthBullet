namespace TruthBullet.Models;

public enum StatusSeverity
{
    Info,
    Success,
    Warning,
    Error
}

public enum LauncherState
{
    MissingGamePath,
    QueryingServers,
    Ready,
    PreparingConfig,
    Launching,
    GameRunning
}

public record OperationResult(bool Success, string Message, StatusSeverity Severity = StatusSeverity.Info);

public record CacheClearResult(bool Success, long FreedBytes, int DeletedFiles, int SkippedFiles, string Message);

public record ConsoleLogResult(bool Found, string? LastAddress, string Message);
