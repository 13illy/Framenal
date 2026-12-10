#:property PublishAot=false
// Packs a published Linux build into framenal-linux-<arch>.tar.gz (one folder, framenal/, with the right
// Unix permissions even though it's made on Windows) and writes its .sha256 next to it.
// Run by build-linux.ps1:  dotnet run linux/tools/pack.cs -- <publish dir> <out.tar.gz> <extra files...>
using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: pack <publish dir> <out.tar.gz> [extra files...]");
    return 2;
}
string publishDir = args[0], output = args[1];
var extras = args.Skip(2).ToArray();
var now = DateTimeOffset.UtcNow;
const UnixFileMode Exec = (UnixFileMode)0b111_101_101;  // 755
const UnixFileMode Plain = (UnixFileMode)0b110_100_100; // 644

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
using (var file = File.Create(output))
using (var gz = new GZipStream(file, CompressionLevel.SmallestSize))
using (var tar = new TarWriter(gz, TarEntryFormat.Ustar))
{
    tar.WriteEntry(new UstarTarEntry(TarEntryType.Directory, "framenal/") { Mode = Exec, ModificationTime = now });

    void Add(string path, string name, bool exec)
    {
        var e = new UstarTarEntry(TarEntryType.RegularFile, "framenal/" + name)
        {
            Mode = exec ? Exec : Plain,
            ModificationTime = now,
        };
        using var data = File.OpenRead(path);
        e.DataStream = data;
        tar.WriteEntry(e);
        Console.WriteLine("  " + (exec ? "755 " : "644 ") + "framenal/" + name);
    }

    foreach (var f in Directory.GetFiles(publishDir).OrderBy(f => f, StringComparer.Ordinal))
    {
        var name = Path.GetFileName(f);
        if (name.EndsWith(".pdb") || name.EndsWith(".dbg")) continue;
        Add(f, name, name == "framenal" || name.EndsWith(".so"));
    }
    foreach (var f in extras) Add(f, Path.GetFileName(f), Path.GetFileName(f).EndsWith(".sh"));
}

string hash;
using (var s = File.OpenRead(output)) hash = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
File.WriteAllText(output + ".sha256", hash + "  " + Path.GetFileName(output) + "\n");
Console.WriteLine(Path.GetFileName(output) + "  " + (new FileInfo(output).Length / 1024 / 1024) + " MB  sha256 " + hash);
return 0;
