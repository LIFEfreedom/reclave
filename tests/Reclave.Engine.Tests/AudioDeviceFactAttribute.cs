using Reclave.Audio;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A test that plays through OpenAL. On a machine without a sound device the run names it as skipped
/// instead of passed (ReviewV12 T12-10); <c>ALSOFT_DRIVERS=null</c> gives one that plays into nothing.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class AudioDeviceFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Found = new(() =>
    {
        using var device = new AudioDevice();
        return device.Update();
    });

    public AudioDeviceFactAttribute()
    {
        if (!Found.Value) { Skip = "No sound device here (ALSOFT_DRIVERS=null gives a silent one)."; }
    }
}
