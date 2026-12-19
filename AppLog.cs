// CrispShot - fast Windows screenshot tool
using System.Text;

namespace CrispShot;

/// <summary>
/// Minimal, dependency-free application log. Writes to
/// %LocalAppData%\CrispShot\logs\crispshot.log and never throws: logging must
/// never be able to take the app down or block the UI.
/// </summary>
internal static class AppLog
{
    private static readonly object Gate = new();
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CrispShot",
        "logs");

    private const long MaxBytes = 1024 * 1024; // 1 MB, then rotate to .1
    private const int MaxMessageLength = 8000;

    public static string Directory => Dir;

    public static string FilePath => Path.Combine(Dir, "crispshot.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            var sb = new StringBuilder(160);
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
              .Append(" [").Append(level).Append("] ")
              .Append(message);
            if (exception != null)
            {
                sb.AppendLine();
                sb.Append(exception);
            }

            string line = sb.ToString();
            if (line.Length > MaxMessageLength) line = line[..MaxMessageLength] + "…";

            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Dir);
                RotateIfNeeded();
                File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging is best effort only.
        }
    }

    private static void RotateIfNeeded()
    {
        try
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists || file.Length < MaxBytes) return;
            string backup = FilePath + ".1";
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(FilePath, backup);
        }
        catch
        {
            // If rotation fails, keep appending to the existing file.
        }
    }

    public static void OpenLogFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Error("Could not open the log folder.", ex);
        }
    }
}

