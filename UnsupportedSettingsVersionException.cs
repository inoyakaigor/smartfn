using System;

namespace SmartFnKeys
{
	/// <summary>
	/// settings.json сохранён более новой версией приложения.
	/// </summary>
	public sealed class UnsupportedSettingsVersionException : Exception
	{
		public UnsupportedSettingsVersionException(int fileVersion, int supportedVersion)
			: base($"Settings file version {fileVersion} is newer than this app supports ({supportedVersion}).") {
			FileVersion = fileVersion;
			SupportedVersion = supportedVersion;
		}

		public int FileVersion { get; }

		public int SupportedVersion { get; }
	}
}
