using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>Синхронная малая сетка фактической глубины DesktopGL, как ReadDepth оригинала.</summary>
internal sealed unsafe class OpenGlDepth : IDisposable
{
    private readonly delegate* unmanaged<int, int, int, int, uint, uint, float*, void> _read =
        (delegate* unmanaged<int, int, int, int, uint, uint, float*, void>)Address("glReadPixels");
    private readonly delegate* unmanaged<uint, int*, void> _get = (delegate* unmanaged<uint, int*, void>)Address("glGetIntegerv");
    private readonly delegate* unmanaged<uint, int, void> _pack = (delegate* unmanaged<uint, int, void>)Address("glPixelStorei");
    private readonly delegate* unmanaged<uint, uint, void> _buffer = (delegate* unmanaged<uint, uint, void>)Address("glBindBuffer");
    private readonly delegate* unmanaged<uint, uint, void> _framebuffer = (delegate* unmanaged<uint, uint, void>)Address("glBindFramebuffer");
    private readonly delegate* unmanaged<uint> _error = (delegate* unmanaged<uint>)Address("glGetError");
    private readonly delegate* unmanaged<int, uint*, void> _genFramebuffer = (delegate* unmanaged<int, uint*, void>)Address("glGenFramebuffers");
    private readonly delegate* unmanaged<int, uint*, void> _genRenderbuffer = (delegate* unmanaged<int, uint*, void>)Address("glGenRenderbuffers");
    private readonly delegate* unmanaged<int, uint*, void> _deleteFramebuffer = (delegate* unmanaged<int, uint*, void>)Address("glDeleteFramebuffers");
    private readonly delegate* unmanaged<int, uint*, void> _deleteRenderbuffer = (delegate* unmanaged<int, uint*, void>)Address("glDeleteRenderbuffers");
    private readonly delegate* unmanaged<uint, uint, void> _renderbuffer = (delegate* unmanaged<uint, uint, void>)Address("glBindRenderbuffer");
    private readonly delegate* unmanaged<uint, uint, int, int, void> _storage = (delegate* unmanaged<uint, uint, int, int, void>)Address("glRenderbufferStorage");
    private readonly delegate* unmanaged<uint, uint, uint, uint, void> _attach = (delegate* unmanaged<uint, uint, uint, uint, void>)Address("glFramebufferRenderbuffer");
    private readonly delegate* unmanaged<uint, uint, uint, int*, void> _attachment = (delegate* unmanaged<uint, uint, uint, int*, void>)Address("glGetFramebufferAttachmentParameteriv");
    private readonly delegate* unmanaged<uint, uint, int*, void> _renderbufferParameter = (delegate* unmanaged<uint, uint, int*, void>)Address("glGetRenderbufferParameteriv");
    private readonly delegate* unmanaged<uint, void> _drawBuffer = (delegate* unmanaged<uint, void>)Address("glDrawBuffer");
    private readonly delegate* unmanaged<uint, void> _readBuffer = (delegate* unmanaged<uint, void>)Address("glReadBuffer");
    private readonly delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> _blit =
        (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)Address("glBlitFramebuffer");
    private readonly delegate* unmanaged<uint, void> _enable = (delegate* unmanaged<uint, void>)Address("glEnable");
    private readonly delegate* unmanaged<uint, void> _disable = (delegate* unmanaged<uint, void>)Address("glDisable");
    private readonly uint[] _packNames = [0x0D05, 0x0D02, 0x0D03, 0x0D04, 0x0D00, 0x0D01];
    private readonly int[] _oldPack = new int[6];
    private readonly float[] _values = new float[100];
    private uint _resolveFramebuffer;
    private uint _resolveDepth;
    private uint _resolveFormat;
    private bool _depthNotRenderbufferLogged;
    private readonly GlErrorPolicy _errors;

    /// <summary>Куда уходят коды чужих ошибок GL и своя ошибка чтения глубины, по разу.</summary>
    public Action<string>? Log { get => _errors.Log; set => _errors.Log = value; }

    public OpenGlDepth()
    {
        _errors = new GlErrorPolicy(() => _error());
    }

