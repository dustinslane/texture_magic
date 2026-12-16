using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CodeWalker.GameFiles;
using CodeWalker.Utils;
using ImageMagick;

namespace TextureMagic;

internal sealed record BatchOptions(
    int Workers, bool ExportDds, bool Trim, bool Scale, bool FillBackground,
    uint Width, uint Height, uint Border, CompressionMethod Compression,
    byte Red, byte Green, byte Blue);

internal sealed class TextureBatch(string[] files, BatchOptions options)
{
    private readonly ConcurrentQueue<string> _errors = new();
    private int _completedFiles;
    private int _completedTextures;
    private int _activeWorkers;

    public int CompletedFiles => Volatile.Read(ref _completedFiles);
    public int CompletedTextures => Volatile.Read(ref _completedTextures);
    public int ActiveWorkers => Volatile.Read(ref _activeWorkers);
    public int WorkerLimit => options.Workers;
    public int TotalFiles => files.Length;
    public IReadOnlyCollection<string> Errors => _errors;

    public Task RunAsync(CancellationToken cancellationToken) => Task.Run(async () =>
    {
        // The batch already parallelizes independent images.
        ResourceLimits.Thread = 1;
        await Parallel.ForEachAsync(GetWork(cancellationToken), new ParallelOptions
        {
            MaxDegreeOfParallelism = options.Workers,
            CancellationToken = cancellationToken
        }, (work, token) =>
        {
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _activeWorkers);
            try
            {
                work(token);
            }
            finally
            {
                Interlocked.Decrement(ref _activeWorkers);
            }
            return ValueTask.CompletedTask;
        });
    }, cancellationToken);

    private IEnumerable<Action<CancellationToken>> GetWork(CancellationToken token)
    {
        for (var index = 0; index < files.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var path = files[index];
            var outputName = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!Path.GetExtension(path).Equals(".ytd", StringComparison.OrdinalIgnoreCase))
            {
                yield return ct => ProcessImageFile(path, outputName, ct);
                continue;
            }

            YtdWork ytd;
            try
            {
                var dictionary = new TextureDictionary(path);
                dictionary.Load();
                ytd = new YtdWork(dictionary, path, outputName);
            }
            catch (Exception error)
            {
                ReportFailure(path, error);
                continue;
            }

            if (ytd.Results.Length == 0)
            {
                Interlocked.Increment(ref _completedFiles);
                continue;
            }

            for (var indexInYtd = 0; indexInYtd < ytd.Results.Length; indexInYtd++)
            {
                var textureIndex = indexInYtd;
                yield return ct => ProcessYtdTexture(ytd, textureIndex, ct);
            }
        }
    }

    private void ProcessImageFile(string path, string outputName, CancellationToken token)
    {
        try
        {
            var format = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".png" => MagickFormat.Png,
                ".dds" => MagickFormat.Dds,
                _ => throw new InvalidDataException("不支持的文件类型。请选择 PNG、DDS 或 YTD 文件。")
            };
            using var image = new MagickImage(path, format);
            SaveDds(path, outputName, EncodeDds(image, token), token);

            Interlocked.Increment(ref _completedTextures);
            Interlocked.Increment(ref _completedFiles);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ReportFailure(path, error);
        }
    }

    private void ProcessYtdTexture(YtdWork ytd, int index, CancellationToken token)
    {
        if (Volatile.Read(ref ytd.Failed) != 0)
            return;

        var original = ytd.Dictionary.Textures[index];
        try
        {
            using (var image = new MagickImage(DDSIO.GetDDSFile(original)))
            {
                var dds = EncodeDds(image, token);
                var texture = DDSIO.GetTexture(dds);
                texture.Name = original.Name;
                texture.NameHash = original.NameHash;
                texture.UsageData = original.UsageData;
                texture.ExtraFlags = original.ExtraFlags;
                if (options.ExportDds)
                    SaveDds(ytd.Path, $"{ytd.OutputName}_{index:D4}", dds, token);

                ytd.Results[index] = texture;
            }
            Interlocked.Increment(ref _completedTextures);

            // Publish the YTD once all result slots have been written.
            if (Interlocked.Decrement(ref ytd.Remaining) == 0)
            {
                token.ThrowIfCancellationRequested();
                ytd.Dictionary.Rebuild([.. ytd.Results]);
                ytd.Dictionary.SaveToDisk(token);
                Interlocked.Increment(ref _completedFiles);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Interlocked.Exchange(ref ytd.Failed, 1) == 0)
                ReportFailure($"{ytd.Path}（{original.Name}）", error);
        }
    }

    private byte[] EncodeDds(MagickImage image, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var background = new MagickColor(options.Red, options.Green, options.Blue);
        if (options.Trim)
        {
            var geometry = image.Height > image.Width
                ? new MagickGeometry { Height = options.Height }
                : new MagickGeometry { Width = options.Width };

            image.Trim();
            if (options.Border > 0)
            {
                image.BorderColor = background;
                image.Border(options.Border, options.Border);
            }
            image.Scale(geometry);
        }

        if (options.Scale)
        {
            if (image.Height > options.Height)
                image.Scale(new MagickGeometry { Height = options.Height });
            if (image.Width > options.Width)
                image.Scale(new MagickGeometry { Width = options.Width });
        }

        if (options.FillBackground)
            image.BackgroundColor = background;

        if (options.Scale || options.Trim)
            image.Extent(options.Width, options.Height, Gravity.Center,
                options.FillBackground ? background : MagickColors.Transparent);

        token.ThrowIfCancellationRequested();
        image.Settings.Compression = options.Compression;
        return image.ToByteArray(MagickFormat.Dds);
    }

    private static void SaveDds(string sourcePath, string outputName, byte[] data, CancellationToken token)
    {
        var output = Path.Combine(Path.GetDirectoryName(sourcePath)!, outputName + ".dds");
        TextureDictionary.WriteOutput(output, data, overwrite: false, token);
    }

    private void ReportFailure(string path, Exception error)
    {
        var detail = error.ToString().Contains("invalid slice pitch", StringComparison.OrdinalIgnoreCase)
            ? "纹理数据的切片间距无效（invalid slice pitch），已跳过，源文件保持不变。"
            : $"{error.Message}（源文件保持不变）";
        _errors.Enqueue($"{path}：{detail}");
    }

    private sealed class YtdWork(TextureDictionary dictionary, string path, string outputName)
    {
        public readonly TextureDictionary Dictionary = dictionary;
        public readonly string Path = path;
        public readonly string OutputName = outputName;
        public readonly Texture[] Results = new Texture[dictionary.Textures.Count];
        public int Remaining = dictionary.Textures.Count;
        public int Failed;
    }
}
