using System.Diagnostics;
using System.Runtime.InteropServices;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// GPU stress via OpenGL (P/Invoke): hidden Win32 window + WGL context, a heavy
/// GLSL 1.20 fragment shader (sin/cos loop) on a full-screen quad every frame.
/// If shaders are unavailable, falls back to a multi-pass immediate-mode
/// (glBegin/glEnd) blender. When no GL context can be created (headless/SSH),
/// returns a graceful result with Errors=0 and no exception.
/// </summary>
public sealed class GpuStressEngine : IStressEngine
{
    public const string NotSupportedSummary = "GPU test not supported on this system (OpenGL context unavailable)";

    private const int WindowSize = 1024;
    private const uint GL_FRAGMENT_SHADER = 0x8B30;
    private const uint GL_VERTEX_SHADER = 0x8B31;
    private const uint GL_COMPILE_STATUS = 0x8B81;
    private const uint GL_LINK_STATUS = 0x8B82;

    public StressKind Kind => StressKind.Gpu;

    public static bool IsAvailable => true;

    private const string VertexShaderSource = """
        #version 120
        void main()
        {
            gl_Position = gl_Vertex;
        }
        """;

    private const string FragmentShaderSource = """
        #version 120
        uniform float uTime;
        void main()
        {
            float x = gl_FragCoord.x * 0.013 + uTime;
            float y = gl_FragCoord.y * 0.011 - uTime;
            float acc = 0.0;
            for (int i = 0; i < 96; i++)
            {
                x = sin(x * 1.0007 + float(i) * 0.011) * 1.7 + cos(y * 0.9991);
                y = cos(y * 1.0003 - float(i) * 0.013) * 1.3 + sin(x * 1.0011);
                acc += x * y;
            }
            float v = fract(acc * 0.001);
            gl_FragColor = vec4(v, v * 0.5, 1.0 - v, 1.0);
        }
        """;

    public unsafe StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        bool stoppedByTemp = false;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        GlContext? gl = null;
        ShaderProgram? shader = null;
        long frames = 0;

