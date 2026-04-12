using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace LenovoLegionToolkit;
using System;

public enum FnLockState
{
    [Display(ResourceType = typeof(Resource), Name = "FnLockState_Off")]
    Off,
    [Display(ResourceType = typeof(Resource), Name = "FnLockState_On")]
    On
}

public class FnLockFeature() : AbstractDriverFeature<FnLockState>(Drivers.GetEnergy, Drivers.IOCTL_ENERGY_SETTINGS)
{
    protected override uint GetInBufferValue() => 0x2;

    protected override Task<uint[]> ToInternalAsync(FnLockState state)
    {
        var lockOn = state switch
        {
            FnLockState.On => true,
            FnLockState.Off => false,
            _ => throw new InvalidOperationException("Invalid state"),
        };

        var value = lockOn ? new uint[] { 0xE } : [0xF];
        return Task.FromResult(value);
    }

    protected override Task<FnLockState> FromInternalAsync(uint state)
    {
        var value = state.GetNthBit(10) ? FnLockState.On : FnLockState.Off;
        return Task.FromResult(value);
    }

    public async Task ToggleAsync()
    {
        var current = await GetStateAsync().ConfigureAwait(false);

        var next = current == FnLockState.On
            ? FnLockState.Off
            : FnLockState.On;

        await SetStateAsync(next).ConfigureAwait(false);
	}

    public async Task<bool> GetCurrentState() {
        var current = await GetStateAsync().ConfigureAwait(false);
        return current == FnLockState.On;
    }

	public async Task Enable()
	{
		await SetStateAsync(FnLockState.On).ConfigureAwait(false);
	}

	public async Task Disable()
	{
		await SetStateAsync(FnLockState.Off).ConfigureAwait(false);
	}
}