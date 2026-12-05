using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DescargaLocal
{
    public sealed class Settings
    {
        public string Folder { get; set; }
        public int Resolution { get; set; }
        public int Mp3BitrateKbps { get; set; }
        public bool Compatible { get; set; }
        public bool KeyFinder { get; set; }
        public bool Metadata { get; set; }
        public bool Automatic { get; set; }
        public bool NumberPlaylist { get; set; }
        public bool PlaylistFolder { get; set; }
        public bool PlaylistFolderExplicit { get; set; }

        public Settings() { Automatic = true; NumberPlaylist = true; }
    }

    sealed class SettingsStore
    {
        readonly string directory, primary, backup;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 };
        string saved;

        public SettingsStore(string directory)
        {
            this.directory = directory;
            primary = Path.Combine(directory, "ajustes.json");
            backup = Path.Combine(directory, "ajustes.copia.json");
        }

        public Settings Load(out string notice)
        {
            notice = null;
            bool primaryInvalid, backupInvalid;
            var settings = Read(primary, out primaryInvalid);
            if (settings != null)
            {
                saved = json.Serialize(settings);
                return settings;
            }

            settings = Read(backup, out backupInvalid);
            if (settings != null)
            {
                notice = "Se recuperaron tus ajustes de la copia local.";
                try { Write(primary, json.Serialize(settings)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return settings;
            }
            if (primaryInvalid || backupInvalid) notice = "Se cargaron los ajustes iniciales.";
            return new Settings();
        }

        Settings Read(string path, out bool invalid)
        {
            invalid = false;
            try
            {
                using (var stream = File.OpenRead(path))
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    if (stream.Length > 65536) throw new InvalidDataException();
                    var value = reader.ReadToEnd().Trim();
                    if (!value.StartsWith("{", StringComparison.Ordinal)) throw new InvalidDataException();
                    return json.Deserialize<Settings>(value);
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                      error is InvalidOperationException || error is InvalidDataException || error is OverflowException ||
                      error is FormatException)) throw;
                invalid = true;
            }
            return null;
        }

        public void Save(Settings settings)
        {
            var content = json.Serialize(settings);
            if (content == saved) return;
            Directory.CreateDirectory(directory);
            Write(backup, content);
            Write(primary, content);
            saved = content;
        }

        static void Write(string path, string content)
        {
            var incoming = path + ".nuevo";
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(content);
                using (var stream = new FileStream(incoming, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                Toolchain.Replace(incoming, path);
            }
            finally
            {
                try { File.Delete(incoming); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
