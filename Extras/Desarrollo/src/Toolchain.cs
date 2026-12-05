using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DescargaLocal
{
    sealed class Toolchain
    {
        const string FfmpegZip = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";
        readonly string root;
        readonly SemaphoreSlim engineUpdate = new SemaphoreSlim(1, 1);
        string checkedDeno;
        DateTime checkedDenoTime;
        public readonly string Cache, DenoCache;
        public string YtDlp { get { return Find("yt-dlp.exe", "yt-dlp"); } }
        public string Deno { get { return Find("deno.exe", "deno"); } }
        public string Ffmpeg { get { return Find("ffmpeg.exe", "ffmpeg", "ffprobe.exe"); } }

        static Toolchain()
        {
            // The portable .NET Framework executable otherwise inherits legacy TLS defaults.
            AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto", false);
            AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions", false);
        }

        public Toolchain(string data)
        {
            root = Path.Combine(data, "herramientas");
            Cache = Path.Combine(data, "cache", "yt-dlp");
            DenoCache = Path.Combine(data, "cache", "deno");
        }

        string Local(string part, string file) { return Path.Combine(root, part, file); }

        string Find(string file, string part, string companion = null)
        {
            var local = Local(part, file);
            if (File.Exists(local) && HasCompanion(local, companion)) return local;
            foreach (var item in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var folder = item.Trim().Trim('"');
                if (!Path.IsPathRooted(folder)) continue;
                try
                {
                    var path = Path.Combine(folder, file);
                    if (File.Exists(path) && HasCompanion(path, companion)) return path;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        static bool HasCompanion(string path, string companion)
        {
            return companion == null || File.Exists(Path.Combine(Path.GetDirectoryName(path), companion));
        }

        public void Prepare(bool ffmpeg, bool automatic, Action<string> status, CancellationToken token)
        {
            if (YtDlp == null) UpdateEngine(status, token);
            else if (automatic && AutoCheckDue())
            {
                try { UpdateEngine(status, token, true); }
                catch (Exception e)
                {
                    if (!(e is IOException || e is WebException || e is InvalidOperationException || e is ArgumentException || e is UnauthorizedAccessException)) throw;
                    status("La comprobación falló. Se usará el motor disponible. " + e.Message);
                }
                finally { if (!token.IsCancellationRequested) TryMarkChecked(); }
            }
            var deno = Deno;
            bool ready = deno != null && DenoSupportsEjs(deno, token);
            if (!ready)
            {
                status("Preparando Deno…");
                var asset = ReleaseAsset("denoland/deno", "deno-x86_64-pc-windows-msvc.zip", token);
                InstallArchive("deno", (string)asset["browser_download_url"], (string)asset["digest"],
                    new[] { "deno.exe" }, status, token);
            }
            if (ffmpeg && Ffmpeg == null)
            {
                status("Preparando FFmpeg…");
                var files = new[] { "ffmpeg.exe", "ffprobe.exe" };
                try
                {
                    var checksum = ReadText(FfmpegZip + ".sha256", token);
                    InstallArchive("ffmpeg", FfmpegZip, checksum, files, status, token);
                }
                catch (WebException)
                {
                    token.ThrowIfCancellationRequested();
                    status("Probando la compilación de FFmpeg de yt-dlp…");
                    var asset = ReleaseAsset("yt-dlp/FFmpeg-Builds", "ffmpeg-master-latest-win64-gpl.zip", token);
                    InstallArchive("ffmpeg", (string)asset["browser_download_url"], (string)asset["digest"], files, status, token);
                }
            }
        }

        public double? MeasureAudioBitrate(string file, CancellationToken token)
        {
            var ffmpeg = Ffmpeg;
            if (ffmpeg == null || !File.Exists(file)) return null;
            var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg), "ffprobe.exe");
            if (!File.Exists(ffprobe)) return null;

            try
            {
                var json = new StringBuilder();
                var args = new[] { "-v", "error", "-show_entries", "stream=codec_type,bit_rate:format=bit_rate,duration", "-of", "json", file };
                var exit = Runner.Run(ffprobe, args, DenoCache, (line, error) =>
                {
                    if (!error && line != null) json.AppendLine(line);
                }, token);
                if (exit != 0 || json.Length == 0) return null;

                var values = new JavaScriptSerializer { MaxJsonLength = 1000000 }
                    .Deserialize<Dictionary<string, object>>(json.ToString());
                if (values == null) return null;
                object rawStreams;
                var streams = values.TryGetValue("streams", out rawStreams) ? rawStreams as IEnumerable : null;
                double? audioBitrate = null;
                int audioStreams = 0;
                bool hasVideo = false;
                if (streams != null)
                {
                    foreach (var stream in streams.OfType<IDictionary<string, object>>())
                    {
                        object codec;
                        var type = stream.TryGetValue("codec_type", out codec) ? codec as string : null;
                        if (string.Equals(type, "video", StringComparison.OrdinalIgnoreCase)) hasVideo = true;
                        if (string.Equals(type, "audio", StringComparison.OrdinalIgnoreCase))
                        {
                            audioStreams++;
                            if (audioStreams == 1) audioBitrate = ProbeBitrate(stream);
                        }
                    }
                }
                if (audioStreams == 0) return null;
                if (hasVideo || audioStreams > 1) return audioBitrate / 1000.0;

                object rawFormat;
                var format = values.TryGetValue("format", out rawFormat) ? rawFormat as IDictionary<string, object> : null;
                var duration = format == null ? null : ProbeValue(format, "duration");
                var bytes = new FileInfo(file).Length;
                // Some codecs report a nominal stream bitrate. Use the actual size for a single audio track.
                if (bytes > 0 && duration.HasValue) return bytes * 8.0 / duration.Value / 1000.0;
                return ((format == null ? null : ProbeBitrate(format)) ?? audioBitrate) / 1000.0;
            }
            catch (Exception error)
            {
                if (error is IOException || error is UnauthorizedAccessException || error is Win32Exception ||
                    error is ArgumentException || error is InvalidOperationException)
                    return null;
                throw;
            }
        }

        static double? ProbeBitrate(IDictionary<string, object> values)
        {
            var bitrate = ProbeValue(values, "bit_rate");
            return bitrate.HasValue && bitrate.Value < 1000000000 ? bitrate : null;
        }

        static double? ProbeValue(IDictionary<string, object> values, string name)
        {
            object value;
            double number;
            return values.TryGetValue(name, out value) && value != null &&
                double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out number) && number > 0 && number < 1000000000
                ? (double?)number : null;
        }

        bool DenoSupportsEjs(string executable, CancellationToken token)
        {
            var stamp = File.GetLastWriteTimeUtc(executable);
            if (executable == checkedDeno && stamp == checkedDenoTime) return true;
            var version = new Version(0, 0);
            try
            {
                var exitCode = Runner.Run(executable, new[] { "--version" }, DenoCache, (line, error) =>
                {
                    var match = Regex.Match(line, @"^deno (\d+\.\d+\.\d+)");
                    if (match.Success) Version.TryParse(match.Groups[1].Value, out version);
                }, token);
                if (exitCode != 0 || version == null || version < new Version(2, 3)) return false;
                checkedDeno = executable;
                checkedDenoTime = stamp;
                return true;
            }
            catch (Win32Exception) { return false; }
        }

        string LastCheck { get { return Path.Combine(root, "ultima-comprobacion"); } }

        bool AutoCheckDue()
        {
            return DateTime.UtcNow - File.GetLastWriteTimeUtc(LastCheck) >= TimeSpan.FromDays(7);
        }

        void TryMarkChecked()
        {
            try
            {
                Directory.CreateDirectory(root);
                File.WriteAllText(LastCheck, DateTime.UtcNow.ToString("o"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void UpdateEngine(Action<string> status, CancellationToken token, bool preserveCurrent = false)
        {
            engineUpdate.Wait(token);
            try { UpdateEngineCore(status, token, preserveCurrent); }
            finally { engineUpdate.Release(); }
        }

        void UpdateEngineCore(Action<string> status, CancellationToken token, bool preserveCurrent)
        {
            status("Comprobando el motor de descarga…");
            var asset = ReleaseAsset("yt-dlp/yt-dlp", "yt-dlp.exe", token, preserveCurrent ? YtVersion(token) : null,
                preserveCurrent ? 6000 : 20000);
            if (asset == null) { TryMarkChecked(); return; }
            var current = Local("yt-dlp", "yt-dlp.exe");
            var digest = Checksum((string)asset["digest"]);
            if (File.Exists(current) && FileHash(current) == digest)
            {
                TryMarkChecked();
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(current));
            var incoming = current + ".nuevo";
            try
            {
                FetchFile((string)asset["browser_download_url"], incoming, digest, status, "yt-dlp", token);
                token.ThrowIfCancellationRequested();
                Replace(incoming, current);
                TryMarkChecked();
            }
            finally { if (File.Exists(incoming)) File.Delete(incoming); }
        }

        Version YtVersion(CancellationToken token)
        {
            Version version = null;
            try
            {
                var exitCode = Runner.Run(YtDlp, new[] { "--ignore-config", "--no-plugin-dirs", "--version" }, DenoCache, (line, error) =>
                {
                    if (!error) version = ParseRelease(line);
                }, token);
                return exitCode == 0 ? version : null;
            }
            catch (Win32Exception) { return null; }
        }

        static Version ParseRelease(string value)
        {
            var match = Regex.Match(value ?? "", @"^\s*v?(\d+\.\d+\.\d+(?:\.\d+)?)");
            Version version;
            return match.Success && Version.TryParse(match.Groups[1].Value, out version) ? version : null;
        }

        static Dictionary<string, object> ReleaseAsset(string repo, string name, CancellationToken token, Version current = null, int timeout = 20000)
        {
            var url = "https://api.github.com/repos/" + repo + "/releases/latest";
            var parser = new JavaScriptSerializer { MaxJsonLength = 4000000 };
            var release = parser.Deserialize<Dictionary<string, object>>(ReadText(url, token, timeout));
            object assets;
            if (release != null && release.TryGetValue("assets", out assets))
            {
                object tag;
                if (current != null && release.TryGetValue("tag_name", out tag))
                {
                    var latest = ParseRelease(tag as string);
                    if (latest != null && latest <= current) return null;
                }
                foreach (var asset in ((IEnumerable)assets).OfType<Dictionary<string, object>>())
                {
                    if (!Equals(asset["name"], name)) continue;
                    if (!asset.ContainsKey("digest") || !(asset["digest"] is string) ||
                        !(asset["browser_download_url"] is string) ||
                        !((string)asset["browser_download_url"]).StartsWith("https://github.com/" + repo + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                        break;
                    return asset;
                }
            }
            throw new IOException("La publicación de " + repo + " no ofrece el archivo esperado con su SHA-256.");
        }

        void InstallArchive(string part, string url, string hash, string[] files, Action<string> status, CancellationToken token)
        {
            var folder = Path.Combine(root, part);
            var staging = folder + ".preparando";
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            try
            {
                var archive = Path.Combine(staging, "paquete.zip");
                FetchFile(url, archive, Checksum(hash), status, part, token);
                status("Extrayendo " + part + "…");
                using (var zip = ZipFile.OpenRead(archive))
                {
                    foreach (var file in files)
                    {
                        var entry = zip.Entries.SingleOrDefault(e => e.FullName == file ||
                            e.FullName.EndsWith("/bin/" + file, StringComparison.Ordinal));
                        if (entry == null || entry.Length <= 0 || entry.Length > 300L * 1024 * 1024)
                            throw new IOException("El paquete no contiene un archivo válido: " + file);
                        using (var input = entry.Open())
                        using (var output = File.Create(Path.Combine(staging, file)))
                            Copy(input, output, null, token);
                    }
                }
                File.Delete(archive);
                token.ThrowIfCancellationRequested();
                if (!Directory.Exists(folder)) Directory.Move(staging, folder);
                else
                    foreach (var file in files) Replace(Path.Combine(staging, file), Path.Combine(folder, file));
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string from, string to, int flags);

        public static void Replace(string incoming, string current)
        {
            if (!MoveFileEx(incoming, current, 9))
                throw new IOException("No se pudo guardar " + Path.GetFileName(current) + ".", new Win32Exception());
        }

        internal static string ReadText(string url, CancellationToken token, int timeout = 20000)
        {
            using (var buffer = new MemoryStream())
            {
                Fetch(url, buffer, null, 4000000, token, timeout);
                return Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
            }
        }

        internal static byte[] ReadThumbnail(Uri url, CancellationToken token)
        {
            using (var buffer = new MemoryStream())
            {
                Fetch(url.AbsoluteUri, buffer, null, 1000000, token, 4500);
                return buffer.ToArray();
            }
        }

        static void FetchFile(string url, string target, string digest, Action<string> status, string label, CancellationToken token)
        {
            status("Descargando " + label + "…");
            using (var output = File.Create(target))
                Fetch(url, output, mb => status("Descargando " + label + " · " + mb + " MB"), 300L * 1024 * 1024, token);
            if (FileHash(target) != digest)
                throw new IOException("El SHA-256 de " + label + " no coincide. Vuelve a intentar la descarga.");
        }

        static string Checksum(string value)
        {
            var match = Regex.Match(value ?? "", @"^\s*(?:sha256:)?([a-fA-F0-9]{64})(?:\s|$)");
            if (!match.Success) throw new IOException("El servidor no entregó un SHA-256 válido.");
            return match.Groups[1].Value.ToLowerInvariant();
        }

        static string FileHash(string path)
        {
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(path))
                return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        static void Fetch(string url, Stream target, Action<long> update, long limit, CancellationToken token, int timeout = 20000)
        {
            token.ThrowIfCancellationRequested();
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "DescargaLocal/1.0";
            request.Timeout = timeout;
            request.ReadWriteTimeout = timeout;
            request.MaximumAutomaticRedirections = 5;
            using (token.Register(request.Abort))
            {
                try
                {
                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        if (response.ResponseUri.Scheme != "https" || response.ContentLength > limit)
                            throw new IOException("La respuesta no cumple los requisitos de la descarga.");
                        using (var input = response.GetResponseStream()) Copy(input, target, update, token, limit);
                    }
                }
                catch (WebException) { token.ThrowIfCancellationRequested(); throw; }
                catch (IOException) { token.ThrowIfCancellationRequested(); throw; }
            }
        }

        static void Copy(Stream input, Stream output, Action<long> update, CancellationToken token, long limit = long.MaxValue)
        {
            var buffer = new byte[65536];
            long total = 0, last = 0;
            int amount;
            while ((amount = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                total += amount;
                if (total > limit) throw new IOException("El paquete excede el tamaño permitido.");
                output.Write(buffer, 0, amount);
                if (update != null && total - last >= 4 * 1024 * 1024)
                {
                    last = total;
                    update(total / (1024 * 1024));
                }
            }
        }
    }
}
