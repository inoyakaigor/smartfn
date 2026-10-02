using Microsoft.UI.Xaml.Media;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SmartFnKeys
{
    public class WindowInfo : INotifyPropertyChanged
    {
        private bool _isFnActive;
        private bool _isRuleActive;
        private string _title = string.Empty;

		public string ProcessName { get; set; } = string.Empty;
        public string Title
		{
			get => _title;
			set
			{
				_title = value;
				OnPropertyChanged();
			}
		}
		public string FullPath { get; set; } = string.Empty;
        public bool IsFnActive {
            get => _isFnActive;
            set {
                _isFnActive = value;
                OnPropertyChanged();
            }
        } // Для состояния ToggleSwitch
        public ImageSource? AppIcon { get; set; }
        public bool IsRuleActive
		{
			get => _isRuleActive;
			set
			{
				_isRuleActive = value;
				OnPropertyChanged();
			}
		}

		public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
	}
}
