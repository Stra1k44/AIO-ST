using System.Runtime.InteropServices;
using System.Text;

namespace AIO.St.Stress.Support;

/// <summary>
/// Opengl32.dll exports (OpenGL 1.1) used by the GPU/VRAM stress engines.
/// </summary>
internal static unsafe class Gl11
{
    public const uint GL_QUADS = 0x0007;
    public const uint GL_TRIANGLES = 0x0004;
    public const uint GL_TRIANGLE_STRIP = 0x0005;

    public const uint GL_BLEND = 0x0BE2;
    public const uint GL_DEPTH_TEST = 0x0B71;
    public const uint GL_TEXTURE_2D = 0x0DE1;

    public const uint GL_ONE = 1;
    public const uint GL_SRC_ALPHA = 0x0302;

    public const uint GL_COLOR_BUFFER_BIT = 0x00004000;

    public const uint GL_VENDOR = 0x1F00;
    public const uint GL_RENDERER = 0x1F01;
    public const uint GL_VERSION = 0x1F02;

    public const uint GL_ARRAY_BUFFER = 0x8892;
    public const uint GL_STATIC_DRAW = 0x88E4;
    public const uint GL_DYNAMIC_DRAW = 0x88E8;

    public const uint GL_RGBA = 0x1908;
    public const uint GL_UNSIGNED_BYTE = 0x1401;

    public const uint GL_NO_ERROR = 0;

    [DllImport("opengl32.dll", EntryPoint = "glGetString")]
    public static extern IntPtr glGetString(uint name);

    [DllImport("opengl32.dll", EntryPoint = "glGetError")]
    public static extern uint glGetError();

    [DllImport("opengl32.dll", EntryPoint = "glViewport")]
    public static extern void glViewport(int x, int y, int width, int height);

    [DllImport("opengl32.dll", EntryPoint = "glClearColor")]
    public static extern void glClearColor(float r, float g, float b, float a);

    [DllImport("opengl32.dll", EntryPoint = "glClear")]
    public static extern void glClear(uint mask);

    [DllImport("opengl32.dll", EntryPoint = "glBegin")]
    public static extern void glBegin(uint mode);

    [DllImport("opengl32.dll", EntryPoint = "glEnd")]
    public static extern void glEnd();

    [DllImport("opengl32.dll", EntryPoint = "glVertex2f")]
    public static extern void glVertex2f(float x, float y);

    [DllImport("opengl32.dll", EntryPoint = "glColor4f")]
    public static extern void glColor4f(float r, float g, float b, float a);

    [DllImport("opengl32.dll", EntryPoint = "glFinish")]
    public static extern void glFinish();

    [DllImport("opengl32.dll", EntryPoint = "glFlush")]
    public static extern void glFlush();

    [DllImport("opengl32.dll", EntryPoint = "glEnable")]
    public static extern void glEnable(uint cap);

    [DllImport("opengl32.dll", EntryPoint = "glDisable")]
    public static extern void glDisable(uint cap);

    [DllImport("opengl32.dll", EntryPoint = "glBlendFunc")]
    public static extern void glBlendFunc(uint sfactor, uint dfactor);

    [DllImport("opengl32.dll", EntryPoint = "glGenTextures")]
    public static extern void glGenTextures(int n, uint* textures);

    [DllImport("opengl32.dll", EntryPoint = "glBindTexture")]
    public static extern void glBindTexture(uint target, uint texture);

    [DllImport("opengl32.dll", EntryPoint = "glDeleteTextures")]
    public static extern void glDeleteTextures(int n, uint* textures);

    [DllImport("opengl32.dll", EntryPoint = "glTexImage2D")]
    public static extern void glTexImage2D(uint target, int level, int internalformat, int width, int height,
        int border, uint format, uint type, void* pixels);

    [DllImport("opengl32.dll", EntryPoint = "glTexSubImage2D")]
    public static extern void glTexSubImage2D(uint target, int level, int xoffset, int yoffset, int width,
        int height, uint format, uint type, void* pixels);

