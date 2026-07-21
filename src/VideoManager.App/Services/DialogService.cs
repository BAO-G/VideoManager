using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace VideoManager.App.Services;

/// <summary>
/// 基于 <see cref="ContentDialog"/> 的对话框服务实现。
/// 通过 <see cref="MainWindow.ActiveXamlRoot"/> 获取当前活动窗口的 XamlRoot，
/// 确保对话框在正确的可视化树上下文中显示。
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly ILogger<DialogService> _logger;

    public DialogService(ILogger<DialogService> logger)
    {
        _logger = logger;
    }

    /// <summary>获取当前可用的 XamlRoot；若 MainWindow 尚未初始化，则尝试从 App 派生窗口获取。</summary>
    private XamlRoot? ResolveXamlRoot()
    {
        if (MainWindow.ActiveXamlRoot is { } root) return root;

        // 兜底：从当前活动窗口的内容元素获取
        try
        {
            if (App.MainWindow?.Content is FrameworkElement fe)
            {
                return fe.XamlRoot;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ResolveXamlRoot 异常");
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(string title, string content, string primaryText = "确定", string closeText = "取消")
    {
        var dialog = BuildDialog(title, content);
        dialog.PrimaryButtonText = primaryText;
        dialog.SecondaryButtonText = closeText;
        dialog.DefaultButton = ContentDialogButton.Primary;

        var result = await ShowAsyncSafe(dialog);
        return result == ContentDialogResult.Primary;
    }

    /// <inheritdoc />
    public async Task ShowMessageAsync(string title, string content)
    {
        var dialog = BuildDialog(title, content);
        dialog.CloseButtonText = "关闭";
        dialog.DefaultButton = ContentDialogButton.Close;
        await ShowAsyncSafe(dialog);
    }

    /// <inheritdoc />
    public async Task<string?> PromptAsync(string title, string defaultValue = "")
    {
        var textBox = new TextBox
        {
            Text = defaultValue ?? string.Empty,
            PlaceholderText = "请输入…",
            AcceptsReturn = false,
            SelectionStart = (defaultValue ?? string.Empty).Length
        };

        var dialog = BuildDialog(title, string.Empty);
        dialog.Content = textBox;
        dialog.PrimaryButtonText = "确定";
        dialog.SecondaryButtonText = "取消";
        dialog.DefaultButton = ContentDialogButton.Primary;

        var result = await ShowAsyncSafe(dialog);
        return result == ContentDialogResult.Primary ? textBox.Text : null;
    }

    /// <inheritdoc />
    public async Task ShowErrorAsync(string title, string content, Exception? ex = null)
    {
        var dialog = BuildDialog(title, content);
        dialog.CloseButtonText = "关闭";
        dialog.DefaultButton = ContentDialogButton.Close;

        if (ex is not null)
        {
            // 提供复制错误详情的次按钮
            dialog.SecondaryButtonText = "复制错误详情";
            var result = await ShowAsyncSafe(dialog);
            if (result == ContentDialogResult.Secondary)
            {
                await CopyToClipboardAsync(BuildErrorDetail(ex));
            }
        }
        else
        {
            await ShowAsyncSafe(dialog);
        }
    }

    /// <summary>构建通用 ContentDialog。</summary>
    private ContentDialog BuildDialog(string title, string content)
    {
        return new ContentDialog
        {
            Title = title,
            Content = string.IsNullOrEmpty(content) ? null : new TextBlock
            {
                Text = content,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 8
            },
            XamlRoot = ResolveXamlRoot()!
        };
    }

    /// <summary>安全展示对话框，自动处理 XamlRoot 缺失与并发场景。</summary>
    private async Task<ContentDialogResult> ShowAsyncSafe(ContentDialog dialog)
    {
        var xamlRoot = ResolveXamlRoot();
        if (xamlRoot is null)
        {
            // 没有 UI 上下文时降级到日志输出
            _logger.LogWarning("无可用 XamlRoot，已跳过对话框: {Title}", dialog.Title);
            return ContentDialogResult.None;
        }

        dialog.XamlRoot = xamlRoot;
        try
        {
            return await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ShowAsync 失败: {Title}", dialog.Title);
            return ContentDialogResult.None;
        }
    }

    /// <summary>构建异常详情文本（含类型、消息、堆栈）。</summary>
    private static string BuildErrorDetail(Exception ex)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"异常类型: {ex.GetType().FullName}");
        sb.AppendLine($"消息: {ex.Message}");
        sb.AppendLine($"来源: {ex.Source}");
        sb.AppendLine($"堆栈:");
        sb.AppendLine(ex.StackTrace ?? "(无堆栈)");
        if (ex.InnerException is not null)
        {
            sb.AppendLine();
            sb.AppendLine("内部异常:");
            sb.AppendLine(BuildErrorDetail(ex.InnerException));
        }
        return sb.ToString();
    }

    /// <summary>将文本写入剪贴板。</summary>
    private Task CopyToClipboardAsync(string text)
    {
        try
        {
            var package = new DataPackage
            {
                RequestedOperation = DataPackageOperation.Copy
            };
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "复制到剪贴板失败");
        }
        return Task.CompletedTask;
    }
}
