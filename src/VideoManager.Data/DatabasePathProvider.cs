using VideoManager.Core.Constants;

namespace VideoManager.Data;

/// <summary>
/// 管理本地数据文件路径与连接字符串。
/// 缩略图默认存储在应用程序基目录（与主程序同级），便于打包为普通桌面应用时随身携带。
/// 数据库与日志仍保留在系统 LocalAppData，避免安装目录只读导致写入失败。
/// </summary>
public static class DatabasePathProvider
{
    /// <summary>
    /// 获取应用程序基目录下的数据目录。
    /// 使用 AppContext.BaseDirectory 可在 Windows、macOS、Linux 上正确解析主程序所在目录。
    /// </summary>
    public static string GetApplicationDataDirectory()
    {
        string baseDir = AppContext.BaseDirectory;
        if (string.IsNullOrEmpty(baseDir))
        {
            // 兜底：如果 BaseDirectory 为空，使用当前工作目录
            baseDir = Environment.CurrentDirectory;
        }

        string dataDir = Path.Combine(baseDir, AppConstants.AppDataFolderName);
        Directory.CreateDirectory(dataDir);
        return dataDir;
    }

    private static string GetAppDataBaseDirectory()
    {
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(baseDir)) baseDir = AppContext.BaseDirectory;

        string appDir = Path.Combine(baseDir, AppConstants.AppName);
        Directory.CreateDirectory(appDir);
        return appDir;
    }

    public static string GetDatabaseFilePath() =>
        Path.Combine(GetAppDataBaseDirectory(), AppConstants.DefaultDbFileName);

    public static string GetConnectionString() =>
        $"Data Source={GetDatabaseFilePath()}";

    public static string GetThumbnailsDirectory()
    {
        string dir = Path.Combine(GetApplicationDataDirectory(), AppConstants.ThumbnailsFolderName);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>用户自定义缩略图存储目录（与自动生成的缩略图缓存分离）。</summary>
    public static string GetCustomThumbnailsDirectory()
    {
        string dir = Path.Combine(GetApplicationDataDirectory(), AppConstants.CustomThumbnailsFolderName);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetLogsDirectory()
    {
        string dir = Path.Combine(GetAppDataBaseDirectory(), "Logs");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>旧版缩略图目录（LocalAppData），用于迁移检测。</summary>
    public static string GetLegacyThumbnailsDirectory() =>
        Path.Combine(GetAppDataBaseDirectory(), AppConstants.ThumbnailsFolderName);

    /// <summary>旧版自定义缩略图目录（LocalAppData），用于迁移检测。</summary>
    public static string GetLegacyCustomThumbnailsDirectory() =>
        Path.Combine(GetAppDataBaseDirectory(), AppConstants.CustomThumbnailsFolderName);
}