    public int Visible(int x, int y, int count, in Viewport viewport, int targetHeight, bool renderTarget, in Matrix projection, float threshold)
    {
        count = Math.Clamp(count, 1, 10);
        // Р15: правая/нижняя границы исключающие; последний допустимый пиксель участвует.
        var left = Math.Clamp(x, viewport.X, viewport.X + viewport.Width);
        var right = Math.Clamp(x + count, viewport.X, viewport.X + viewport.Width);
        var top = Math.Clamp(y, viewport.Y, viewport.Y + viewport.Height);
        var bottom = Math.Clamp(y + count, viewport.Y, viewport.Y + viewport.Height);
        if (left == right || top == bottom) { return 0; }
        // Чужая устаревшая ошибка не должна приписываться своим вызовам.
        _errors.DrainStale();
        var width = right - left;
        var height = bottom - top;
        var previousBuffer = Integer(0x88ED);
        var previousRead = Integer(0x8CAA);
        var draw = Integer(0x8CA6);
        var previousRenderbuffer = Integer(0x8CA7);
        var scissor = Integer(0x0C11) != 0;
        var multisample = Integer(0x80A9) > 0;
        for (var index = 0; index < _packNames.Length; index++)
        {
            _oldPack[index] = Integer(_packNames[index]);
            _pack(_packNames[index], index == 0 ? 4 : 0);
        }
        try
        {
            _buffer(0x88EB, 0);
            _framebuffer(0x8CA8, (uint)draw);
            // MonoGame переворачивает вершины у RenderTarget, поэтому его Y уже совпадает с GL.
            var readY = renderTarget ? top : targetHeight - bottom;
            if (multisample)
            {
                if (DepthFormat(draw) is not { } format) { return 0; }
                Resolve(format);
                _framebuffer(0x8CA8, (uint)draw);
                _framebuffer(0x8CA9, _resolveFramebuffer);
                if (scissor) { _disable(0x0C11); }
                _blit(left, readY, right, readY + height, 0, 0, width, height, 0x00000100, 0x2600);
                _framebuffer(0x8CA8, _resolveFramebuffer);
                left = readY = 0;
            }
            fixed (float* values = _values)
            { _read(left, readY, width, height, 0x1902, 0x1406, values); }
            var error = _error();
            if (_errors.OwnFailed(error)) { return 0; }
        }
        finally
        {
            if (scissor) { _enable(0x0C11); }
            _framebuffer(0x8CA9, (uint)draw);
            _framebuffer(0x8CA8, (uint)previousRead);
            _renderbuffer(0x8D41, (uint)previousRenderbuffer);
            _buffer(0x88EB, (uint)previousBuffer);
            for (var index = 0; index < _packNames.Length; index++) { _pack(_packNames[index], _oldPack[index]); }
        }
        var visible = 0;
        for (var index = 0; index < width * height; index++)
        {
            var depth = projection.M43 / ((double)_values[index] + projection.M33);
            if (depth >= threshold) { visible++; }
        }
        return visible;
    }

    // MSAA ReadPixels запрещён; разрешается только малая сетка с тем же форматом глубины.
    // ReviewV9 R9-7: a depth that is no renderbuffer has no format to copy into; it threw in the middle of
    // the frame. Now the flare is not seen, as after an error of its own, and the log says why once.
    private uint? DepthFormat(int framebuffer)
    {
        if (framebuffer == 0)
        {
            var bits = Integer(0x0D56);
            var stencil = Integer(0x0D57);
            return stencil > 0 ? bits > 24 ? 0x8CADu : 0x88F0u : bits <= 16 ? 0x81A5u : bits <= 24 ? 0x81A6u : 0x8CACu;
        }
        int type = 0, name = 0, format = 0;
        _attachment(0x8CA8, 0x8D00, 0x8CD0, &type);
        if (type != 0x8D41)
        {
            if (!_depthNotRenderbufferLogged) { _depthNotRenderbufferLogged = true; Log?.Invoke("FLARE: the depth of a multisampled target is no renderbuffer; flares are not drawn on it."); }
            return null;
        }
        _attachment(0x8CA8, 0x8D00, 0x8CD1, &name);
        _renderbuffer(0x8D41, (uint)name);
        _renderbufferParameter(0x8D41, 0x8D44, &format);
        return (uint)format;
    }

    private void Resolve(uint format)
    {
        if (_resolveFramebuffer == 0)
        {
            uint framebuffer = 0, depth = 0;
            _genFramebuffer(1, &framebuffer);
            _genRenderbuffer(1, &depth);
            _resolveFramebuffer = framebuffer;
            _resolveDepth = depth;
        }
        _renderbuffer(0x8D41, _resolveDepth);
        if (_resolveFormat != format)
        {
            _storage(0x8D41, format, 10, 10);
            _resolveFormat = format;
        }
        _framebuffer(0x8CA9, _resolveFramebuffer);
        _attach(0x8CA9, 0x8D00, 0x8D41, _resolveDepth);
        _drawBuffer(0);
        _framebuffer(0x8CA8, _resolveFramebuffer);
        _readBuffer(0);
    }

    public void Dispose()
    {
        var framebuffer = _resolveFramebuffer;
        var depth = _resolveDepth;
        if (framebuffer != 0) { _deleteFramebuffer(1, &framebuffer); _resolveFramebuffer = 0; }
        if (depth != 0) { _deleteRenderbuffer(1, &depth); _resolveDepth = 0; }
    }

    private int Integer(uint name)
    {
        var value = 0;
        _get(name, &value);
        return value;
    }

    private static nint Address(string name)
    {
        var address = SdlLibrary.GetProcAddress(name);
        return address != 0 ? address : throw new PlatformNotSupportedException("OpenGL:" + name);
    }
}
