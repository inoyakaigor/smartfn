using Microsoft.UI.Xaml.Media;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SmartFnKeys
{
    public class WindowInfo : INotifyPropertyChanged
    {
        private bool _isActive;
        public string ProcessName { get; set; }
        public string Title { get; set; }
        public string FullPath { get; set; }
        public bool IsActive {
            get => _isActive;
            set {
                _isActive = value;
                OnPropertyChanged();
            }
        } // Для состояния ToggleSwitch
        public ImageSource? AppIcon { get; set; }
        public bool RuleIsActive { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? name = null) {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
	}
}
