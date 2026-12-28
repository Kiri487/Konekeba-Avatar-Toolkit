using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Studio
{
    public static class Inventory
    {
        static bool Forbidden(string path) => Regex.IsMatch(path,
            @"STUDIO_SENTINEL|StreamingAssets|MCPForUnity|VRCSDK|UnityEditor|TestRunner|nunit|\.Tests\.dll|\.bak$|\.vrm$|\.fbx$",
            RegexOptions.IgnoreCase);

        public static int Check(string folder)
        {
            if (!Forbidden("Resources/STUDIO_SENTINEL.txt")) throw new InvalidDataException();
            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(folder, p).Replace('\\','/')).OrderBy(p => p).ToArray();
            foreach (var file in files)
                if (Forbidden(file)) throw new InvalidDataException(file);
            foreach (var required in new[] { "Studio.exe", "UnityPlayer.dll", "Studio_Data/level0",
                "Studio_Data/Managed/Studio.Core.dll", "Studio_Data/Managed/Studio.Runtime.dll" })
                if (!files.Contains(required)) throw new FileNotFoundException(required);
            File.WriteAllLines(folder + ".inventory.txt", files);
            return files.Length;
        }
    }
}
