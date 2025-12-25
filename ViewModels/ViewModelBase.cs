using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RSImageProcessor.ViewModels
{
    /// <summary>
    /// 视图模型基类
    /// </summary>
    public abstract class ViewModelBase : ObservableObject
    {
        private bool _isBusy;
        private string _statusMessage = string.Empty;

        /// <summary>
        /// 是否正在忙
        /// </summary>
        public bool IsBusy
        {
            get => _isBusy;
            set => SetProperty(ref _isBusy, value);
        }

        /// <summary>
        /// 状态消息
        /// </summary>
        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        /// <summary>
        /// 设置忙状态
        /// </summary>
        protected void SetBusy(bool busy, string message = "")
        {
            IsBusy = busy;
            StatusMessage = message;
        }

        /// <summary>
        /// 执行带忙状态的操作
        /// </summary>
        protected async System.Threading.Tasks.Task ExecuteWithBusyAsync(
            Func<System.Threading.Tasks.Task> action, 
            string busyMessage = "处理中...")
        {
            try
            {
                SetBusy(true, busyMessage);
                await action();
            }
            finally
            {
                SetBusy(false, string.Empty);
            }
        }
    }

    /// <summary>
    /// 可选中项的视图模型基类
    /// </summary>
    public abstract class SelectableViewModelBase : ViewModelBase
    {
        private bool _isSelected;

        /// <summary>
        /// 是否选中
        /// </summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}
