using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace DescargaLocal
{
    enum Output { Original, Mp3, M4a, Mp4, Wav, Ogg, Opus }

    sealed class Download
    {
        static readonly string[] Hosts = { "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be" };
        static readonly string[] Heights = { "", "2160", "1080", "720", "480" };
        public Output Format;
        public int Resolution;
        public bool Compatible, Playlist, Metadata, Inspect, AnalyzeAudio;
        public bool NumberPlaylist = true, PlaylistFolder = true;
        public string PlaylistItems;
        public string Folder;
        public string[] Urls;

        public const int AacTargetKbps = 256;
        public const int OpusTargetKbps = 160;
        public const string BestAudioSelector = "bestaudio/best";

        public static string NativeAudioFilter(Output format)
        {
            switch (format)
            {
                case Output.Mp3: return "[acodec=mp3]";
                case Output.Wav: return "[ext=wav]";
                case Output.Ogg: return "[acodec=vorbis]";
                case Output.Opus: return "[acodec=opus]";
                default: return null;
            }
        }

        static string PreferNativeAudio(Output format)
        {
            return "ba" + NativeAudioFilter(format) + "/" + BestAudioSelector;
        }

        public static int? MaxHeight(int index)
        {
            return index == 0 ? (int?)null : int.Parse(Heights[index], CultureInfo.InvariantCulture);
        }

        public static string[] Parse(string input)
        {
            var links = new List<string>();
            foreach (var value in Regex.Split(input.Trim(), @"\s+").Where(value => value.Length > 0))
            {
                Uri url;
                if (!TryYoutubeUrl(value, out url))
                    throw new ArgumentException("Pega el enlace de un vídeo o una lista de YouTube. Puedes separar varios por espacios.");
                links.Add(url.AbsoluteUri);
            }
            if (links.Count == 0) throw new ArgumentException("Pega primero un enlace de YouTube.");
            return links.Distinct(StringComparer.Ordinal).ToArray();
        }

        public static bool IsPlaylist(string value)
        {
            Uri url;
            if (!TryYoutubeUrl(value, out url)) return false;
            var path = url.AbsolutePath.TrimEnd('/').ToLowerInvariant();
            return path == "/playlist" || path == "/watch_videos" || path == "/embed/videoseries" || path == "/embed" ||
                (path == "/watch" && !HasParameter(url, "v"));
        }

        public static bool HasPlaylist(string value)
        {
            Uri url;
            return TryYoutubeUrl(value, out url) && HasParameter(url, "list");
        }

        static bool TryYoutubeUrl(string value, out Uri url)
        {
            var candidate = value.IndexOf("://", StringComparison.Ordinal) < 0 ? "https://" + value : value;
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out url) || (url.Scheme != "https" && url.Scheme != "http") ||
                !url.IsDefaultPort || url.UserInfo.Length != 0 || !Hosts.Contains(url.Host))
                return false;
            if (url.Scheme == "http") url = new UriBuilder(url) { Scheme = "https", Port = -1 }.Uri;
            var path = url.AbsolutePath.TrimEnd('/');
            if (url.Host == "youtu.be") return Regex.IsMatch(path, @"^/[\w-]{11}$");
            switch (path.ToLowerInvariant())
            {
                case "/playlist":
                case "/embed/videoseries":
                case "/embed":
                    return HasParameter(url, "list");
                case "/watch":
                    return HasParameter(url, "v") || HasParameter(url, "list");
                case "/watch_videos":
                    return HasParameter(url, "video_ids");
                default:
                    return Regex.IsMatch(path, @"^/(?:shorts|live|embed|v)/[\w-]{11}$|^/clip/[\w-]+$", RegexOptions.IgnoreCase);
            }
        }

        static bool HasParameter(Uri url, string name)
        {
            return Regex.IsMatch(url.Query, @"(?:^\?|&)" + name + "=[^&]+");
        }

        public bool NeedsFfmpeg { get { return !Inspect; } }

        public IEnumerable<string> Arguments(Toolchain tools, string staging)
        {
            var args = new List<string> {
                "--ignore-config", "--no-plugin-dirs", "--no-color", "--encoding", "utf-8",
                "--cache-dir", tools.Cache, "--socket-timeout", "18", "--extractor-retries", "2",
                "--js-runtimes", "deno:" + tools.Deno
            };
            if (Inspect) args.AddRange(new[] { "--no-playlist", "--list-formats" });
            else
            {
                args.AddRange(new[] {
                    Playlist ? "--yes-playlist" : "--no-playlist", "--no-abort-on-error",
                    "--windows-filenames", "--no-overwrites", "--continue", "--newline", "--no-simulate",
                    "--concurrent-fragments", "4", "--progress", "--progress-delta", "0.25",
                    "--progress-template", "download:DL_PROGRESS\t%(info.playlist_index)s\t%(info.playlist_count)s\t%(progress.downloaded_bytes)s\t%(progress.total_bytes)s\t%(progress.total_bytes_estimate)s\t%(progress.speed)s\t%(progress.eta)s",
                    "--progress-template", "postprocess:DL_PROCESS",
                    "--print", "before_dl:DL_TITLE\t%(title)j",
                    "--print", "after_move:DL_FILE\t%(filepath)s",
                    "-P", "home:" + Folder
                });
                var template = "%(title).100B [%(id)s].%(ext)s";
                if (Playlist)
                {
                    if (NumberPlaylist) template = "%(playlist_index&{:06d} - |)s" + template;
                    if (PlaylistFolder) template = "%(playlist_title|Sueltos).60B%(playlist_id& [{}]|)s/" + template;
                    if (!string.IsNullOrEmpty(PlaylistItems)) args.AddRange(new[] { "--playlist-items", PlaylistItems });
                    args.Add("--lazy-playlist");
                }
                args.AddRange(new[] { "-o", template });
                args.AddRange(new[] { "-P", "temp:" + staging, "--ffmpeg-location", tools.Ffmpeg });
                switch (Format)
                {
                    case Output.Original:
                        args.AddRange(new[] { "-f", BestAudioSelector, "-x", "--audio-format", "m4a>m4a/wav" });
                        break;
                    case Output.Mp3:
                        // yt-dlp quality 0 maps to the encoder's highest VBR quality, not 0 kbps.
                        args.AddRange(new[] { "-f", PreferNativeAudio(Format), "-x", "--audio-format", "mp3", "--audio-quality", "0" });
                        break;
                    case Output.M4a:
                        args.AddRange(new[] { "-f", "ba[ext=m4a][acodec^=mp4a.40]/ba[ext=m4a][acodec=aac]/" + BestAudioSelector,
                            "-x", "--audio-format", "m4a", "--audio-quality", AacTargetKbps.ToString(CultureInfo.InvariantCulture) + "K" });
                        break;
                    case Output.Wav:
                        args.AddRange(new[] { "-f", PreferNativeAudio(Format), "-x", "--audio-format", "wav>best/wav",
                            "--postprocessor-args", "ExtractAudio+ffmpeg_o:-ac 2 -c:a pcm_s16le" });
                        break;
                    case Output.Ogg:
                        args.AddRange(new[] { "-f", PreferNativeAudio(Format), "-x", "--audio-format", "vorbis", "--audio-quality", "0" });
                        break;
                    case Output.Opus:
                        args.AddRange(new[] { "-f", PreferNativeAudio(Format), "-x", "--audio-format", "opus",
                            "--audio-quality", OpusTargetKbps.ToString(CultureInfo.InvariantCulture) + "K" });
                        break;
                    case Output.Mp4:
                        var height = Heights[Resolution];
                        var filter = "[ext=mp4]" + (Compatible ? "[vcodec^=avc1]" : "") + (height.Length > 0 ? "[height<=" + height + "]" : "");
                        var aac = Compatible ? "[acodec^=mp4a.40]" : "";
                        args.AddRange(new[] { "-f", "bv" + filter + "+ba[ext=m4a]" + aac + "/b" + filter + aac, "--merge-output-format", "mp4" });
                        break;
                }
                if (Metadata) args.Add("--embed-metadata");
            }
            args.Add("--");
            args.AddRange(Urls);
            return args;
        }

        public int Execute(Toolchain tools, DownloadReport report, CancellationToken token)
        {
            if (Inspect) return Runner.Run(tools.YtDlp, Arguments(tools, null), tools.DenoCache, report.Receive, token);
            using (var destination = new DestinationLock(Folder))
            {
                var staging = Path.Combine(Folder, ".dl-" + Guid.NewGuid().ToString("N").Substring(0, 12));
                try
                {
                    File.SetAttributes(Directory.CreateDirectory(staging).FullName, FileAttributes.Hidden);
                    var exit = Runner.Run(tools.YtDlp, Arguments(tools, staging), tools.DenoCache, report.Receive, token);
                    if (AnalyzeAudio && Format != Output.Mp4) report.PrefixAudioFiles(tools.Ffmpeg, Playlist && NumberPlaylist, token);
                    return exit;
                }
                finally
                {
                    if (Directory.Exists(staging))
                    {
                        try { Directory.Delete(staging, true); }
                        catch (IOException e) { report.Receive("No se pudo limpiar la carpeta temporal: " + e.Message, true); }
                        catch (UnauthorizedAccessException e) { report.Receive("No se pudo limpiar la carpeta temporal: " + e.Message, true); }
                    }
                }
            }
        }
    }

    sealed class DestinationLock : IDisposable
    {
        readonly Mutex mutex;

        public DestinationLock(string path)
        {
            string key;
            using (var hash = SHA256.Create())
                key = Convert.ToBase64String(hash.ComputeHash(Encoding.Unicode.GetBytes(path.TrimEnd('\\').ToUpperInvariant())));
            mutex = new Mutex(false, "DescargaLocal-Salida-" + key.Replace('/', '_'));
            try
            {
                if (!mutex.WaitOne(0)) throw new IOException("Ya hay otra descarga en esta carpeta. Espera o elige otro destino.");
            }
            catch (AbandonedMutexException) { }
            catch { mutex.Dispose(); throw; }
        }

        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    static class Runner
    {
        public static int Run(string executable, IEnumerable<string> arguments, string denoCache,
                              Action<string, bool> output, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(executable, string.Join(" ", arguments.Select(Quote))) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(executable)
            };
            info.EnvironmentVariables["DENO_DIR"] = denoCache;
            using (var job = new ProcessJob())
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += (sender, e) => { if (e.Data != null) output(e.Data, false); };
                process.ErrorDataReceived += (sender, e) => { if (e.Data != null) output(e.Data, true); };
                process.Start();
                try { job.Add(process); }
                catch
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    throw;
                }
                using (token.Register(job.Dispose))
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    return process.ExitCode;
                }
            }
        }

        public static string Quote(string arg)
        {
            return "\"" + Regex.Replace(arg, "(\\\\*)(\"|$)", match =>
                new string('\\', match.Groups[1].Length * 2 + (match.Groups[2].Length == 0 ? 0 : 1)) + match.Groups[2].Value) + "\"";
        }
    }

    // Closing a job ends yt-dlp and its FFmpeg/Deno children together.
    sealed class ProcessJob : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(SafeFileHandle job, int kind, byte[] info, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

        readonly SafeFileHandle handle;

        public ProcessJob()
        {
            handle = CreateJobObject(IntPtr.Zero, null);
            if (handle.IsInvalid) throw new Win32Exception();
            // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION. LimitFlags is at byte 16.
            var limits = new byte[144];
            limits[17] = 0x20; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000
            if (!SetInformationJobObject(handle, 9, limits, (uint)limits.Length))
            {
                var error = new Win32Exception();
                handle.Dispose();
                throw error;
            }
        }

        public void Add(Process process)
        {
            if (!AssignProcessToJobObject(handle, process.Handle) && !process.HasExited)
                throw new Win32Exception();
        }

        public void Dispose() { handle.Dispose(); }
    }
}
