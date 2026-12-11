using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

using Microsoft.Win32.SafeHandles;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace SmartFnKeys.Hardware;

public enum FnLockState
{
	Off,
	On
}

// Управляет Fn Lock через недокументированный драйвер \\.\EnergyDrv (DeviceIoControl,
// код 0x831020E8). Состояние читается/пишется битом №10 выходного буфера.
public sealed class FnLockFeature {
	private const string DriverPath = @"\\.\EnergyDrv";
	private const uint EnergySettingsControlCode = 0x831020E8;
	private const uint QueryStateInput = 0x2;
	private const uint SetOnInput = 0xE;
	private const uint SetOffInput = 0xF;
	private const int FnLockBitIndex = 10;
	private const int VerifyRetryCount = 10;
	private const int VerifyRetryDelayMs = 50;

	private static readonly object DriverHandleLock = new();
	private static SafeFileHandle? _driverHandle;

	public async Task<FnLockState> GetStateAsync() {
		var raw = await SendAsync(QueryStateInput).ConfigureAwait(false);
		return IsBitSet(raw, FnLockBitIndex) ? FnLockState.On : FnLockState.Off;
	}

	/// <returns>
	/// true, если драйвер подтвердил новое состояние. Отрицательный результат важен сам по
	/// себе: драйвер принимает команду молча, и раньше неудача выглядела в логе как успех.
	/// </returns>
	public async Task<bool> SetStateAsync(FnLockState state) {
		var input = state == FnLockState.On ? SetOnInput : SetOffInput;
		await SendAsync(input).ConfigureAwait(false);

		// Драйвер не гарантирует, что состояние применится мгновенно — ждём подтверждения.
		for (var i = 0; i < VerifyRetryCount; i++) {
			if (await GetStateAsync().ConfigureAwait(false) == state)
				return true;

			await Task.Delay(VerifyRetryDelayMs).ConfigureAwait(false);
		}

		return false;
	}

	public async Task ToggleAsync() {
		var current = await GetStateAsync().ConfigureAwait(false);
		await SetStateAsync(current == FnLockState.On ? FnLockState.Off : FnLockState.On).ConfigureAwait(false);
	}

	public async Task<bool> GetCurrentState()
		=> (await GetStateAsync().ConfigureAwait(false)) == FnLockState.On;

	public Task<bool> Enable() => SetStateAsync(FnLockState.On);

	public Task<bool> Disable() => SetStateAsync(FnLockState.Off);

	private static Task<uint> SendAsync(uint input) => Task.Run(() => {
		var handle = GetDriverHandle();

		if (!TryDeviceIoControl(handle, EnergySettingsControlCode, input, out var output)) {
			var error = Marshal.GetLastWin32Error();
			throw new InvalidOperationException($"DeviceIoControl on {DriverPath} failed with Win32 error {error}");
		}

		return output;
	});

	private static unsafe bool TryDeviceIoControl(SafeFileHandle handle, uint controlCode, uint input, out uint output) {
		uint result = 0;

		var ok = PInvoke.DeviceIoControl(
			new HANDLE(handle.DangerousGetHandle()),
			controlCode,
			&input,
			sizeof(uint),
			&result,
			sizeof(uint),
			null,
			null);

		output = result;
		return ok;
	}

	private static bool IsBitSet(uint value, int bitIndex) => (value & (1u << bitIndex)) != 0;

	private static SafeFileHandle GetDriverHandle() {
		if (_driverHandle is not null)
			return _driverHandle;

		lock (DriverHandleLock) {
			if (_driverHandle is not null)
				return _driverHandle;

			var handle = PInvoke.CreateFile(
				DriverPath,
				(uint)FILE_ACCESS_RIGHTS.FILE_READ_DATA | (uint)FILE_ACCESS_RIGHTS.FILE_WRITE_DATA,
				FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
				null,
				FILE_CREATION_DISPOSITION.OPEN_EXISTING,
				FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL,
				null);

			if (handle.IsInvalid)
				throw new InvalidOperationException($"Could not open a handle to the driver {DriverPath}");

			_driverHandle = handle;
		}

		return _driverHandle;
	}
}
