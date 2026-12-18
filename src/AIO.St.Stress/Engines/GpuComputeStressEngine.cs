using System.Diagnostics;
using System.Runtime.InteropServices;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// GPU compute stress (аналог 3D/compute-теста OCCT): OpenGL 4.3 compute shader
/// (GLSL 430, SSBO) в отдельном WGL-контексте 4.3 (своё скрытое окно +
/// wglCreateContextAttribsARB; без сторонних NuGet).
/// Одна итерация — dispatch по SSBO на 1 МиБ: каждый invocation выполняет
/// тяжёлый цикл sin/cos, результат пишется в буфер. После dispatch — glFinish,
/// проверка glGetError, чтение буфера обратно и контрольная сумма (все значения
/// конечны, лежат в [0,1), сумма битов ненулевая). Метрика — итерации (dispatch)
/// в секунду -> ThroughputAvg, единица "iter/s".
/// Если вычислительный контекст/шейдер создать не удалось — обязательный
/// fallback на существующий <see cref="GpuStressEngine"/> (OpenGL-шейдер), в
/// Summary добавляется <see cref="FallbackNote"/>.
/// </summary>
public sealed class GpuComputeStressEngine : IStressEngine
{
    public const string FallbackNote = "compute недоступен — использован OpenGL-шейдер";
    public const string NotSupportedSummary = "GPU Compute test not supported on this system (OpenGL 4.3 compute unavailable)";

    private const int InvocationCount = 262144;   // floats в SSBO -> 1 МиБ
    private const int LocalSizeX = 64;
    private const int InnerIterations = 2048;

    public StressKind Kind => StressKind.GpuCompute;

