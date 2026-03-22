using Microsoft.UI.Xaml.Media;

namespace SmartFnKeys
{
    public class WindowInfo
    {
        public string ProcessName { get; set; }
        public string Title { get; set; }
        public string FullPath { get; set; }
        public bool IsActive { get; set; } // Для состояния ToggleSwitch
        public ImageSource? AppIcon { get; set; }
        public bool RuleIsActive { get; set; }
	}
}
