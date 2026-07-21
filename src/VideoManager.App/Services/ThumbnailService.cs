using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using VideoManager.Core.Constants;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data;

namespace VideoManager.App.Services;

/// <summary>
/// 缩略图缓存服务：基于视频路径 SHA1 命名，使用 Windows 原生 Thumbnail API 生成 JPEG。
/// </summary>
public sealed class ThumbnailService : IThumbnailService
{
    private readonly ILogger<ThumbnailService> _logger;

    public ThumbnailService(ILogger<ThumbnailService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<string?> GetOrCreateThumbnailAsync(string videoPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return null;
        }

        string cachePath = GetCachePath(videoPath);
        if (File.Exists(cachePath))
        {
            return cachePath;
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(ct);
            return await GetOrCreateThumbnailCoreAsync(file, cachePath, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "生成缩略图失败：{Path}", videoPath);
            return null;
        }
    }

    /// <summary>
    /// 核心缩略图生成逻辑：调 Windows Thumbnail API，直接保存流到文件。
    /// </summary>
    private async Task<string?> GetOrCreateThumbnailCoreAsync(
        StorageFile file, string cachePath, CancellationToken ct)
    {
        try
        {
            using var thumbnail = await file.GetThumbnailAsync(
                ThumbnailMode.VideosView,
                (uint)AppConstants.ThumbnailSize,
                ThumbnailOptions.ResizeThumbnail).AsTask(ct);

            if (thumbnail is null || thumbnail.Size == 0)
            {
                _logger.LogDebug("无法获取缩略图（空流）：{Path}", file.Path);
                return null;
            }

            // 直接保存原始缩略图流，不进行解码/重编码，避免 WinUI 编解码兼容性问题
            string? dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var fileStream = new FileStream(cachePath, FileMode.Create, FileAccess.Write);
            using var thumbStream = thumbnail.AsStreamForRead();
            await thumbStream.CopyToAsync(fileStream, 81920, ct);

            _logger.LogDebug("缩略图已生成：{CachePath}", cachePath);
            return cachePath;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "缩略图核心生成失败：{Path}", file.Path);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<string?> RebuildAsync(string videoPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return null;
        }

        // 先删除旧缓存
        string cachePath = GetCachePath(videoPath);
        try
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "删除旧缩略图失败：{Path}", cachePath);
        }

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(ct);
            return await GetOrCreateThumbnailCoreAsync(file, cachePath, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "重建缩略图失败：{Path}", videoPath);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<RebuildThumbnailResult> RebuildAllAsync(
        IEnumerable<string> videoPaths,
        IProgress<RebuildThumbnailProgress>? progress = null,
        CancellationToken ct = default)
    {
        var paths = videoPaths.ToList();
        int total = paths.Count;
        int succeeded = 0;
        int failed = 0;
        var failures = new List<string>();

        for (int i = 0; i < paths.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var result = await RebuildAsync(paths[i], ct);
                if (result is not null)
                {
                    succeeded++;
                }
                else
                {
                    failed++;
                    failures.Add(paths[i]);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                failures.Add(paths[i]);
                _logger.LogWarning(ex, "批量重建缩略图失败：{Path}", paths[i]);
            }

            progress?.Report(new RebuildThumbnailProgress
            {
                Total = total,
                Completed = i + 1,
                Succeeded = succeeded,
                Failed = failed,
                CurrentPath = paths[i]
            });

            // 每处理 5 个文件暂停 100ms，避免 IO 过载
            if (i > 0 && i % 5 == 0)
            {
                await Task.Delay(100, ct);
            }
        }

        _logger.LogInformation(
            "批量重建缩略图完成：成功 {Succeeded}，失败 {Failed}，总计 {Total}",
            succeeded, failed, total);

        return new RebuildThumbnailResult
        {
            Total = total,
            Succeeded = succeeded,
            Failed = failed,
            FailedPaths = failures
        };
    }

    /// <inheritdoc />
    public Task InvalidateAsync(string videoPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return Task.CompletedTask;
        }

        try
        {
            string cachePath = GetCachePath(videoPath);
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "删除缩略图缓存失败：{Path}", videoPath);
        }

        // 同时清理自定义缩略图（JPEG + GIF）及 GIF 伴生静态 JPEG
        DeleteCustomThumbnailFiles(videoPath);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearAllAsync(CancellationToken ct = default)
    {
        try
        {
            string dir = DatabasePathProvider.GetThumbnailsDirectory();
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "删除文件失败：{File}", file);
                    }
                }
            }
            Directory.CreateDirectory(dir);

            // 同时清空自定义缩略图目录
            string customDir = DatabasePathProvider.GetCustomThumbnailsDirectory();
            if (Directory.Exists(customDir))
            {
                foreach (var file in Directory.EnumerateFiles(customDir))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "删除自定义缩略图失败：{File}", file);
                    }
                }
            }
            Directory.CreateDirectory(customDir);

            _logger.LogInformation("已清空全部缩略图缓存");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "清空缩略图缓存目录失败");
        }

        return Task.CompletedTask;
    }

    /// <summary>计算视频路径对应的缩略图缓存路径。</summary>
    private static string GetCachePath(string videoPath)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(videoPath));
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash)
        {
            sb.Append(b.ToString("x2"));
        }
        return Path.Combine(DatabasePathProvider.GetThumbnailsDirectory(), $"{sb}.jpg");
    }

    // ============================================================
    //  自定义缩略图相关实现（截帧 / GIF / 导入 / 重置）
    // ============================================================

    /// <inheritdoc />
    public async Task<string?> CaptureFrameAsync(string videoPath, double positionSeconds, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || positionSeconds < 0)
        {
            return null;
        }

        var outPath = GetCustomCachePath(videoPath, "jpg");
        try
        {
            var bitmap = await CaptureVideoFrameCoreAsync(videoPath, positionSeconds, ct).ConfigureAwait(false);
            if (bitmap is null)
            {
                _logger.LogDebug("截取帧返回空：{Path} @ {Pos}s", videoPath, positionSeconds);
                return null;
            }

            return await SaveSoftwareBitmapAsJpegAsync(bitmap, outPath,
                AppConstants.CustomThumbnailWidth, AppConstants.CustomThumbnailHeight, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "截取帧失败：{Path} @ {Pos}s", videoPath, positionSeconds);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<string?> ImportCustomThumbnailAsync(string videoPath, string sourceImagePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || string.IsNullOrWhiteSpace(sourceImagePath)
            || !File.Exists(sourceImagePath))
        {
            return null;
        }

        var outPath = GetCustomCachePath(videoPath, "jpg");
        DeleteCustomThumbnailFiles(videoPath);

        try
        {
            // 解码源图片
            using var readStream = new FileStream(sourceImagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var inStream = readStream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(inStream).AsTask(ct).ConfigureAwait(false);

            // 直接转码为目标尺寸 JPEG
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using var outFileStream = new FileStream(outPath, FileMode.Create, FileAccess.Write);
            using var outStream = outFileStream.AsRandomAccessStream();
            var outEnc = await BitmapEncoder.CreateForTranscodingAsync(outStream, decoder).AsTask(ct).ConfigureAwait(false);
            outEnc.BitmapTransform.ScaledWidth = (uint)AppConstants.CustomThumbnailWidth;
            outEnc.BitmapTransform.ScaledHeight = (uint)AppConstants.CustomThumbnailHeight;
            outEnc.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
            await outEnc.FlushAsync().AsTask(ct).ConfigureAwait(false);

            _logger.LogInformation("导入自定义缩略图：{Source} -> {Out}", sourceImagePath, outPath);
            return outPath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "导入自定义缩略图失败：{Source}", sourceImagePath);
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { /* ignore */ }
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<string?> ImportGifThumbnailAsync(string videoPath, string sourceGifPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || string.IsNullOrWhiteSpace(sourceGifPath)
            || !File.Exists(sourceGifPath))
        {
            return null;
        }

        // 硬限制：源 GIF 超过上限直接拒绝，避免 GDI+ 解码阶段 OOM
        var sourceSize = new FileInfo(sourceGifPath).Length;
        if (sourceSize > AppConstants.GifSourceMaxSize)
        {
            _logger.LogWarning("源 GIF 文件过大被拒绝导入：{Source}（{Size} MB > {Limit} MB）",
                sourceGifPath, sourceSize / 1024 / 1024, AppConstants.GifSourceMaxSize / 1024 / 1024);
            return null;
        }

        var outPath = GetCustomCachePath(videoPath, "gif");
        DeleteCustomThumbnailFiles(videoPath);

        try
        {
            var dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // 校验文件确实是 GIF 格式
            using var readStream = new FileStream(sourceGifPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var inStream = readStream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.GifDecoderId, inStream).AsTask(ct).ConfigureAwait(false);

            if (decoder.PixelWidth <= 0 || decoder.PixelHeight <= 0)
            {
                _logger.LogWarning("GIF 文件无效或损坏：{Source}", sourceGifPath);
                return null;
            }

            var fileSize = sourceSize;
            var frameCount = (int)decoder.FrameCount;
            var needsCompression = decoder.PixelWidth > AppConstants.GifMaxWidth
                || decoder.PixelHeight > AppConstants.GifMaxHeight
                || frameCount > AppConstants.GifMaxFrames
                || fileSize > AppConstants.GifMaxFileSize;

            if (!needsCompression)
            {
                // 未超限：原样复制，保留全部帧与元数据
                await using (var outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                {
                    inStream.Seek(0);
                    await inStream.AsStream().CopyToAsync(outFs, 81920, ct).ConfigureAwait(false);
                }

                // 同时提取第一帧保存为静态 JPEG，供列表视图使用（避免多 GIF 动画内存爆炸）
                await SaveFirstFrameAsJpegAsync(sourceGifPath, videoPath, ct).ConfigureAwait(false);

                _logger.LogInformation("导入 GIF 缩略图（原样保留）：{Source} -> {Out}（{W}×{H}, {Frames} 帧, {Size} KB）",
                    sourceGifPath, outPath, decoder.PixelWidth, decoder.PixelHeight, frameCount, fileSize / 1024);
                return outPath;
            }

            // 超限：使用 GDI+ 重编码压缩
            // Windows.BitmapEncoder.GifEncoderId 不支持动画 GIF，必须用 System.Drawing.Common (GDI+)
            ct.ThrowIfCancellationRequested();
            var compressedBytes = await Task.Run(() => CompressGifWithGdiPlus(sourceGifPath), ct).ConfigureAwait(false);

            if (compressedBytes is null || compressedBytes.Length == 0)
            {
                // 关键修复：不再 fallback 到原样复制——
                // 原 GIF 文件过大同样会在 UI 加载时引发 OOM 闪退。直接返回失败让用户知晓。
                _logger.LogWarning("GDI+ 压缩 GIF 失败（源 {Size} KB），已拒绝导入避免 UI 加载时内存爆炸：{Source}",
                    fileSize / 1024, sourceGifPath);
                return null;
            }

            await File.WriteAllBytesAsync(outPath, compressedBytes, ct).ConfigureAwait(false);

            // 同时提取第一帧保存为静态 JPEG
            await SaveFirstFrameAsJpegAsync(sourceGifPath, videoPath, ct).ConfigureAwait(false);

            _logger.LogInformation("导入 GIF 缩略图（GDI+ 压缩）：{Source} -> {Out}（原 {OW}×{OH}, {OFrames} 帧, {OSize} KB → 新 {NSize} KB）",
                sourceGifPath, outPath, decoder.PixelWidth, decoder.PixelHeight, frameCount, fileSize / 1024, compressedBytes.Length / 1024);
            return outPath;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "导入 GIF 缩略图失败：{Source}", sourceGifPath);
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { /* ignore */ }
            return null;
        }
    }

    /// <summary>
    /// 使用 GDI+ (System.Drawing.Common) 将动画 GIF 压缩重编码：
    /// - 缩放至 <see cref="AppConstants.GifEncodeTargetWidth"/> 宽（保持比例）
    /// - 帧数超过 <see cref="AppConstants.GifMaxFrames"/> 时截断后续帧
    /// - 重新写入动画 GIF 文件，保留时间维度
    /// 注意：GDI+ 多帧编码必须保持第一帧实例直到所有 SaveAdd 完成，最后才能 Dispose。
    /// </summary>
    /// <returns>压缩后的 GIF 字节数组；失败返回 null。</returns>
    private byte[]? CompressGifWithGdiPlus(string sourceGifPath)
    {
        try
        {
            using var original = System.Drawing.Image.FromFile(sourceGifPath);
            var dimension = new System.Drawing.Imaging.FrameDimension(
                System.Drawing.Imaging.FrameDimension.Time.Guid);
            int frameCount = original.GetFrameCount(dimension);
            if (frameCount <= 0) return null;

            int srcWidth = original.Width;
            int srcHeight = original.Height;
            int newWidth = AppConstants.GifEncodeTargetWidth;
            int newHeight = (int)Math.Round((double)srcHeight * newWidth / srcWidth);
            if (newHeight < 1) newHeight = 1;

            // 限制保留的帧数（截断超长动画）
            int keepFrames = Math.Min(frameCount, AppConstants.GifMaxFrames);

            // 获取 GIF 编码器
            var gifEncoder = System.Drawing.Imaging.ImageCodecInfo
                .GetImageEncoders()
                .FirstOrDefault(e => e.FormatID == System.Drawing.Imaging.ImageFormat.Gif.Guid);
            if (gifEncoder is null) return null;

            using var ms = new MemoryStream();
            // 第一帧实例必须存活到所有 SaveAdd 完成，因此不能用 try-finally 提前 Dispose
            using var first = new System.Drawing.Bitmap(newWidth, newHeight);

            // 第一帧：MultiFrame 标记
            using (var g = System.Drawing.Graphics.FromImage(first))
            {
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(original, 0, 0, newWidth, newHeight);
            }
            using (var encParams = new System.Drawing.Imaging.EncoderParameters(1))
            {
                encParams.Param[0] = new System.Drawing.Imaging.EncoderParameter(
                    System.Drawing.Imaging.Encoder.SaveFlag, (long)System.Drawing.Imaging.EncoderValue.MultiFrame);
                first.Save(ms, gifEncoder, encParams);
            }

            // 后续帧：FrameDimensionTime 标记
            for (int i = 1; i < keepFrames; i++)
            {
                original.SelectActiveFrame(dimension, i);

                using var frame = new System.Drawing.Bitmap(newWidth, newHeight);
                using (var g = System.Drawing.Graphics.FromImage(frame))
                {
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(original, 0, 0, newWidth, newHeight);
                }
                using var encParams2 = new System.Drawing.Imaging.EncoderParameters(1);
                encParams2.Param[0] = new System.Drawing.Imaging.EncoderParameter(
                    System.Drawing.Imaging.Encoder.SaveFlag, (long)System.Drawing.Imaging.EncoderValue.FrameDimensionTime);
                first.SaveAdd(frame, encParams2);
            }

            // 收尾：Flush
            using (var encParams3 = new System.Drawing.Imaging.EncoderParameters(1))
            {
                encParams3.Param[0] = new System.Drawing.Imaging.EncoderParameter(
                    System.Drawing.Imaging.Encoder.SaveFlag, (long)System.Drawing.Imaging.EncoderValue.Flush);
                first.SaveAdd(encParams3);
            }

            // GDI+ 重编码会丢失 NETSCAPE 2.0 Application Extension（循环次数元数据），
            // 导致动画只播放一次。手动注入该扩展块以恢复无限循环。
            return InjectNetscapeLooping(ms.ToArray());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "GDI+ 压缩 GIF 失败：{Source}", sourceGifPath);
            return null;
        }
    }

    /// <summary>
    /// 向 GIF 字节流中插入 NETSCAPE 2.0 Application Extension 块，
    /// 使动画无限循环播放。插入位置：Global Color Table 之后、第一个图像描述符之前。
    /// 若已存在该扩展块则不重复插入。
    /// </summary>
    /// <param name="gifBytes">GDI+ 编码后的 GIF 字节流。</param>
    /// <returns>带循环扩展的 GIF 字节流；解析失败时原样返回。</returns>
    private static byte[] InjectNetscapeLooping(byte[] gifBytes)
    {
        try
        {
            if (gifBytes.Length < 13) return gifBytes;
            if (gifBytes[0] != (byte)'G' || gifBytes[1] != (byte)'I' || gifBytes[2] != (byte)'F')
            {
                return gifBytes;
            }

            // 已存在 NETSCAPE 扩展块则不重复插入
            // 简单扫描：搜索子串 "NETSCAPE2.0"
            var needle = System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0");
            for (int i = 0; i <= gifBytes.Length - needle.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (gifBytes[i + j] != needle[j]) { match = false; break; }
                }
                if (match) return gifBytes;
            }

            // 解析 Logical Screen Descriptor
            byte packed = gifBytes[10];
            bool hasGct = (packed & 0x80) != 0;
            int gctN = packed & 0x07;
            int gctBytes = hasGct ? 3 * (1 << (gctN + 1)) : 0;
            int insertPos = 13 + gctBytes;

            if (insertPos > gifBytes.Length) return gifBytes;

            // NETSCAPE 2.0 Application Extension（19 字节）
            byte[] extBlock =
            {
                0x21, 0xFF,       // Extension Introducer + Application Extension Label
                0x0B,             // Block size (11)
                (byte)'N', (byte)'E', (byte)'T', (byte)'S', (byte)'C', (byte)'A', (byte)'P', (byte)'E', // "NETSCAPE"
                (byte)'2', (byte)'.', (byte)'0', // "2.0"
                0x03,             // Sub-block size (3)
                0x01,             // Loop sub-block ID
                0x00, 0x00,       // Loop count (0 = infinite, little-endian)
                0x00              // Block terminator
            };

            var result = new byte[gifBytes.Length + extBlock.Length];
            System.Buffer.BlockCopy(gifBytes, 0, result, 0, insertPos);
            System.Buffer.BlockCopy(extBlock, 0, result, insertPos, extBlock.Length);
            System.Buffer.BlockCopy(gifBytes, insertPos, result, insertPos + extBlock.Length, gifBytes.Length - insertPos);
            return result;
        }
        catch
        {
            // 解析失败时原样返回，至少保证可显示
            return gifBytes;
        }
    }

    /// <inheritdoc />
    public async Task<string?> ResetCustomThumbnailAsync(string videoPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return null;
        }

        // 删除所有自定义缩略图变体
        DeleteCustomThumbnailFiles(videoPath);

        // 重新生成默认缩略图（系统原生）
        return await RebuildAsync(videoPath, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public string? GetCustomThumbnailPath(string videoPath)
    {
        if (string.IsNullOrWhiteSpace(videoPath))
        {
            return null;
        }

        // 优先返回 GIF（动画缩略图），其次 JPEG（静态缩略图）
        var gifPath = GetCustomCachePath(videoPath, "gif");
        if (File.Exists(gifPath)) return gifPath;

        var jpgPath = GetCustomCachePath(videoPath, "jpg");
        if (File.Exists(jpgPath)) return jpgPath;

        return null;
    }

    /// <summary>计算自定义缩略图缓存路径（按扩展名区分 JPEG / GIF）。</summary>
    private static string GetCustomCachePath(string videoPath, string extension)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(videoPath));
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash)
        {
            sb.Append(b.ToString("x2"));
        }
        return Path.Combine(DatabasePathProvider.GetCustomThumbnailsDirectory(), $"{sb}.{extension}");
    }

    /// <summary>删除指定视频已有的全部自定义缩略图文件（JPEG + GIF）。</summary>
    private static void DeleteCustomThumbnailFiles(string videoPath)
    {
        foreach (var ext in new[] { "jpg", "gif" })
        {
            var path = GetCustomCachePath(videoPath, ext);
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch { /* ignore */ }
        }
    }

    /// <summary>从 GIF 文件提取第一帧并保存为静态 JPEG 缩略图，供列表视图使用。</summary>
    private async Task SaveFirstFrameAsJpegAsync(string sourceGifPath, string videoPath, CancellationToken ct)
    {
        try
        {
            using var readStream = new FileStream(sourceGifPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var inStream = readStream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.GifDecoderId, inStream)
                .AsTask(ct).ConfigureAwait(false);
            var frame = await decoder.GetFrameAsync(0).AsTask(ct).ConfigureAwait(false);
            var bitmap = await frame.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Rgba8, BitmapAlphaMode.Premultiplied).AsTask(ct).ConfigureAwait(false);

            var outPath = GetCustomCachePath(videoPath, "jpg");
            await SaveSoftwareBitmapAsJpegAsync(bitmap, outPath,
                AppConstants.CustomThumbnailWidth, AppConstants.CustomThumbnailHeight, ct)
                .ConfigureAwait(false);

            _logger.LogDebug("已保存 GIF 首帧静态缩略图：{Path}", outPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "保存 GIF 首帧静态缩略图失败，回退到 GIF 直接加载");
        }
    }

    /// <summary>使用 MediaComposition.GetThumbnailAsync 截取视频指定时间点的 SoftwareBitmap。</summary>
    private async Task<SoftwareBitmap?> CaptureVideoFrameCoreAsync(
        string videoPath, double positionSeconds, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(videoPath).AsTask(ct).ConfigureAwait(false);
        var clip = await MediaClip.CreateFromFileAsync(file).AsTask(ct).ConfigureAwait(false);
        var composition = new MediaComposition();
        composition.Clips.Add(clip);

        // 直接截取到目标尺寸，避免后续缩放开销
        var thumbStream = await composition.GetThumbnailAsync(
            TimeSpan.FromSeconds(positionSeconds),
            AppConstants.CustomThumbnailWidth,
            AppConstants.CustomThumbnailHeight,
            VideoFramePrecision.NearestFrame).AsTask(ct).ConfigureAwait(false);

        if (thumbStream is null)
        {
            return null;
        }

        var decoder = await BitmapDecoder.CreateAsync(thumbStream).AsTask(ct).ConfigureAwait(false);
        return await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Rgba8,
            BitmapAlphaMode.Premultiplied).AsTask(ct).ConfigureAwait(false);
    }

    /// <summary>缩放 SoftwareBitmap 到指定尺寸（通过中间 JPEG 转码避免格式兼容问题）。</summary>
    private static async Task<SoftwareBitmap> ResizeSoftwareBitmapAsync(
        SoftwareBitmap source, int targetWidth, int targetHeight, CancellationToken ct)
    {
        // 转为 Rgba8 像素格式，确保 BitmapEncoder 兼容
        var normalized = source.BitmapPixelFormat == BitmapPixelFormat.Rgba8
            ? source
            : SoftwareBitmap.Convert(source, BitmapPixelFormat.Rgba8, BitmapAlphaMode.Premultiplied);

        using var memStream = new InMemoryRandomAccessStream();
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, memStream).AsTask(ct).ConfigureAwait(false);
        enc.SetSoftwareBitmap(normalized);
        await enc.FlushAsync().AsTask(ct).ConfigureAwait(false);
        memStream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(memStream).AsTask(ct).ConfigureAwait(false);
        var resized = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Rgba8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform
            {
                ScaledWidth = (uint)targetWidth,
                ScaledHeight = (uint)targetHeight,
                InterpolationMode = BitmapInterpolationMode.Fant
            },
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);

        return resized;
    }

    /// <summary>将 SoftwareBitmap 保存为目标尺寸的 JPEG 文件。</summary>
    private static async Task<string?> SaveSoftwareBitmapAsJpegAsync(
        SoftwareBitmap bitmap, string outPath, int targetWidth, int targetHeight, CancellationToken ct)
    {
        var resized = await ResizeSoftwareBitmapAsync(bitmap, targetWidth, targetHeight, ct).ConfigureAwait(false);

        var dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var fileStream = new FileStream(outPath, FileMode.Create, FileAccess.Write);
        using var outStream = fileStream.AsRandomAccessStream();
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, outStream).AsTask(ct).ConfigureAwait(false);
        enc.SetSoftwareBitmap(resized);
        await enc.FlushAsync().AsTask(ct).ConfigureAwait(false);
        return outPath;
    }
}
