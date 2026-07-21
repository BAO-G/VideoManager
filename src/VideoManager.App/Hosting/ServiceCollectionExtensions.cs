using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VideoManager.App.Services;
using VideoManager.App.ViewModels;
using VideoManager.Core.Services.Interfaces;
using VideoManager.Data;
using VideoManager.Data.Repositories;

namespace VideoManager.App.Hosting;

/// <summary>
/// 应用 DI 容器注册中心：集中注册数据访问、核心服务、UI 服务与视图模型。
/// </summary>
public static class ServiceCollectionExtensions
{
    public static void ConfigureServices(IServiceCollection services)
    {
        RegisterDataLayer(services);
        RegisterCoreServices(services);
        RegisterAppServices(services);
        RegisterViewModels(services);
    }

    /// <summary>数据访问层：DbContext 工厂、初始化器与仓储。</summary>
    private static void RegisterDataLayer(IServiceCollection services)
    {
        // LibraryDbContext 通过工厂模式提供，避免上下文生命周期问题
        services.AddDbContextFactory<LibraryDbContext>(options =>
        {
            options.UseSqlite(DatabasePathProvider.GetConnectionString());
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
#if DEBUG
            options.EnableSensitiveDataLogging();
#endif
        });

        services.AddSingleton<DatabaseInitializer>();
        services.AddSingleton<IVideoRepository, VideoRepository>();
        services.AddSingleton<ITagRepository, TagRepository>();
        services.AddSingleton<IScanRootRepository, ScanRootRepository>();
    }

    /// <summary>核心业务服务实现（位于 App 项目，因为依赖 WinRT/WinUI API）。</summary>
    private static void RegisterCoreServices(IServiceCollection services)
    {
        services.AddSingleton<IFileScannerService, FileScannerService>();
        services.AddSingleton<IIndexingService, IndexingService>();
        services.AddSingleton<ITagService, TagService>();
        services.AddSingleton<IFileOperationService, FileOperationService>();
        services.AddSingleton<ISearchService, SearchService>();
        services.AddSingleton<IMetadataService, MetadataService>();
        services.AddSingleton<IThumbnailService, ThumbnailService>();
        services.AddSingleton<IWatcherService, WatcherService>();
    }

    /// <summary>UI 服务：本地设置、主题、对话框、导航。</summary>
    private static void RegisterAppServices(IServiceCollection services)
    {
        services.AddSingleton<ILocalSettingsService, LocalSettingsService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<INavigationService, NavigationService>();
    }

    /// <summary>视图模型：每次请求时解析（保证获取最新服务实例）。</summary>
    private static void RegisterViewModels(IServiceCollection services)
    {
        services.AddTransient<VideoLibraryViewModel>();
        services.AddTransient<PlayerViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<ThumbnailEditorViewModel>();
    }
}
