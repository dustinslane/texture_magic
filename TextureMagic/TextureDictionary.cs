using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CodeWalker.GameFiles;

namespace TextureMagic;

public class TextureDictionary
{
    private readonly string _path;
    private YtdFile? _ytd;
    public List<Texture> Textures { get; private set; } = new ();
    public TextureDictionary(string path)
    {
        _path = path;
    }

    public void Rebuild(List<Texture> textures)
    {
        _ytd?.TextureDict.BuildFromTextureList(textures);
    }
    
    public void Load()
    {
        _ytd = new YtdFile();
        var data = File.ReadAllBytes(_path);
        JenkIndex.Ensure(Path.GetFileNameWithoutExtension(_path));
        RpfFile.LoadResourceFile<YtdFile>(_ytd, data, 165U);
        var dictionary = _ytd.TextureDict ?? throw new InvalidDataException("找不到 YTD 纹理字典。");
        Textures = dictionary.Textures?.data_items?.ToList() ?? [];
    }

    public void SaveToDisk(CancellationToken token)
    {
        if (_ytd == null)
        {
            throw new InvalidOperationException("YTD 尚未加载。");
        }
        token.ThrowIfCancellationRequested();
        WriteOutput(_path, _ytd.Save(), overwrite: true, token);
    }

    internal static void WriteOutput(string path, byte[] data, bool overwrite, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(path)!;
        var temporary = Path.Combine(directory, $".texture-magic-{Guid.NewGuid():N}.tmp");
        try
        {
            token.ThrowIfCancellationRequested();
            File.WriteAllBytes(temporary, data);
            var destination = path;
            for (var suffix = 1; ; suffix++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    File.Move(temporary, destination, overwrite);
                    return;
                }
                catch (IOException) when (!overwrite && File.Exists(destination))
                {
                    destination = Path.Combine(directory,
                        $"{Path.GetFileNameWithoutExtension(path)}-{suffix}{Path.GetExtension(path)}");
                }
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
