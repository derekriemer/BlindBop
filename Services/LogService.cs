using System.IO;

namespace BlindBop.Services;

public static class LogService
{
    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BlindBop",
        "blindbop.log");

    public static void Log(Exception exception)
    {
        LogMessage(exception.ToString());
    }

    public static void LogMessage(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {message}\n\n");
        }
        catch
        {
        }
    }
}
