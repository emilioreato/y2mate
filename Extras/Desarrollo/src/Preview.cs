using System;
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DescargaLocal
{
    sealed class AudioTrack
    {
        public string Extension { get; set; }
        public string Codec { get; set; }
        public double? Bitrate { get; set; }
        public string QualityHint { get; set; }
        public int? SampleRate { get; set; }
        public int? Channels { get; set; }
        public double? Bytes { get; set; }
    }

    sealed class Preview
    {
        public string Title { get; private set; }
        public string Context { get; private set; }
        public Uri Thumbnail { get; private set; }
        public bool FormatsMayBeMissing { get; private set; }
        public bool? AudioAvailable { get; private set; }
        public bool? VideoAvailable { get; private set; }
        public double? Duration { get; private set; }
        IDictionary<string, object>[] formats;
        AudioTrack bestAudioTrack;

        public static Preview Read(string url, bool playlist, Toolchain tools, CancellationToken token, Action<Preview> discovered)
        {
            Preview early = null;
            if (!playlist)
            {
                early = ReadEmbed(url, token);
                if (early != null) discovered(early);
            }
            var engine = tools.YtDlp;
            if (engine == null)
            {
                tools.UpdateEngine(message => { }, token);
                engine = tools.YtDlp;
            }
            if (engine != null)
            {
                var flags = new List<string> {
                    "--ignore-config", "--no-plugin-dirs", "--cache-dir", tools.Cache, "--no-color", "--encoding", "utf-8",
                    "--socket-timeout", "6", "--extractor-retries", "0", "--retries", "0",
                    "--skip-download", "--ignore-no-formats-error", "--dump-single-json",
                    playlist ? "--yes-playlist" : "--no-playlist"
                };
                if (playlist) flags.AddRange(new[] { "--flat-playlist", "--playlist-items", "1" });
                else
                {
                    flags.AddRange(new[] { "-f", Download.BestAudioSelector });
                    var deno = tools.Deno;
                    if (deno != null) flags.AddRange(new[] { "--js-runtimes", "deno:" + deno });
                }
                flags.AddRange(new[] { "--", url });
                string json = null;
                bool limited = false;
                var exit = Runner.Run(engine, flags, tools.DenoCache, (line, error) =>
                {
                    if (!error && line.StartsWith("{", StringComparison.Ordinal) && line.Length <= 2000000) json = line;
                    if (error && (line.IndexOf("challenge solving failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  line.IndexOf("formats have been skipped", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  line.IndexOf("formats may be missing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  line.IndexOf("Only images are available", StringComparison.OrdinalIgnoreCase) >= 0)) limited = true;
                }, token);
                if (exit == 0 && json != null)
                {
                    var parsed = FromJson(json, playlist);
                    if (parsed != null)
                    {
                        if (limited)
                        {
                            parsed.FormatsMayBeMissing = true;
                            if (parsed.AudioAvailable != true) parsed.AudioAvailable = null;
                            if (parsed.VideoAvailable != true) parsed.VideoAvailable = null;
                        }
                        return parsed;
                    }
                }
            }
            if (!playlist) return early;
            // A watch URL with list= must describe the list rather than the individual video.
            var list = Regex.Match(new Uri(url).Query, @"(?:^\?|&)list=([A-Za-z0-9_-]+)(?:&|$)");
            return list.Success ? ReadEmbed("https://www.youtube.com/playlist?list=" + list.Groups[1].Value, token, true) : null;
        }

        static Preview ReadEmbed(string url, CancellationToken token, bool playlist = false)
        {
            var endpoint = "https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(url);
            try { return FromJson(Toolchain.ReadText(endpoint, token, 4500), playlist); }
            catch (WebException) { return null; }
            catch (IOException) { return null; }
        }

        static Preview FromJson(string source, bool playlist)
        {
            IDictionary<string, object> values;
            try
            {
                values = new JavaScriptSerializer { MaxJsonLength = 2000000 }.Deserialize<Dictionary<string, object>>(source);
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            if (values == null) return null;
            object title;
            var name = values.TryGetValue("title", out title) ? Clean(title as string) : "";
            if (name.Length == 0) return null;
            string context = "";
            if (playlist)
            {
                object rawCount;
                int count;
                context = "Lista de reproducción";
                if (values.TryGetValue("playlist_count", out rawCount) && rawCount != null && int.TryParse(rawCount.ToString(), out count) && count > 0)
                    context += count == 1 ? " · 1 elemento" : " · " + count + " elementos";
            }
            else
            {
                object author;
                if (values.TryGetValue("author_name", out author) || values.TryGetValue("uploader", out author))
                    context = Clean(author as string);
            }
            var result = new Preview { Title = name, Context = context };
            if (!playlist)
            {
                var address = Label(values, "thumbnail_url");
                if (address.Length == 0) address = Label(values, "thumbnail");
                Uri thumbnail;
                if (Uri.TryCreate(address, UriKind.Absolute, out thumbnail) && thumbnail.Scheme == "https" &&
                    thumbnail.IsDefaultPort && thumbnail.UserInfo.Length == 0 &&
                    (thumbnail.Host.EndsWith(".ytimg.com", StringComparison.OrdinalIgnoreCase) || thumbnail.Host == "img.youtube.com"))
                    result.Thumbnail = thumbnail;
            }
            object rawFormats;
            var records = values.TryGetValue("formats", out rawFormats) ? rawFormats as IEnumerable : null;
            result.Duration = Number(values, "duration");
            if (!playlist && records != null)
            {
                result.ReadFormats(records.OfType<IDictionary<string, object>>().ToArray());
                var selected = Records(values, "requested_downloads").FirstOrDefault() ?? values;
                if (Codec(selected, "acodec"))
                {
                    result.bestAudioTrack = ReadAudioTrack(selected);
                    result.AudioAvailable = true;
                }
            }
            return result;
        }

        void ReadFormats(IDictionary<string, object>[] records)
        {
            // yt-dlp returns formats in ascending preference order. Keep that order for filtered selections.
            formats = records;
            if (formats.Length == 0) return;
            AudioAvailable = formats.Any(record => Codec(record, "acodec")) ? (bool?)true :
                formats.All(record => Label(record, "acodec") == "none") ? (bool?)false : null;
            var mp4 = formats.Where(record => Label(record, "ext") == "mp4");
            VideoAvailable = mp4.Any(record => Codec(record, "vcodec")) ? (bool?)true :
                mp4.Any(record => Label(record, "vcodec") != "none") ? (bool?)null : false;
        }

        public AudioTrack AudioFor(Output format, int resolution, bool compatible, out double? videoBytes, out double? videoHeight)
        {
            videoBytes = null;
            videoHeight = null;
            if (formats == null || formats.Length == 0) return null;
            var audioOnly = formats.Where(record => Codec(record, "acodec") && Label(record, "vcodec") == "none");
            var muxed = formats.Where(record => Codec(record, "acodec") && Codec(record, "vcodec"));
            if (format == Output.Mp4)
            {
                var height = Download.MaxHeight(resolution);
                Func<IDictionary<string, object>, bool> videoFilter = record =>
                    Label(record, "ext") == "mp4" &&
                    (!compatible || Label(record, "vcodec").StartsWith("avc1", StringComparison.Ordinal)) &&
                    (!height.HasValue || Number(record, "height") <= height.Value);
                var video = formats.LastOrDefault(record => Codec(record, "vcodec") &&
                    Label(record, "acodec") == "none" && videoFilter(record));
                var audio = audioOnly.LastOrDefault(record => Label(record, "ext") == "m4a" &&
                    (!compatible || Label(record, "acodec").StartsWith("mp4a.40", StringComparison.Ordinal)));
                if (video != null && audio != null)
                {
                    videoHeight = Number(video, "height");
                    videoBytes = EstimateBytes(video) + EstimateBytes(audio);
                    return ReadAudioTrack(audio);
                }
                var combined = muxed.LastOrDefault(record => videoFilter(record) &&
                    (!compatible || Label(record, "acodec").StartsWith("mp4a.40", StringComparison.Ordinal)));
                if (combined == null) return null;
                videoHeight = Number(combined, "height");
                videoBytes = EstimateBytes(combined);
                return ReadAudioTrack(combined);
            }
            if (format == Output.M4a)
            {
                var native = audioOnly.LastOrDefault(record => Label(record, "ext") == "m4a" &&
                                 Label(record, "acodec").StartsWith("mp4a.40", StringComparison.Ordinal)) ??
                             audioOnly.LastOrDefault(record => Label(record, "ext") == "m4a" && Label(record, "acodec") == "aac");
                if (native != null) return ReadAudioTrack(native);
            }
            var filter = Download.NativeAudioFilter(format);
            if (filter != null)
            {
                var condition = filter.Substring(1, filter.Length - 2).Split('=');
                var native = audioOnly.LastOrDefault(record => Label(record, condition[0]) == condition[1]);
                if (native != null) return ReadAudioTrack(native);
            }
            return bestAudioTrack;
        }

        double? EstimateBytes(IDictionary<string, object> record)
        {
            double? rate = Number(record, "tbr");
            if (!rate.HasValue)
            {
                var audio = Label(record, "acodec") == "none" ? 0 : Number(record, "abr");
                var video = Label(record, "vcodec") == "none" ? 0 : Number(record, "vbr");
                rate = audio + video;
            }
            return Number(record, "filesize", double.MaxValue) ?? Number(record, "filesize_approx", double.MaxValue) ??
                Duration * rate * 125;
        }

        static IEnumerable<IDictionary<string, object>> Records(IDictionary<string, object> record, string key)
        {
            object values;
            var list = record.TryGetValue(key, out values) ? values as IEnumerable : null;
            return list == null ? Enumerable.Empty<IDictionary<string, object>>() : list.OfType<IDictionary<string, object>>();
        }

        static AudioTrack ReadAudioTrack(IDictionary<string, object> record)
        {
            var sampleRate = Number(record, "asr");
            var channels = Number(record, "audio_channels");
            return new AudioTrack
            {
                Extension = Label(record, "ext"),
                Codec = Label(record, "acodec"),
                Bitrate = AudioRate(record),
                Bytes = Label(record, "vcodec") == "none"
                    ? Number(record, "filesize", double.MaxValue) ?? Number(record, "filesize_approx", double.MaxValue)
                    : null,
                QualityHint = QualityHint(record),
                SampleRate = sampleRate.HasValue ? (int?)Math.Round(sampleRate.Value) : null,
                Channels = channels.HasValue ? (int?)Math.Round(channels.Value) : null
            };
        }

        static string QualityHint(IDictionary<string, object> record)
        {
            foreach (var note in Label(record, "format_note").Split(','))
            {
                var normalized = note.Trim().ToLowerInvariant();
                if (normalized == "low" || normalized == "medium" || normalized == "high") return normalized;
            }
            return null;
        }

        static double? AudioRate(IDictionary<string, object> record)
        {
            return Number(record, "abr") ?? (Label(record, "vcodec") == "none" ? Number(record, "tbr") : null);
        }

        static bool Codec(IDictionary<string, object> record, string key)
        {
            var codec = Label(record, key);
            return codec.Length > 0 && codec != "none" && codec != "unknown";
        }

        static string Label(IDictionary<string, object> record, string key)
        {
            object value;
            return record.TryGetValue(key, out value) ? Clean(value as string) : "";
        }

        static double? Number(IDictionary<string, object> record, string key, double limit = 1000000)
        {
            object value;
            double number;
            return record.TryGetValue(key, out value) && value != null &&
                double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
                number > 0 && number < limit ? (double?)number : null;
        }

        static string Clean(string value)
        {
            var line = Regex.Replace(value ?? "", @"\s+", " ").Trim();
            return line.Length <= 300 ? line : line.Substring(0, 299) + "…";
        }
    }
}
