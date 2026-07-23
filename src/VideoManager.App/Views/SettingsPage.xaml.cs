using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using VideoManager.App.ViewModels;

namespace VideoManager.App.Views;

/// <summary>
/// 设置页面：扫描根目录管理、缩略图管理、关于信息。
/// </summary>
public sealed partial class SettingsPage : Page
{
    /// <summary>页面视图模型实例。</summary>
    public SettingsViewModel ViewModel { get; } =
        App.Services.GetRequiredService<SettingsViewModel>();

    public SettingsPage()
    {
        InitializeComponent();
        ViewModel.RequestFolderPicker += OnRequestFolderPicker;
        ViewModel.RequestFilePicker += OnRequestFilePicker;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.RequestFolderPicker -= OnRequestFolderPicker;
        ViewModel.RequestFilePicker -= OnRequestFilePicker;
    }

    /// <summary>弹出文件夹选择器：将所选路径返回给 VM。</summary>
    private async Task<string?> OnRequestFolderPicker()
    {
        var window = App.MainWindow;
        if (window is null)
        {
            return null;
        }

        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder;

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    /// <summary>弹出文件选择器：将所选文件路径返回给 VM（用于配置外部播放器）。</summary>
    private async Task<string?> OnRequestFilePicker()
    {
        var window = App.MainWindow;
        if (window is null)
        {
            return null;
        }

        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.FileTypeFilter.Add(".exe");
            picker.FileTypeFilter.Add(".lnk");
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder;

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>移除扫描根目录。</summary>
    private void OnRemoveRootClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path)
        {
            _ = ViewModel.RemoveScanRootAsync(path);
        }
    }
}
