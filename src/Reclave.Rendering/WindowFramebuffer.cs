namespace Reclave.Rendering;

/// <summary>
/// What DesktopGL's window framebuffer really is. <c>PresentationParameters.MultiSampleCount</c> says what
/// was asked, not what the window got. The game asks for no MSAA (ReviewV9 R9-1); under MonoGame 3.8.4
/// a <c>PreferMultiSampling</c> request still left framebuffer 0 without samples, 3.8.5+ retries until
/// it has 16.
/// </summary>
internal static unsafe class WindowFramebuffer
{
    private const uint FramebufferBinding = 0x8CA6;
    private const uint Framebuffer = 0x8D40;
    private const uint SampleCount = 0x80A9;

    /// <summary>GL_SAMPLES of framebuffer 0, the binding left as it was; null without GL.</summary>
    public static int? Samples()
    {
        try
        {
            var get = (delegate* unmanaged<uint, int*, void>)SdlLibrary.GetProcAddress("glGetIntegerv");
            var bind = (delegate* unmanaged<uint, uint, void>)SdlLibrary.GetProcAddress("glBindFramebuffer");
            if (get is null || bind is null) { return null; }
            int bound, samples;
            get(FramebufferBinding, &bound);
            if (bound != 0) { bind(Framebuffer, 0); }
            get(SampleCount, &samples);
            if (bound != 0) { bind(Framebuffer, (uint)bound); }
            return Math.Max(0, samples);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }
}
