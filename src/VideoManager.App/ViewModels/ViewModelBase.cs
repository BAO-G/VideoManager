using CommunityToolkit.Mvvm.ComponentModel;

namespace VideoManager.App.ViewModels;

/// <summary>
/// 视图模型基类，提供公共属性与变更通知支持。
/// </summary>
public abstract class ViewModelBase : ObservableObject
{
    private bool _isBusy;

    /// <summary>指示视图模型是否正在执行耗时操作（用于绑定 Loading/ProgressOverlay 等）。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsBusy));
            }
        }
    }
}
