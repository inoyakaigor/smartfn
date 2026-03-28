using LenovoLegionToolkit;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using WinRT.Interop;

namespace SmartFnKeys
{
    public sealed partial class MainWindow : Window
    {
		// ��������� Win32
		private const uint WM_SETICON = 0x0080;
		private const int ICON_SMALL = 0;
		private const int ICON_BIG = 1;

		private readonly FnLockFeature _fnLock = new();
        private DispatcherTimer _focusTimer;
        private string _previousFocusedWindow = string.Empty;
        List<WindowInfo> _windowFnStatuses = new List<WindowInfo>();
		//List<WindowInfo> _settings = new List<WindowInfo>();
		ObservableCollection<WindowInfo> _settings = new ObservableCollection<WindowInfo>();

		public MainWindow()
        {
            InitializeComponent();
			SetTitleBarIcon();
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

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

		private unsafe void SetTitleBarIcon()
		{
            try { 
        		var hWnd = (HWND)WindowNative.GetWindowHandle(this);
        
        		string mainModulePath = Process.GetCurrentProcess().MainModule.FileName;
        
        		// 3. ��������� ������ �� �������� EXE
        		HICON hIcon;
        		fixed (char* pPath = mainModulePath)
        		{
        			// �������� PCWSTR (��������� �� ������) � ������ HINSTANCE
        			hIcon = PInvoke.ExtractIcon(default(HINSTANCE), new PCWSTR(pPath), 0);
        		}
        
        		// 4. ���������, ��� ������ ������� ���������
        		if (hIcon.Value != null) {
				    // � CsWin32 LPARAM ��������� nint. �������� void* -> nint
				    nint iconHandle = (nint)hIcon.Value;
				    // ������������� ������� � ����� ������ ����� SendMessage
				    PInvoke.SendMessage(hWnd, PInvoke.WM_SETICON, new WPARAM((nuint)ICON_BIG), new LPARAM(iconHandle));
        			PInvoke.SendMessage(hWnd, PInvoke.WM_SETICON, new WPARAM((nuint)ICON_SMALL), new LPARAM(iconHandle));
        		}
        	} catch (Exception ex) {
                Debug.WriteLine($"Failed to set icon: {ex.Message}");
            }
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
			//var windows = WindowsList.GetOpenWindows();
			//string formattedJson = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
			//Debug.WriteLine(formattedJson);
   //         Debug.WriteLine($"����� ����� {_settings.Count}");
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
                //RefreshWindows();
            }

            LoadCurrentState();
        }

        public void WindowsListView_ToggleChanged(object sender, RoutedEventArgs e)
        {
            return;
        }

        private async void LoadSettings() {
            var savedSettings = await Settings.LoadSettings();
            _settings = new ObservableCollection<WindowInfo>(savedSettings ?? new List<WindowInfo>());
            WindowsListView.ItemsSource = _settings;
        }


		private async void AddRule(object sender, RoutedEventArgs e)
		{
			// ������� ��������� ������ ������ ���������
			var picker = new ProcessPickerContent();

			// ������� ���������� ����
			ContentDialog dialog = new ContentDialog
			{
				Title = "Add new rule",
				Content = picker,
				PrimaryButtonText = "Add new rule",
				CloseButtonText = "Cancel",
                MinWidth=1000,
				XamlRoot = Content.XamlRoot,
				FullSizeDesired = false
			};

			// ���: �������������� ���������� ����������� ������� WinUI 3
			dialog.Resources["ContentDialogMaxWidth"] = 800; // ������� ������ ������
			//dialog.Resources["ContentDialogMaxHeight"] = 800;  // ������� ������ ������

			var result = await dialog.ShowAsync();

			// ���� ������ ������ "��������" � ������� ������
			if (result == ContentDialogResult.Primary && picker.SelectedProcess != null)
			{
				var newRule = picker.SelectedProcess;
				newRule.IsActive = true;

				_settings.Add(newRule);

				// ��������� ����������� � ������� ����
				RefreshWindows();
			}
		}
	}
}