        try
        {
            gl = GlContext.TryCreate(WindowSize, WindowSize, out _);
            if (gl == null)
            {
                return ResultBuilder.Build(StressKind.Gpu, sw.Elapsed, 0, samples, false, 0, "",
                    NotSupportedSummary);
            }

            shader = ShaderProgram.TryCreate(gl);
            bool useShader = shader != null;
            int passes = gl.IsSoftware ? 4 : 32;
            double lastSampleTime = 0;
            double lastTempCheck = -10;
            double temp = 0;

            Gl11.glViewport(0, 0, WindowSize, WindowSize);
            Gl11.glDisable(Gl11.GL_DEPTH_TEST);
            Gl11.glEnable(Gl11.GL_BLEND);
            Gl11.glBlendFunc(Gl11.GL_SRC_ALPHA, Gl11.GL_ONE);
            Gl11.glClearColor(0f, 0f, 0f, 1f);
            for (int i = 0; i < 32 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { }

            while (sw.Elapsed < duration && !ct.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;

                if (useShader)
                {
                    shader!.Use(now);
                    Gl11.glClear(Gl11.GL_COLOR_BUFFER_BIT);
                    Gl11.glBegin(Gl11.GL_QUADS);
                    Gl11.glVertex2f(-1f, -1f);
                    Gl11.glVertex2f(1f, -1f);
                    Gl11.glVertex2f(1f, 1f);
                    Gl11.glVertex2f(-1f, 1f);
                    Gl11.glEnd();
                }
                else
                {
                    Gl11.glClear(Gl11.GL_COLOR_BUFFER_BIT);
                    for (int pass = 0; pass < passes && !ct.IsCancellationRequested; pass++)
                    {
                        float o = (pass - passes * 0.5f) * 0.04f;
                        float c = (pass % 5) * 0.07f;
                        Gl11.glColor4f(0.15f + c, 0.55f - c, 1.0f - c * 2f, 0.09f);
                        Gl11.glBegin(Gl11.GL_QUADS);
                        Gl11.glVertex2f(-1f + o, -1f - o);
                        Gl11.glVertex2f(1f + o, -1f + o);
                        Gl11.glVertex2f(1f - o, 1f + o);
                        Gl11.glVertex2f(-1f - o, 1f - o);
                        Gl11.glEnd();
                    }
                }

                Gl11.glFinish();
                gl.Swap();
                frames++;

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
                    uint glErr = Gl11.glGetError();
                    if (glErr != Gl11.GL_NO_ERROR)
                    {
                        errors++;
                        for (int i = 0; i < 16 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { }
                    }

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
        }
        catch
        {
            errors++;
        }
        finally
        {
            try { shader?.Dispose(); } catch { }
            try { gl?.Dispose(); } catch { }
        }

        double elapsed = Math.Max(0.001, sw.Elapsed.TotalSeconds);
        double avgFps = frames / elapsed;

        return ResultBuilder.Build(StressKind.Gpu, sw.Elapsed, errors, samples, stoppedByTemp, avgFps, "fps");
    }

    private sealed unsafe class ShaderProgram : IDisposable
    {
        private readonly delegate* unmanaged[Stdcall]<uint, uint> _createShader;
        private readonly delegate* unmanaged[Stdcall]<uint, int, IntPtr*, int*, void> _shaderSource;
        private readonly delegate* unmanaged[Stdcall]<uint, void> _compileShader;
        private readonly delegate* unmanaged[Stdcall]<uint, uint, int*, void> _getShaderiv;
        private readonly delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void> _getShaderInfoLog;
        private readonly delegate* unmanaged[Stdcall]<uint> _createProgram;
        private readonly delegate* unmanaged[Stdcall]<uint, uint, void> _attachShader;
        private readonly delegate* unmanaged[Stdcall]<uint, void> _linkProgram;
        private readonly delegate* unmanaged[Stdcall]<uint, uint, int*, void> _getProgramiv;
        private readonly delegate* unmanaged[Stdcall]<uint, void> _useProgram;
        private readonly delegate* unmanaged[Stdcall]<uint, IntPtr, int> _getUniformLocation;
        private readonly delegate* unmanaged[Stdcall]<int, float, void> _uniform1f;
        private readonly delegate* unmanaged[Stdcall]<uint, void> _deleteShader;
        private readonly delegate* unmanaged[Stdcall]<uint, void> _deleteProgram;

        private uint _program;
        private int _timeLocation = -1;
        private bool _disposed;

        private ShaderProgram(
            delegate* unmanaged[Stdcall]<uint, uint> createShader,
            delegate* unmanaged[Stdcall]<uint, int, IntPtr*, int*, void> shaderSource,
            delegate* unmanaged[Stdcall]<uint, void> compileShader,
            delegate* unmanaged[Stdcall]<uint, uint, int*, void> getShaderiv,
            delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void> getShaderInfoLog,
            delegate* unmanaged[Stdcall]<uint> createProgram,
            delegate* unmanaged[Stdcall]<uint, uint, void> attachShader,
            delegate* unmanaged[Stdcall]<uint, void> linkProgram,
            delegate* unmanaged[Stdcall]<uint, uint, int*, void> getProgramiv,
            delegate* unmanaged[Stdcall]<uint, void> useProgram,
            delegate* unmanaged[Stdcall]<uint, IntPtr, int> getUniformLocation,
            delegate* unmanaged[Stdcall]<int, float, void> uniform1f,
            delegate* unmanaged[Stdcall]<uint, void> deleteShader,
            delegate* unmanaged[Stdcall]<uint, void> deleteProgram)
        {
            _createShader = createShader;
            _shaderSource = shaderSource;
            _compileShader = compileShader;
            _getShaderiv = getShaderiv;
            _getShaderInfoLog = getShaderInfoLog;
            _createProgram = createProgram;
            _attachShader = attachShader;
            _linkProgram = linkProgram;
            _getProgramiv = getProgramiv;
            _useProgram = useProgram;
            _getUniformLocation = getUniformLocation;
            _uniform1f = uniform1f;
            _deleteShader = deleteShader;
            _deleteProgram = deleteProgram;
        }

        public static ShaderProgram? TryCreate(GlContext gl)
        {
            try
            {
                IntPtr pCreateShader = gl.GetProc("glCreateShader");
                IntPtr pShaderSource = gl.GetProc("glShaderSource");
                IntPtr pCompileShader = gl.GetProc("glCompileShader");
                IntPtr pGetShaderiv = gl.GetProc("glGetShaderiv");
                IntPtr pGetShaderInfoLog = gl.GetProc("glGetShaderInfoLog");
                IntPtr pCreateProgram = gl.GetProc("glCreateProgram");
                IntPtr pAttachShader = gl.GetProc("glAttachShader");
                IntPtr pLinkProgram = gl.GetProc("glLinkProgram");
                IntPtr pGetProgramiv = gl.GetProc("glGetProgramiv");
                IntPtr pUseProgram = gl.GetProc("glUseProgram");
                IntPtr pGetUniformLocation = gl.GetProc("glGetUniformLocation");
                IntPtr pUniform1f = gl.GetProc("glUniform1f");
                IntPtr pDeleteShader = gl.GetProc("glDeleteShader");
                IntPtr pDeleteProgram = gl.GetProc("glDeleteProgram");

                if (pCreateShader == IntPtr.Zero || pShaderSource == IntPtr.Zero
                    || pCompileShader == IntPtr.Zero || pGetShaderiv == IntPtr.Zero
                    || pGetShaderInfoLog == IntPtr.Zero || pCreateProgram == IntPtr.Zero
                    || pAttachShader == IntPtr.Zero || pLinkProgram == IntPtr.Zero
                    || pGetProgramiv == IntPtr.Zero || pUseProgram == IntPtr.Zero
                    || pGetUniformLocation == IntPtr.Zero || pUniform1f == IntPtr.Zero
                    || pDeleteShader == IntPtr.Zero || pDeleteProgram == IntPtr.Zero)
                {
                    return null;
                }

                var api = new ShaderProgram(
                    (delegate* unmanaged[Stdcall]<uint, uint>)pCreateShader,
                    (delegate* unmanaged[Stdcall]<uint, int, IntPtr*, int*, void>)pShaderSource,
                    (delegate* unmanaged[Stdcall]<uint, void>)pCompileShader,
                    (delegate* unmanaged[Stdcall]<uint, uint, int*, void>)pGetShaderiv,
                    (delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)pGetShaderInfoLog,
                    (delegate* unmanaged[Stdcall]<uint>)pCreateProgram,
                    (delegate* unmanaged[Stdcall]<uint, uint, void>)pAttachShader,
                    (delegate* unmanaged[Stdcall]<uint, void>)pLinkProgram,
                    (delegate* unmanaged[Stdcall]<uint, uint, int*, void>)pGetProgramiv,
                    (delegate* unmanaged[Stdcall]<uint, void>)pUseProgram,
                    (delegate* unmanaged[Stdcall]<uint, IntPtr, int>)pGetUniformLocation,
                    (delegate* unmanaged[Stdcall]<int, float, void>)pUniform1f,
                    (delegate* unmanaged[Stdcall]<uint, void>)pDeleteShader,
                    (delegate* unmanaged[Stdcall]<uint, void>)pDeleteProgram);

                if (api.Build()) return api;
                api.Dispose();
                return null;
            }
            catch
            {
                try { for (int i = 0; i < 16 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { } } catch { }
                return null;
            }
        }

        private uint Compile(uint type, string source, out bool ok)
        {
            ok = false;
            uint sh = _createShader(type);
            if (sh == 0) return 0;
            IntPtr src = Marshal.StringToHGlobalAnsi(source);
            try
            {
                IntPtr* arr = stackalloc IntPtr[1];
                arr[0] = src;
                _shaderSource(sh, 1, arr, null);
            }
            finally
            {
                Marshal.FreeHGlobal(src);
            }
            _compileShader(sh);
            int status = 0;
            _getShaderiv(sh, GL_COMPILE_STATUS, &status);
            if (status == 0)
            {
                // consume info log, keep shader for caller deletion
                byte* log = stackalloc byte[256];
                int len = 0;
                _getShaderInfoLog(sh, 256, &len, log);
                return sh;
            }
            ok = true;
            return sh;
        }

        private bool Build()
        {
            uint vs = Compile(GL_VERTEX_SHADER, VertexShaderSource, out bool vsOk);
            if (vs == 0) return false;
            uint fs = Compile(GL_FRAGMENT_SHADER, FragmentShaderSource, out bool fsOk);
            if (fs == 0)
            {
                _deleteShader(vs);
                return false;
            }
            if (!vsOk || !fsOk)
            {
                _deleteShader(vs);
                _deleteShader(fs);
                return false;
            }

            uint prog = _createProgram();
            if (prog == 0)
            {
                _deleteShader(vs);
                _deleteShader(fs);
                return false;
            }
            _attachShader(prog, vs);
            _attachShader(prog, fs);
            _linkProgram(prog);
            int linked = 0;
            _getProgramiv(prog, GL_LINK_STATUS, &linked);
            _deleteShader(vs);
            _deleteShader(fs);
            if (linked == 0)
            {
                _deleteProgram(prog);
                return false;
            }

            IntPtr namePtr = Marshal.StringToHGlobalAnsi("uTime");
            try
            {
                _timeLocation = _getUniformLocation(prog, namePtr);
            }
            finally
            {
                Marshal.FreeHGlobal(namePtr);
            }
            _program = prog;
            return true;
        }

        public void Use(double seconds)
        {
            if (_program == 0) return;
            _useProgram(_program);
            if (_timeLocation >= 0) _uniform1f(_timeLocation, (float)seconds);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_program != 0) _deleteProgram(_program);
            }
            catch { }
            _program = 0;
        }
    }
}
