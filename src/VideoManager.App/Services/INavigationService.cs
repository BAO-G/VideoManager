namespace VideoManager.App.Services;

/// <summary>
/// 导航服务：基于页面 Key 完成视图间路由，并对外暴露导航状态与事件。
/// </summary>
public interface INavigationService
{
    /// <summary>当前是否可后退。</summary>
    bool CanGoBack { get; }

    /// <summary>页面导航完成后触发，参数为目标页面 Key。</summary>
    event EventHandler<string>? Navigated;

    /// <summary>绑定承载页面的 Frame。</summary>
    void AttachFrame(Microsoft.UI.Xaml.Controls.Frame frame);

    /// <summary>注册页面 Key 与对应类型。</summary>
    void Register(string pageKey, Type pageType);

    /// <summary>导航到指定 Key 的页面，可携带参数。</summary>
    void NavigateTo(string pageKey, object? parameter = null);

    /// <summary>后退一页。</summary>
    void GoBack();
}
