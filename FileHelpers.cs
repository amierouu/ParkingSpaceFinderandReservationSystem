using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ParkingReservationSystem
{
    static class FileHelper
    {
        public static readonly string DataDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        public static readonly string LogsDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");

        public static string GetDataPath(string fileName) => Path.Combine(DataDirectory, fileName);
        public static string GetLogPath(string fileName) => Path.Combine(LogsDirectory, fileName);

        public static void EnsureDirectoryForFile(string path)
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
            }
            catch { }
        }

        public static void WriteAllLinesAtomic(string path, IEnumerable<string> lines, bool makeBackup = true)
        {
            EnsureDirectoryForFile(path);
            var tmp = path + ".tmp";
            try
            {
                File.WriteAllLines(tmp, lines);
                if (makeBackup && File.Exists(path))
                {
                    var bak = path + "." + DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak";
                    try { File.Copy(path, bak, true); } catch { }
                }
                File.Copy(tmp, path, true);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        public static string[] ReadAllLinesSafe(string path)
        {
            try
            {
                if (!File.Exists(path)) return Array.Empty<string>();
                return File.ReadAllLines(path);
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        public static void EnsureFileExists(string path, IEnumerable<string>? initialLines = null)
        {
            try
            {
                EnsureDirectoryForFile(path);
                if (!File.Exists(path))
                {
                    initialLines ??= Array.Empty<string>();
                    WriteAllLinesAtomic(path, initialLines, makeBackup: false);
                }
            }
            catch { }
        }

        // CSV helpers: escape a field for CSV (quotes), and parse a CSV line into fields.
        public static string EscapeCsv(string value)
        {
            if (value == null) return "";
            if (value.Contains('"')) value = value.Replace("\"", "\"\"");
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
                return '"' + value + '"';
            return value;
        }

        public static string[] ParseCsvLine(string line)
        {
            if (line == null) return Array.Empty<string>();
            var fields = new List<string>();
            var sb = new System.Text.StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        // double quote escape
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++; // skip next quote
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else sb.Append(ch);
                }
                else
                {
                    if (ch == ',')
                    {
                        fields.Add(sb.ToString()); sb.Clear();
                    }
                    else if (ch == '"')
                    {
                        inQuotes = true;
                    }
                    else sb.Append(ch);
                }
            }
            fields.Add(sb.ToString());
            return fields.ToArray();
        }
    }

    static class Logger
    {
        private const string DefaultLogFileName = "app.log";

        public static void LogInfo(string message) => Log("INFO", message);
        public static void LogError(string message) => Log("ERROR", message);

        private static void Log(string level, string message)
        {
            try
            {
                var path = FileHelper.GetLogPath(DefaultLogFileName);
                FileHelper.EnsureDirectoryForFile(path);
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {level}: {message}";
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch { }
        }
    }
}
