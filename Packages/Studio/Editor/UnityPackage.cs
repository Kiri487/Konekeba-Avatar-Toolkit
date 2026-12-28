using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;

namespace Studio.Validation
{
    // Packs files as they are on disk. Unity's own export first saves every changed asset of the project.
    internal static class UnityPackage
    {
        public static void Write(string file, IEnumerable<string> assets)
        {
            using var target = File.Create(file);
            using var zip = new GZipStream(target, CompressionLevel.Fastest);
            foreach (var path in assets)
            {
                var guid = AssetDatabase.AssetPathToGUID(path);
                if (guid == "" || !File.Exists(path + ".meta")) continue;
                if (File.Exists(path)) Entry(zip, guid + "/asset", File.ReadAllBytes(path));
                Entry(zip, guid + "/asset.meta", File.ReadAllBytes(path + ".meta"));
                Entry(zip, guid + "/pathname", new UTF8Encoding(false).GetBytes(path));
            }
            zip.Write(new byte[1024], 0, 1024);
        }

        // One file in the tar format. All names here are short.
        static void Entry(Stream stream, string name, byte[] data)
        {
            var header = new byte[512];
            void Put(int at, string text) => Encoding.ASCII.GetBytes(text, 0, text.Length, header, at);
            Put(0, name);
            Put(100, "0000644\0");
            Put(108, "0000000\0");
            Put(116, "0000000\0");
            Put(124, Convert.ToString(data.Length, 8).PadLeft(11, '0') + "\0");
            // Unity keeps this time. Without a new one it would not notice that an import changed a file.
            Put(136, Convert.ToString(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 8).PadLeft(11, '0') + "\0");
            Put(148, "        ");
            Put(156, "0");
            Put(257, "ustar\0" + "00");
            int sum = 0;
            foreach (byte b in header) sum += b;
            Put(148, Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ");
            stream.Write(header, 0, 512);
            stream.Write(data, 0, data.Length);
            int rest = data.Length % 512;
            if (rest > 0) stream.Write(new byte[512 - rest], 0, 512 - rest);
        }
    }
}