    [DllImport("opengl32.dll", EntryPoint = "glGetIntegerv")]
    public static extern void glGetIntegerv(uint pname, int* data);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PixelFormatDescriptor
{
    public ushort nSize;
    public ushort nVersion;
    public uint dwFlags;
    public byte iPixelType;
    public byte cColorBits;
    public byte cRedBits;
    public byte cRedShift;
    public byte cGreenBits;
    public byte cGreenShift;
    public byte cBlueBits;
    public byte cBlueShift;
    public byte cAlphaBits;
    public byte cAlphaShift;
    public byte cAccumBits;
    public byte cAccumRedBits;
    public byte cAccumGreenBits;
    public byte cAccumBlueBits;
    public byte cAccumAlphaBits;
    public byte cDepthBits;
    public byte cStencilBits;
    public byte cAuxBuffers;
    public byte iLayerType;
    public byte bReserved;
    public uint dwLayerMask;
    public uint dwVisibleMask;
    public uint dwDamageMask;
}

/// <summary>
/// Hidden Win32 window with a WGL OpenGL context (P/Invoke only, no third-party libs).
/// Create and dispose on the same thread. Falls back gracefully (null) when a context
/// cannot be created (e.g. non-interactive session / no GL driver).
/// </summary>
internal sealed class GlContext : IDisposable
{
    private const string WindowClassName = "AioStHiddenGlWindow";
    private const uint WS_POPUP = 0x80000000;
    private const uint PFD_DRAW_TO_WINDOW = 0x00000004;
    private const uint PFD_SUPPORT_OPENGL = 0x00000020;
    private const uint PFD_DOUBLEBUFFER = 0x00000001;
    private const int ERROR_CLASS_ALREADY_EXISTS = 1410;

