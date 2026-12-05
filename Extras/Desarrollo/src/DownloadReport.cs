using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DescargaLocal
{
    sealed class DownloadReport
    {
        readonly object gate = new object();
        readonly HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly StringBuilder messages = new StringBuilder();
        string stage;
        TransferProgress transfer;
        bool saving;
        string itemTitle;

        public int FileCount { get { return paths.Count; } }
        public int ReportedEntries { get; private set; }
        public long Bytes { get; private set; }
        public int MeasuredFiles { get; private set; }
        public string FirstFile { get; private set; }
        public string Folder { get; private set; }
        public string AnalysisMessage { get; private set; }
        public string Error { get; private set; }
        public string Diagnostics { get { return messages.ToString(); } }
        public string ItemTitle { get { lock (gate) return itemTitle; } }

        public void Stage(string message)
        {
            lock (gate) { stage = message; transfer = null; saving = false; }
        }

        public void TakeProgress(out string message, out TransferProgress progress, out bool writing)
        {
            lock (gate)
            {
                message = stage;
                progress = transfer;
                writing = saving;
                stage = null;
                transfer = null;
                saving = false;
            }
        }

        public void Receive(string line, bool error)
        {
            if (line.StartsWith("DL_TITLE\t", StringComparison.Ordinal))
            {
                try
                {
                    var title = new JavaScriptSerializer().Deserialize<string>(line.Substring("DL_TITLE\t".Length));
                    lock (gate) itemTitle = title;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                return;
            }
            TransferProgress progress;
            if (TransferProgress.TryParse(line, out progress))
            {
                lock (gate) { transfer = progress; stage = null; saving = false; }
                return;
            }
            if (line == "DL_PROCESS")
            {
                lock (gate) { transfer = null; stage = null; saving = true; }
                return;
            }
            if (line.StartsWith("DL_FILE\t", StringComparison.Ordinal))
            {
                var path = line.Substring("DL_FILE\t".Length);
                RecordFile(path);
                line = "Archivo: " + path;
            }
            lock (gate)
            {
                if (error && line.StartsWith("ERROR:", StringComparison.Ordinal)) Error = line;
                if (messages.Length > 56000) messages.Remove(0, messages.Length - 42000);
                if (line.Length > 0) messages.AppendLine(line.Length > 8192 ? line.Substring(0, 8192) : line);
            }
        }

        void RecordFile(string path)
        {
            if (!File.Exists(path)) return;
            long? size = null;
            try { size = new FileInfo(path).Length; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            lock (gate)
            {
                ReportedEntries++;
                if (!paths.Add(path)) return;
                if (size.HasValue) { Bytes += size.Value; MeasuredFiles++; }
                if (FirstFile == null) FirstFile = path;
                var parent = Path.GetDirectoryName(path);
                if (Folder == null) Folder = parent;
                else while (Folder != null && !Contains(Folder, parent)) Folder = Path.GetDirectoryName(Folder);
            }
        }

        public void PrefixAudioFiles(string ffmpeg, bool keepNumber, CancellationToken token)
        {
            var files = paths.ToArray();
            int complete = 0, partial = 0, unchanged = 0;
            for (int i = 0; i < files.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                Stage(files.Length == 1 ? "Analizando tonalidad y BPM…" :
                    "Analizando tonalidad y BPM · " + (i + 1) + " de " + files.Length);
                var file = files[i];
                try
                {
                    var result = KeyFinder.Analyze(ffmpeg, file, token);
                    if (result.Prefix == null) { unchanged++; continue; }
                    var filename = Path.GetFileName(file);
                    var position = keepNumber ? Regex.Match(filename, @"^\d{6,} - ").Length : 0;
                    if (!filename.Substring(position).StartsWith(result.Prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var renamed = Path.Combine(Path.GetDirectoryName(file), filename.Insert(position, result.Prefix));
                        token.ThrowIfCancellationRequested();
                        File.Move(file, renamed);
                        paths.Remove(file);
                        paths.Add(renamed);
                        if (string.Equals(FirstFile, file, StringComparison.OrdinalIgnoreCase)) FirstFile = renamed;
                    }
                    if (result.Key != null && result.Bpm.HasValue) complete++;
                    else partial++;
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is UnauthorizedAccessException || error is Win32Exception ||
                          error is ArgumentException || error is InvalidOperationException)) throw;
                    unchanged++;
                    Receive("Key Finder · " + Path.GetFileName(file) + " · " + error.Message, true);
                }
            }
            if (files.Length == 1 && complete == 0)
                AnalysisMessage = partial == 1 ? "Key Finder añadió el dato que pudo estimar con confianza." :
                    "Key Finder dejó el nombre original. La detección fue inconcluyente o no se pudo aplicar el prefijo.";
            else if (files.Length > 1 && partial + unchanged > 0)
                AnalysisMessage = "Key Finder · " + complete + " completos, " + partial + " parciales y " + unchanged + " con el nombre original.";
        }

        static bool Contains(string root, string path)
        {
            return string.Equals(root, path, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }

    sealed class TransferProgress
    {
        public double? Index, Count, Received, Total, Speed, Eta;
        public bool Estimated;

        public static bool TryParse(string line, out TransferProgress progress)
        {
            progress = null;
            if (!line.StartsWith("DL_PROGRESS\t", StringComparison.Ordinal)) return false;
            var fields = line.Split('\t');
            if (fields.Length != 8) return false;
            var exact = Number(fields[4]);
            var estimate = Number(fields[5]);
            progress = new TransferProgress {
                Index = Number(fields[1]), Count = Number(fields[2]), Received = Number(fields[3]),
                Total = exact ?? estimate, Estimated = !exact.HasValue && estimate.HasValue,
                Speed = Number(fields[6]), Eta = Number(fields[7])
            };
            return true;
        }

        static double? Number(string value)
        {
            double number;
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                number >= 0 && !double.IsInfinity(number) ? (double?)number : null;
        }

        public static string Size(double bytes)
        {
            var units = new[] { "B", "KB", "MB", "GB", "TB" };
            var unit = 0;
            while (bytes >= 1000 && unit < units.Length - 1) { bytes /= 1000; unit++; }
            return bytes.ToString(unit == 0 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + units[unit];
        }

        public static string Duration(TimeSpan time)
        {
            if (time.TotalSeconds < 1) return "< 1 s";
            if (time.TotalMinutes < 1) return time.Seconds + " s";
            if (time.TotalHours < 1) return (int)time.TotalMinutes + " min " + time.Seconds + " s";
            return (int)time.TotalHours + " h " + time.Minutes + " min";
        }
    }
}
