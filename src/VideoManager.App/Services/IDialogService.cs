namespace VideoManager.App.Services;

/// <summary>
/// 对话框服务：统一封装确认、消息、输入与错误对话框的展示。
/// </summary>
public interface IDialogService
{
    /// <summary>展示确认对话框，返回是否点击了主按钮。</summary>
    Task<bool> ConfirmAsync(string title, string content, string primaryText = "确定", string closeText = "取消");

    /// <summary>展示信息对话框。</summary>
    Task ShowMessageAsync(string title, string content);

    /// <summary>展示输入对话框，返回用户输入；取消则返回 null。</summary>
    Task<string?> PromptAsync(string title, string defaultValue = "");

    /// <summary>展示错误对话框，可附带异常详情。</summary>
    Task ShowErrorAsync(string title, string content, Exception? ex = null);
}
