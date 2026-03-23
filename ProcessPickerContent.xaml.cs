using Microsoft.UI.Xaml.Controls;
using System.Linq;

namespace SmartFnKeys
{
	public sealed partial class ProcessPickerContent : UserControl
	{
		public ProcessPickerContent()
		{
			this.InitializeComponent();
			LoadAllProcesses();
		}

		private void LoadAllProcesses()
		{
			var windows = WindowsList.GetOpenWindows()
				.Where(p => p.ProcessName != "textinputhost.exe")
				.OrderBy(p => p.Title)
				.ToList();

			AllProcessesListView.ItemsSource = windows;

		}

		// Метод для получения выбранного пользователем процесса
		public WindowInfo SelectedProcess => (WindowInfo)AllProcessesListView.SelectedItem;
	}
}