    /// <summary>Диагностика причины fallback: включается переменной окружения AIO_ST_COMPUTE_DEBUG=1.</summary>
    internal static void DebugNote(string message)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("AIO_ST_COMPUTE_DEBUG") == "1")
                Console.Error.WriteLine("[gpucompute] " + message);
        }
        catch { }
    }

    public unsafe StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        StressResult? native = null;
        try { native = TryRunCompute(cfg, progress, ct); }
        catch { native = null; }
        if (native != null) return native;

        return RunFallback(cfg, progress, ct);
    }

    private unsafe StressResult? TryRunCompute(StressConfig cfg, IProgress<StressSample> progress, CancellationToken ct)
    {
        ComputeGlContext? gl = null;
        ComputeKernel? kernel = null;
        try
        {
            var initSw = Stopwatch.StartNew();
            gl = ComputeGlContext.TryCreate(out string glError);
            if (gl == null)
            {
                DebugNote("compute context unavailable: " + glError);
                return null;
            }
            DebugNote("context ok (" + initSw.ElapsedMilliseconds + " ms): " + gl.Version + " | " + gl.Renderer);

            int inner = cfg.Mode == StressMode.Extreme ? InnerIterations * 2 : InnerIterations; // Extreme: ×2 внутренних итераций
            kernel = ComputeKernel.TryCreate(gl, InvocationCount, LocalSizeX, inner, out string kernelError);
            if (kernel == null)
            {
                DebugNote("compute kernel unavailable (" + initSw.ElapsedMilliseconds + " ms): " + kernelError);
                return null;
            }
            DebugNote("kernel ok (" + initSw.ElapsedMilliseconds + " ms)");

            var samples = new List<StressSample>();
            int errors = 0;
            bool stoppedByTemp = false;
            bool checksumFailed = false;
            long iterations = 0;
            var sw = Stopwatch.StartNew();
            bool firstDispatch = true;
            TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
            double lastSampleTime = -1;
            double lastTempCheck = -10;
            double temp = 0;
            var readback = new float[InvocationCount];

            while (sw.Elapsed < duration && !ct.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;

                kernel.Dispatch(now);
                kernel.Finish();
                if (firstDispatch)
                {
                    firstDispatch = false;
                    DebugNote("first dispatch: " + sw.ElapsedMilliseconds + " ms");
                }

                uint glErr = Gl11.glGetError();
                if (glErr != Gl11.GL_NO_ERROR)
                {
                    errors++;
                    for (int i = 0; i < 16 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { }
                }

                kernel.Readback(readback);
                if (!ValidateChecksum(readback) && !checksumFailed)
                {
                    errors++;
                    checksumFailed = true;
                }
                iterations++;

                now = sw.Elapsed.TotalSeconds;
                if (now - lastTempCheck >= 2.0)
                {
                    lastTempCheck = now;
                    temp = ThermalMonitor.ReadTempC();
                }
                if (cfg.MaxTemperatureC > 0 && temp > cfg.MaxTemperatureC)
                {
                    stoppedByTemp = true;
                    break;
                }

                if (now - lastSampleTime >= 0.2)
                {
                    lastSampleTime = now;
                    var s = new StressSample
                    {
                        Seconds = now,
                        GpuLoadPct = 100.0,
                        ThroughputMbps = 0.0
                    };
                    samples.Add(s);
                    ProgressUtil.Report(progress, s);
                }
            }

            if (samples.Count == 0)
            {
                var s = new StressSample
                {
                    Seconds = sw.Elapsed.TotalSeconds,
                    GpuLoadPct = 100.0
                };
                samples.Add(s);
                ProgressUtil.Report(progress, s);
            }

            double elapsed = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            double iterationsPerSec = iterations / elapsed;
            return ResultBuilder.Build(Kind, sw.Elapsed, errors, samples, stoppedByTemp, iterationsPerSec, "iter/s",
                mode: cfg.Mode, loadType: cfg.LoadType);
        }
        finally
        {
            try { kernel?.Dispose(); } catch { }
            try { gl?.Dispose(); } catch { }
        }
    }

    /// <summary>Контрольная сумма результата compute-шейдера: все значения конечны,
    /// в диапазоне [0,1) (fract) и не вырождены в константу.</summary>
    private static bool ValidateChecksum(float[] data)
    {
        if (data == null || data.Length == 0) return false;
        long bitsSum = 0;
        int n = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float v = data[i];
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f || v > 1f) return false;
            bitsSum += BitConverter.SingleToInt32Bits(v);
            n++;
        }
        if (n != data.Length) return false;
        if (bitsSum == 0) return false; // буфер не перезаписан / всё нули
        long mixed = (bitsSum * 2654435761L) ^ (long)n;
        return mixed != 0;
    }

    private StressResult RunFallback(StressConfig cfg, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressResult result;
        try
        {
            var gpu = new GpuStressEngine(GpuStressMode.Fixed);
            result = gpu.Run(cfg, progress, ct);
        }
        catch (Exception ex)
        {
            return ResultBuilder.Build(Kind, TimeSpan.Zero, 0, new List<StressSample>(), false, 0, "",
                NotSupportedSummary + " (" + ex.Message + "); " + FallbackNote);
        }

        if (result == null)
        {
            return ResultBuilder.Build(Kind, TimeSpan.Zero, 0, new List<StressSample>(), false, 0, "",
                NotSupportedSummary + "; " + FallbackNote);
        }

        result.Kind = Kind;
        string baseSummary = result.Summary ?? "";
        if (baseSummary.StartsWith("GPU:", StringComparison.Ordinal))
            baseSummary = "GPU Compute" + baseSummary.Substring(3);
        result.Summary = string.IsNullOrWhiteSpace(baseSummary)
            ? FallbackNote
            : baseSummary + "; " + FallbackNote;
        return result;
    }

    // ---------------------------------------------------------------------
    // Compute API function pointers + shader/buffer
    // ---------------------------------------------------------------------

    private const uint GL_COMPUTE_SHADER = 0x91B9;
    private const uint GL_COMPILE_STATUS = 0x8B81;
    private const uint GL_LINK_STATUS = 0x8B82;
    private const uint GL_SHADER_STORAGE_BUFFER = 0x90D2;
    private const uint GL_DYNAMIC_DRAW = 0x88E8;
    private const uint GL_SHADER_STORAGE_BARRIER_BIT = 0x00002000;

    private const string ComputeShaderSource = """
        #version 430 core

        layout(local_size_x = 64) in;
        layout(std430, binding = 0) buffer DataBuf { float data[]; };

        uniform float uTime;
        uniform int uIter;
        uniform int uCount;

        void main()
        {
            uint idx = gl_GlobalInvocationID.x;
            if (idx >= uint(uCount)) return;
            float fx = float(idx);
            float x = fx * 0.0013 + uTime;
            float y = fx * 0.0007 - uTime;
            float acc = 0.0;
            for (int i = 0; i < uIter; i++)
            {
                x = sin(x * 1.0007 + float(i) * 0.011) * 1.7 + cos(y * 0.9991);
                y = cos(y * 1.0003 - float(i) * 0.013) * 1.3 + sin(x * 1.0011);
                acc += x * y;
            }
            data[idx] = fract(acc * 0.001);
        }
        """;

    private sealed unsafe class ComputeKernel : IDisposable
    {
        private IntPtr _pCreateShader, _pShaderSource, _pCompileShader, _pGetShaderiv;
        private IntPtr _pCreateProgram, _pAttachShader, _pLinkProgram, _pGetProgramiv;
        private IntPtr _pUseProgram, _pGetUniformLocation, _pUniform1f, _pUniform1i;
        private IntPtr _pGenBuffers, _pBindBuffer, _pBufferData, _pBindBufferBase;
        private IntPtr _pDispatchCompute, _pMemoryBarrier, _pGetBufferSubData;
        private IntPtr _pDeleteBuffers, _pDeleteProgram, _pDeleteShader;
        private IntPtr _pGetShaderInfoLog, _pGetProgramInfoLog;

        private uint _program;
        private uint _buffer;
        private uint _groups;
        private int _count;
        private int _timeLocation = -1;
        private int _iterLocation = -1;
        private int _countLocation = -1;
        private bool _disposed;

        public static ComputeKernel? TryCreate(ComputeGlContext gl, int count, int localSize, int innerIterations, out string error)
        {
            error = "";
            try
            {
                var k = new ComputeKernel
                {
                    _pCreateShader = gl.GetProc("glCreateShader"),
                    _pShaderSource = gl.GetProc("glShaderSource"),
                    _pCompileShader = gl.GetProc("glCompileShader"),
                    _pGetShaderiv = gl.GetProc("glGetShaderiv"),
                    _pCreateProgram = gl.GetProc("glCreateProgram"),
                    _pAttachShader = gl.GetProc("glAttachShader"),
                    _pLinkProgram = gl.GetProc("glLinkProgram"),
                    _pGetProgramiv = gl.GetProc("glGetProgramiv"),
                    _pUseProgram = gl.GetProc("glUseProgram"),
                    _pGetUniformLocation = gl.GetProc("glGetUniformLocation"),
                    _pUniform1f = gl.GetProc("glUniform1f"),
                    _pUniform1i = gl.GetProc("glUniform1i"),
                    _pGenBuffers = gl.GetProc("glGenBuffers"),
                    _pBindBuffer = gl.GetProc("glBindBuffer"),
                    _pBufferData = gl.GetProc("glBufferData"),
                    _pBindBufferBase = gl.GetProc("glBindBufferBase"),
                    _pDispatchCompute = gl.GetProc("glDispatchCompute"),
                    _pMemoryBarrier = gl.GetProc("glMemoryBarrier"),
                    _pGetBufferSubData = gl.GetProc("glGetBufferSubData"),
                    _pDeleteBuffers = gl.GetProc("glDeleteBuffers"),
                    _pDeleteProgram = gl.GetProc("glDeleteProgram"),
                    _pDeleteShader = gl.GetProc("glDeleteShader"),
                    _pGetShaderInfoLog = gl.GetProc("glGetShaderInfoLog"),
                    _pGetProgramInfoLog = gl.GetProc("glGetProgramInfoLog"),
                };

                if (k._pCreateShader == IntPtr.Zero || k._pShaderSource == IntPtr.Zero
                    || k._pCompileShader == IntPtr.Zero || k._pGetShaderiv == IntPtr.Zero
                    || k._pCreateProgram == IntPtr.Zero || k._pAttachShader == IntPtr.Zero
                    || k._pLinkProgram == IntPtr.Zero || k._pGetProgramiv == IntPtr.Zero
                    || k._pUseProgram == IntPtr.Zero || k._pGetUniformLocation == IntPtr.Zero
                    || k._pUniform1f == IntPtr.Zero || k._pUniform1i == IntPtr.Zero
                    || k._pGenBuffers == IntPtr.Zero || k._pBindBuffer == IntPtr.Zero
                    || k._pBufferData == IntPtr.Zero || k._pBindBufferBase == IntPtr.Zero
                    || k._pDispatchCompute == IntPtr.Zero || k._pMemoryBarrier == IntPtr.Zero
                    || k._pGetBufferSubData == IntPtr.Zero || k._pDeleteBuffers == IntPtr.Zero
                    || k._pDeleteProgram == IntPtr.Zero || k._pDeleteShader == IntPtr.Zero)
                {
                    error = "required GL compute entry points missing";
                    return null;
                }

                if (!k.Build(count, localSize, innerIterations, out error))
                {
                    k.Dispose();
                    return null;
                }
                return k;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                try { for (int i = 0; i < 16 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { } } catch { }
                return null;
            }
        }

        private string ShaderInfoLog(uint shader)
        {
            try
            {
                if (_pGetShaderInfoLog == IntPtr.Zero) return "";
                byte* buf = stackalloc byte[512];
                int len = 0;
                ((delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)_pGetShaderInfoLog)(shader, 512, &len, buf);
                return Marshal.PtrToStringAnsi((IntPtr)buf) ?? "";
            }
            catch { return ""; }
        }

        private string ProgramInfoLog(uint program)
        {
            try
            {
                if (_pGetProgramInfoLog == IntPtr.Zero) return "";
                byte* buf = stackalloc byte[512];
                int len = 0;
                ((delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)_pGetProgramInfoLog)(program, 512, &len, buf);
                return Marshal.PtrToStringAnsi((IntPtr)buf) ?? "";
            }
            catch { return ""; }
        }

        private int FindUniform(string name)
        {
            IntPtr ptr = Marshal.StringToHGlobalAnsi(name);
            try
            {
                return ((delegate* unmanaged[Stdcall]<uint, IntPtr, int>)_pGetUniformLocation)(_program, ptr);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        private bool Build(int count, int localSize, int innerIterations, out string error)
        {
            error = "";
            _count = count;
            _groups = (uint)((count + localSize - 1) / localSize);

            uint shader = ((delegate* unmanaged[Stdcall]<uint, uint>)_pCreateShader)(GL_COMPUTE_SHADER);
            if (shader == 0)
            {
                error = "glCreateShader returned 0";
                return false;
            }

            IntPtr src = Marshal.StringToHGlobalAnsi(ComputeShaderSource);
            try
            {
                IntPtr* arr = stackalloc IntPtr[1];
                arr[0] = src;
                ((delegate* unmanaged[Stdcall]<uint, int, IntPtr*, int*, void>)_pShaderSource)(shader, 1, arr, null);
            }
            finally
            {
                Marshal.FreeHGlobal(src);
            }

            ((delegate* unmanaged[Stdcall]<uint, void>)_pCompileShader)(shader);
            int status = 0;
            ((delegate* unmanaged[Stdcall]<uint, uint, int*, void>)_pGetShaderiv)(shader, GL_COMPILE_STATUS, &status);
            if (status == 0)
            {
                error = "shader compile failed: " + ShaderInfoLog(shader);
                ((delegate* unmanaged[Stdcall]<uint, void>)_pDeleteShader)(shader);
                return false;
            }

            uint prog = ((delegate* unmanaged[Stdcall]<uint>)_pCreateProgram)();
            if (prog == 0)
            {
                error = "glCreateProgram returned 0";
                ((delegate* unmanaged[Stdcall]<uint, void>)_pDeleteShader)(shader);
                return false;
            }
            ((delegate* unmanaged[Stdcall]<uint, uint, void>)_pAttachShader)(prog, shader);
            ((delegate* unmanaged[Stdcall]<uint, void>)_pLinkProgram)(prog);
            int linked = 0;
            ((delegate* unmanaged[Stdcall]<uint, uint, int*, void>)_pGetProgramiv)(prog, GL_LINK_STATUS, &linked);
            ((delegate* unmanaged[Stdcall]<uint, void>)_pDeleteShader)(shader);
            if (linked == 0)
            {
                error = "program link failed: " + ProgramInfoLog(prog);
                ((delegate* unmanaged[Stdcall]<uint, void>)_pDeleteProgram)(prog);
                return false;
            }

            _program = prog;
            ((delegate* unmanaged[Stdcall]<uint, void>)_pUseProgram)(prog);
            _timeLocation = FindUniform("uTime");
            _iterLocation = FindUniform("uIter");
            _countLocation = FindUniform("uCount");
            if (_timeLocation < 0 || _iterLocation < 0 || _countLocation < 0)
            {
                error = "uniforms not found (uTime/uIter/uCount)";
                return false;
            }

            ((delegate* unmanaged[Stdcall]<int, int, void>)_pUniform1i)(_countLocation, count);
            ((delegate* unmanaged[Stdcall]<int, int, void>)_pUniform1i)(_iterLocation, innerIterations);
            ((delegate* unmanaged[Stdcall]<int, float, void>)_pUniform1f)(_timeLocation, 0f);

            uint buf = 0;
            ((delegate* unmanaged[Stdcall]<int, uint*, void>)_pGenBuffers)(1, &buf);
            if (buf == 0)
            {
                error = "glGenBuffers returned 0";
                return false;
            }
            _buffer = buf;

            ((delegate* unmanaged[Stdcall]<uint, uint, void>)_pBindBuffer)(GL_SHADER_STORAGE_BUFFER, buf);
            ((delegate* unmanaged[Stdcall]<uint, IntPtr, void*, uint, void>)_pBufferData)(
                GL_SHADER_STORAGE_BUFFER, (IntPtr)((long)count * sizeof(float)), null, GL_DYNAMIC_DRAW);
            ((delegate* unmanaged[Stdcall]<uint, uint, uint, void>)_pBindBufferBase)(GL_SHADER_STORAGE_BUFFER, 0, buf);

            for (int i = 0; i < 16 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { }
            return true;
        }

        public void Dispatch(double timeSeconds)
        {
            ((delegate* unmanaged[Stdcall]<int, float, void>)_pUniform1f)(_timeLocation, (float)timeSeconds);
            ((delegate* unmanaged[Stdcall]<uint, uint, uint, void>)_pDispatchCompute)(_groups, 1, 1);
            ((delegate* unmanaged[Stdcall]<uint, void>)_pMemoryBarrier)(GL_SHADER_STORAGE_BARRIER_BIT);
        }

        public void Finish()
        {
            Gl11.glFinish();
        }

        public void Readback(float[] dest)
        {
            fixed (float* p = dest)
            {
                ((delegate* unmanaged[Stdcall]<uint, uint, void>)_pBindBuffer)(GL_SHADER_STORAGE_BUFFER, _buffer);
                ((delegate* unmanaged[Stdcall]<uint, IntPtr, IntPtr, void*, void>)_pGetBufferSubData)(
                    GL_SHADER_STORAGE_BUFFER, IntPtr.Zero, (IntPtr)((long)_count * sizeof(float)), p);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_buffer != 0)
                {
                    uint buf = _buffer;
                    ((delegate* unmanaged[Stdcall]<int, uint*, void>)_pDeleteBuffers)(1, &buf);
                }
            }
            catch { }
            try
            {
                if (_program != 0)
                    ((delegate* unmanaged[Stdcall]<uint, void>)_pDeleteProgram)(_program);
            }
            catch { }
            _buffer = 0;
            _program = 0;
        }
    }

    // ---------------------------------------------------------------------
    // Отдельный WGL-контекст OpenGL 4.3 (wglCreateContextAttribsARB)
    // ---------------------------------------------------------------------

    private sealed unsafe class ComputeGlContext : IDisposable
    {
        private const string WindowClassName = "AioStComputeHiddenWindow";
        private const uint WS_POPUP = 0x80000000;
        private const uint PFD_DRAW_TO_WINDOW = 0x00000004;
        private const uint PFD_SUPPORT_OPENGL = 0x00000020;
        private const uint PFD_DOUBLEBUFFER = 0x00000001;
        private const int ERROR_CLASS_ALREADY_EXISTS = 1410;
        private const int WGL_CONTEXT_MAJOR_VERSION_ARB = 0x2091;
        private const int WGL_CONTEXT_MINOR_VERSION_ARB = 0x2092;
        private const int WGL_CONTEXT_PROFILE_MASK_ARB = 0x9126;
        private const int WGL_CONTEXT_CORE_PROFILE_BIT_ARB = 0x00000001;
        private const int WGL_CONTEXT_COMPATIBILITY_PROFILE_BIT_ARB = 0x00000002;

        private static readonly object ClassLock = new();
        private static bool _classRegistered;
        private static WndProcDelegate? _wndProc;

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

        private ComputeGlContext() { }

        public static ComputeGlContext? TryCreate(out string error)
        {
            error = "";
            ComputeGlContext? ctx = null;
            try
            {
                if (!OperatingSystem.IsWindows())
                {
                    error = "not running on Windows";
                    return null;
                }
                ctx = new ComputeGlContext();
                if (!ctx.Init(out error))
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

        public IntPtr GetProc(string name) => ResolveGlProc(name);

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

        private bool Init(out string error)
        {
            error = "";
            if (!EnsureWindowClass(out error)) return false;
            if (_hInstance == IntPtr.Zero) _hInstance = GetModuleHandleW(null);

            Hwnd = CreateWindowExW(0, WindowClassName, "AIO-ST compute", WS_POPUP,
                0, 0, 64, 64, IntPtr.Zero, IntPtr.Zero, _hInstance, IntPtr.Zero);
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
                iPixelType = 0,
                cColorBits = 32,
                cDepthBits = 24,
                iLayerType = 0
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

            // Легаси-контекст нужен только чтобы получить wglCreateContextAttribsARB.
            IntPtr legacy = wglCreateContext(Hdc);
            if (legacy == IntPtr.Zero)
            {
                error = "wglCreateContext failed (" + Marshal.GetLastWin32Error() + ")";
                return false;
            }
            if (!wglMakeCurrent(Hdc, legacy))
            {
                wglDeleteContext(legacy);
                error = "wglMakeCurrent failed (" + Marshal.GetLastWin32Error() + ")";
                return false;
            }

            IntPtr pCreateAttribs = IntPtr.Zero;
            try { pCreateAttribs = wglGetProcAddress("wglCreateContextAttribsARB"); } catch { }
            DebugNote("legacy: " + ReadGlString(Gl11.GL_VERSION) + " | " + ReadGlString(Gl11.GL_RENDERER)
                      + " | attribs proc=" + pCreateAttribs.ToString("X"));
            if (IsBadProc(pCreateAttribs))
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(legacy);
                error = "wglCreateContextAttribsARB unavailable";
                return false;
            }

            // HGLRC wglCreateContextAttribsARB(HDC hDC, HGLRC hShareContext, const int *attribList)
            var createAttribs = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int*, IntPtr>)pCreateAttribs;
            int[] coreAttribs =
            {
                WGL_CONTEXT_MAJOR_VERSION_ARB, 4,
                WGL_CONTEXT_MINOR_VERSION_ARB, 3,
                WGL_CONTEXT_PROFILE_MASK_ARB, WGL_CONTEXT_CORE_PROFILE_BIT_ARB,
                0
            };
            int[] compatAttribs =
            {
                WGL_CONTEXT_MAJOR_VERSION_ARB, 4,
                WGL_CONTEXT_MINOR_VERSION_ARB, 3,
                WGL_CONTEXT_PROFILE_MASK_ARB, WGL_CONTEXT_COMPATIBILITY_PROFILE_BIT_ARB,
                0
            };

            IntPtr modern = IntPtr.Zero;
            fixed (int* a = coreAttribs) { modern = createAttribs(Hdc, IntPtr.Zero, a); }
            int coreErr = Marshal.GetLastWin32Error();
            DebugNote("core 4.3 -> " + modern.ToString("X") + " err=" + coreErr);
            if (modern == IntPtr.Zero)
            {
                fixed (int* a = compatAttribs) { modern = createAttribs(Hdc, IntPtr.Zero, a); }
                DebugNote("compat 4.3 -> " + modern.ToString("X") + " err=" + Marshal.GetLastWin32Error());
            }
            if (modern == IntPtr.Zero)
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(legacy);
                error = "wglCreateContextAttribsARB(4.3) failed";
                return false;
            }
            if (!wglMakeCurrent(Hdc, modern))
            {
                wglDeleteContext(modern);
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(legacy);
                error = "wglMakeCurrent(4.3) failed";
                return false;
            }
            Hglrc = modern;
            wglDeleteContext(legacy);

            Version = ReadGlString(Gl11.GL_VERSION);
            Renderer = ReadGlString(Gl11.GL_RENDERER);
            Vendor = ReadGlString(Gl11.GL_VENDOR);

            if (Renderer.Contains("GDI Generic", StringComparison.OrdinalIgnoreCase)
                || Renderer.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase))
            {
                error = "software renderer (" + Renderer + ")";
                return false;
            }
            if (!IsAtLeast43(Version))
            {
                error = "OpenGL " + Version + " < 4.3";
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

        private static bool IsAtLeast43(string version)
        {
            if (string.IsNullOrEmpty(version)) return false;
            string[] tokens = version.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return false;
            string[] nums = tokens[0].Split('.');
            if (nums.Length < 2) return false;
            if (!int.TryParse(nums[0], out int major)) return false;
            if (!int.TryParse(nums[1], out int minor)) return false;
            return major > 4 || (major == 4 && minor >= 3);
        }

        private static IntPtr ResolveGlProc(string name)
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
}
