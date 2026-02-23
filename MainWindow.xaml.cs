using System;
using LenovoLegionToolkit;
using Microsoft.UI.Xaml;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace SmartFnKeys
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private readonly FnLockFeature _fnLock = new();

        public MainWindow()
        {
            InitializeComponent();
            LoadInitialState();
            var result = Drivers.Test(); // или просто Test(), если в том же классе

            StatusRun.Text = $"Current status: {result}";
        }

        public async void SwitchFnStatus_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SwitchFnStatus.IsEnabled = false;

                await _fnLock.ToggleAsync();

                var state = await _fnLock.GetStateAsync();

                StatusRun.Text = $"Current status: {state}";
            }
            catch (Exception ex)
            {
                StatusRun.Text = $"Error: {ex.Message}";
            }
            finally
            {
                SwitchFnStatus.IsEnabled = true;
            }
        }

        private async void LoadInitialState()
        {
            try
            {
                var state = await _fnLock.GetStateAsync();
                StatusRun.Text = $"Current status: {state}";
            }
            catch (Exception ex)
            {
                StatusRun.Text = $"Error: {ex.Message}";
            }
        }

        private void RefreshWindows_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            var windows = WindowsList.GetOpenWindows();
            WindowsListView.ItemsSource = windows;
        }
    }
}
