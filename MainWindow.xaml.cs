using LenovoLegionToolkit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Text;

namespace SmartFnKeys
{
    public sealed partial class MainWindow : Window
    {
        private readonly FnLockFeature _fnLock = new();
        private DispatcherTimer _focusTimer;
        private string _previousFocusedWindow = string.Empty;
        List<WindowInfo> _windowFnStatuses = new List<WindowInfo>();
        List<WindowInfo>? _settings = new List<WindowInfo>();

        public MainWindow()
        {
            InitializeComponent();
            RefreshWindows();
            LoadSettings();
            //Activated += MainWindow_Activated;

            // �������������� ������
            _focusTimer = new DispatcherTimer();
            _focusTimer.Interval = TimeSpan.FromMilliseconds(50); // �������� ������ 0.5 ���
            _focusTimer.Tick += FocusTimer_Tick;
            _focusTimer.Start();
            Closed += (s, e) =>
            {
                _focusTimer?.Stop();
            };
        }

        private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            // ������������, ����� ��� �������� ������ ���� ��� ��� �������
            Activated -= MainWindow_Activated;

            LoadCurrentState();
            RefreshWindows(); // �� �������� ��������� ��� ������ ���������
        }

        public async void SwitchFnStatus_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                //SwitchFnStatus.IsEnabled = false;

                await _fnLock.ToggleAsync();

                var state = await _fnLock.GetStateAsync();

                Title = $"Current status: {state}";
            }
            catch (Exception ex)
            {
                Title = $"Error: {ex.Message}";
            }
            finally
            {
                
               //SwitchFnStatus.IsEnabled = true;
            }
        }

        private async void LoadCurrentState()
        {
            // ��������: ���� ���������� ���� ��� ����� 0 (IntPtr.Zero), �������
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hWnd == IntPtr.Zero) {
                return;
            }

            try
            {
                var state = await _fnLock.GetStateAsync();
                Title = $"Smart Fn Keys | Status: {state}";
            }
            catch (Exception ex)
            {
                // �� �������� ������, ���� ���� ����������� � �������� ���������� catch
                if (WinRT.Interop.WindowNative.GetWindowHandle(this) != IntPtr.Zero)
                {
                    return;
                }

                Title = $"Smart Fn Keys | Error: {ex.Message}";
            }
        }

        public void RefreshWindows(object? sender = null, RoutedEventArgs? e = null)
        {
            var windows = WindowsList.GetOpenWindows();
            WindowsListView.ItemsSource = _settings;
        }

        private void FocusTimer_Tick(object sender, object e)
        {
            // 1. �������� ���������� ��������� ����
            IntPtr activeHWnd = WindowsList.GetForegroundWindow();

            // 2. ���������� ��� ��������� ����� GetWindowText ��� ��������� ���������
            StringBuilder titleBuilder = new StringBuilder(256);
            // ��� ����� ������� GetWindowText ��������� � WindowsList ��� ���������������� ������
            WindowsList.GetWindowText(activeHWnd, titleBuilder, 256);

            string title = titleBuilder.ToString();

            if (string.IsNullOrEmpty(title))
            {
                return;
            }
            
            //StatusRun.Text = $"Focus: {title}";
            
            if (_previousFocusedWindow != title)
            {
                _previousFocusedWindow = title;
                RefreshWindows();
            }

            LoadCurrentState();
        }

        public void WindowsListView_ToggleChanged(object sender, RoutedEventArgs e)
        {
            return;
        }

        private async void LoadSettings() {
            _settings = await Settings.LoadSettings();
        }
    }
}
