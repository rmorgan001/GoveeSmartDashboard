namespace GoVeeSmartDashboard.Models;
public sealed record LogEntry(int LogNumber, DateTimeOffset Timestamp, LogCategory Category, string Message)
{
    public string DisplayText => $"{LogNumber:D7}|{Timestamp:yyyy-MM-dd HH:mm:ss.fff}|{Category.ToString(),-7}|{Message}";
}

public enum LogCategory
{
    Info,      // 0
    Data,      // 1
    Action,    // 2
    Warning,   // 3
    Error,     // 4
    Critical   // 5
}
