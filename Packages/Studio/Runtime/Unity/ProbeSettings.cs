using System.IO;

namespace Studio
{
    public static class ProbeSettings
    {
        // Legacy v0 stored only the width. v1 prefixes the schema.
        static int Parse(string path)
        {
            if (!File.Exists(path)) return 0;
            switch (File.ReadAllText(path).Trim())
            {
                case "256": case "1:256": return 256;
                case "512": case "1:512": return 512;
                default: return 0;
            }
        }

        public static int Load(string path)
        {
            int value = Parse(path);
            if (value == 0) value = Parse(path + ".bak");
            return value == 0 ? 256 : value;
        }

        public static int Load(string path, string legacy)
        {
            // Only seed from the old location when there is no local record or backup.
            return Load(File.Exists(path) || File.Exists(path + ".bak") ? path : legacy);
        }

        public static string Encode(int width) => "1:" + width;

        public static void Save(string path, int width)
        {
            if (width != 256 && width != 512) throw new System.ArgumentOutOfRangeException(nameof(width));
            if (File.Exists(path) && Parse(path) == 0) throw new InvalidDataException(path);
            var temp = path + ".new";
            File.WriteAllBytes(temp, System.Text.Encoding.ASCII.GetBytes(Encode(width)));
            if (Parse(temp) != width) throw new InvalidDataException(temp);
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
        }
    }
}
