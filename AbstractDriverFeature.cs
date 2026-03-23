using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace LenovoLegionToolkit;

public abstract class AbstractDriverFeature<T>(Func<SafeFileHandle> driverHandleHandle, uint controlCode) : IFeature<T> where T : struct, Enum, IComparable
{
    protected readonly uint ControlCode = controlCode;
    protected readonly Func<SafeFileHandle> DriverHandle = driverHandleHandle;

    protected T LastState;

    public virtual async Task<bool> IsSupportedAsync()
    {
        try
        {
            _ = await GetStateAsync().ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public Task<T[]> GetAllStatesAsync() => Task.FromResult(Enum.GetValues<T>());

    public virtual async Task<T> GetStateAsync()
    {
        //Debug.WriteLine($"[FnLock] Getting state...");

        var outBuffer = await SendCodeAsync(
            DriverHandle(),
            ControlCode,
            GetInBufferValue()
        ).ConfigureAwait(false);

        //Debug.WriteLine($"[FnLock] Raw buffer: 0x{outBuffer:X}");

        var state = await FromInternalAsync(outBuffer).ConfigureAwait(false);

        //Debug.WriteLine($"[FnLock] Parsed state: {state}");

        LastState = state;

        return state;
    }

    public virtual async Task SetStateAsync(T state)
    {
        Debug.WriteLine($"Setting state to {state}... [feature={GetType().Name}]");

        var codes = await ToInternalAsync(state).ConfigureAwait(false);
        foreach (var code in codes)
            await SendCodeAsync(DriverHandle(), ControlCode, code).ConfigureAwait(false);
        LastState = state;

        await VerifyStateSetAsync(state).ConfigureAwait(false);

        Debug.WriteLine($"State set to {state} [feature={GetType().Name}]");
    }

    protected abstract Task<T> FromInternalAsync(uint state);

    protected abstract uint GetInBufferValue();

    protected abstract Task<uint[]> ToInternalAsync(T state);

    protected Task<uint> SendCodeAsync(SafeFileHandle handle, uint controlCode, uint inBuffer) => Task.Run(() =>
    {
        if (PInvokeExtensions.DeviceIoControl(handle, controlCode, inBuffer, out uint outBuffer))
            return outBuffer;

        var error = Marshal.GetLastWin32Error();

        Debug.WriteLine($"DeviceIoControl returned 0, last error: {error} [feature={GetType().Name}]");

        throw new InvalidOperationException($"DeviceIoControl returned 0, last error: {error}");
    });

    private async Task VerifyStateSetAsync(T state)
    {
        var retries = 0;
        var verified = false;

        while (retries < 10)
        {
            if (state.Equals(await GetStateAsync().ConfigureAwait(false)))
            {
                verified = true;
                break;
            }

            retries++;

            await Task.Delay(50).ConfigureAwait(false);
        }

        //if (Log.Instance.IsTraceEnabled)
            //Log.Instance.Trace($"Verify state {state} set {(verified ? "succeeded" : "failed")}. [feature={GetType().Name}]");
    }
}