    private static readonly object ClassLock = new();
    private static bool _classRegistered;
    private static WndProcDelegate? _wndProc; // kept alive for the lifetime of the process

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
        IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int ChoosePixelFormat(IntPtr hdc, ref PixelFormatDescriptor pfd);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetPixelFormat(IntPtr hdc, int format, ref PixelFormatDescriptor pfd);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool SwapBuffers(IntPtr hdc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern IntPtr wglCreateContext(IntPtr hdc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern bool wglDeleteContext(IntPtr hglrc);

    [DllImport("opengl32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr wglGetProcAddress(string lpszProc);

    private IntPtr _hInstance;

    public IntPtr Hwnd { get; private set; }
    public IntPtr Hdc { get; private set; }
    public IntPtr Hglrc { get; private set; }
    public string Vendor { get; private set; } = "";
    public string Renderer { get; private set; } = "";
    public string Version { get; private set; } = "";
    public bool IsSoftware => Renderer.Contains("GDI Generic", StringComparison.OrdinalIgnoreCase)
                              || Renderer.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase);

    private GlContext() { }

    public static GlContext? TryCreate(int width, int height, out string error)
    {
        error = "";
        GlContext? ctx = null;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                error = "not running on Windows";
                return null;
            }
            ctx = new GlContext();
            if (!ctx.Init(Math.Max(1, width), Math.Max(1, height), out error))
            {
                ctx.Dispose();
                return null;
            }
            return ctx;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            try { ctx?.Dispose(); } catch { }
            return null;
        }
    }

    private bool EnsureWindowClass(out string error)
    {
        error = "";
        try
        {
            lock (ClassLock)
            {
                if (_classRegistered) return true;
                _hInstance = GetModuleHandleW(null);
                _wndProc = DefWindowProcW;
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    style = 0,
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                    hInstance = _hInstance,
                    lpszClassName = WindowClassName
                };
                ushort atom = RegisterClassExW(ref wc);
                if (atom == 0)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != ERROR_CLASS_ALREADY_EXISTS)
                    {
                        error = "RegisterClassEx failed (" + err + ")";
                        return false;
                    }
                }
                _classRegistered = true;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private bool Init(int width, int height, out string error)
    {
        error = "";
        if (!EnsureWindowClass(out error)) return false;
        if (_hInstance == IntPtr.Zero) _hInstance = GetModuleHandleW(null);

        Hwnd = CreateWindowExW(0, WindowClassName, "AIO-ST hidden GL", WS_POPUP,
            0, 0, width, height, IntPtr.Zero, IntPtr.Zero, _hInstance, IntPtr.Zero);
        if (Hwnd == IntPtr.Zero)
        {
            error = "CreateWindowEx failed (" + Marshal.GetLastWin32Error() + ")";
            return false;
        }

        Hdc = GetDC(Hwnd);
        if (Hdc == IntPtr.Zero)
        {
            error = "GetDC failed";
            return false;
        }

        var pfd = new PixelFormatDescriptor
        {
            nSize = (ushort)Marshal.SizeOf<PixelFormatDescriptor>(),
            nVersion = 1,
            dwFlags = PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER,
            iPixelType = 0, // PFD_TYPE_RGBA
            cColorBits = 32,
            cDepthBits = 24,
            iLayerType = 0 // PFD_MAIN_PLANE
        };

        int format = ChoosePixelFormat(Hdc, ref pfd);
        if (format == 0)
        {
            error = "ChoosePixelFormat failed (" + Marshal.GetLastWin32Error() + ")";
            return false;
        }
        if (!SetPixelFormat(Hdc, format, ref pfd))
        {
            error = "SetPixelFormat failed (" + Marshal.GetLastWin32Error() + ")";
            return false;
        }

        Hglrc = wglCreateContext(Hdc);
        if (Hglrc == IntPtr.Zero)
        {
            error = "wglCreateContext failed (" + Marshal.GetLastWin32Error() + ")";
            return false;
        }
        if (!wglMakeCurrent(Hdc, Hglrc))
        {
            error = "wglMakeCurrent failed (" + Marshal.GetLastWin32Error() + ")";
            Hglrc = IntPtr.Zero;
            return false;
        }

        Vendor = ReadGlString(Gl11.GL_VENDOR);
        Renderer = ReadGlString(Gl11.GL_RENDERER);
        Version = ReadGlString(Gl11.GL_VERSION);
        if (string.IsNullOrEmpty(Version))
        {
            error = "OpenGL context is not active";
            return false;
        }
        return true;
    }

    private static string ReadGlString(uint name)
    {
        try
        {
            IntPtr p = Gl11.glGetString(name);
            if (p == IntPtr.Zero) return "";
            return Marshal.PtrToStringAnsi(p) ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>
    /// Resolves a GL entry point: wglGetProcAddress first, then opengl32.dll exports.
    /// Returns IntPtr.Zero when unavailable.
    /// </summary>
    public IntPtr GetProc(string name)
    {
        IntPtr p = IntPtr.Zero;
        try { p = wglGetProcAddress(name); } catch { }
        if (IsBadProc(p))
        {
            p = IntPtr.Zero;
            try
            {
                IntPtr lib = GetModuleHandleW("opengl32.dll");
                if (lib != IntPtr.Zero) p = GetProcAddress(lib, name);
            }
            catch { }
        }
        return IsBadProc(p) ? IntPtr.Zero : p;
    }

    private static bool IsBadProc(IntPtr p)
    {
        long v = p.ToInt64();
        return v == 0 || v == 1 || v == 2 || v == 3 || v == -1;
    }

    public void Swap()
    {
        try { SwapBuffers(Hdc); } catch { }
    }

    public void Dispose()
    {
        try
        {
            if (Hglrc != IntPtr.Zero)
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(Hglrc);
            }
        }
        catch { }
        finally { Hglrc = IntPtr.Zero; }

        try
        {
            if (Hdc != IntPtr.Zero && Hwnd != IntPtr.Zero) ReleaseDC(Hwnd, Hdc);
        }
        catch { }
        finally { Hdc = IntPtr.Zero; }

        try
        {
            if (Hwnd != IntPtr.Zero) DestroyWindow(Hwnd);
        }
        catch { }
        finally { Hwnd = IntPtr.Zero; }
    }
}
