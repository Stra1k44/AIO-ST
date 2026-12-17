using System.Diagnostics;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// VRAM stress via OpenGL buffer objects (P/Invoke): allocates a large VBO
/// (768 MB, adaptively falling back to 512 / 256 MB), then repeatedly writes
/// deterministic data with glBufferSubData and reads it back with
/// glGetBufferSubData, comparing every byte (mismatches -> Errors).
/// Graceful result (Errors=0, no exception) when OpenGL / VBOs are unavailable.
/// </summary>
public sealed class VramStressEngine : IStressEngine
{
    public const string NotSupportedSummary = "VRAM test not supported on this system (OpenGL context unavailable)";
    public const string NoBufferObjectSummary = "VRAM test not supported on this system (OpenGL buffer objects unavailable)";

    private const int ChunkBytes = 16 * 1024 * 1024;
    private static readonly long[] CandidateMb = { 768, 512, 256 };

    public StressKind Kind => StressKind.Vram;

    public unsafe StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        GlContext? gl = null;
        VboApi? vbo = null;
        uint buffer = 0;

        try
        {
            gl = GlContext.TryCreate(64, 64, out _);
            if (gl == null)
                return ResultBuilder.Build(StressKind.Vram, sw.Elapsed, 0, samples, false, 0, "",
                    NotSupportedSummary);

            vbo = VboApi.TryCreate(gl);
            if (vbo == null)
                return ResultBuilder.Build(StressKind.Vram, sw.Elapsed, 0, samples, false, 0, "",
                    NoBufferObjectSummary);

            var expected = new byte[ChunkBytes];
            var actual = new byte[ChunkBytes];

            long allocatedBytes = 0;
            uint passSalt = 0x1234ABCDu;

            // Adaptive allocation: largest size that actually accepts a write/readback check.
            foreach (long mb in CandidateMb)
            {
                if (ct.IsCancellationRequested) break;
                long bytes = mb * 1024L * 1024L;
                uint id = 0;
                vbo.GenBuffers(1, &id);
                if (id == 0)
                {
                    vbo.DrainErrors();
                    continue;
                }
                vbo.BindBuffer(Gl11.GL_ARRAY_BUFFER, id);
                vbo.DrainErrors();
                vbo.BufferData(Gl11.GL_ARRAY_BUFFER, (nint)bytes, null, Gl11.GL_DYNAMIC_DRAW);
                uint err = Gl11.glGetError();
                bool ok = err == Gl11.GL_NO_ERROR;

                if (ok)
                {
                    // Sanity write/read of the first chunk to confirm real allocation.
                    int len = (int)Math.Min(ChunkBytes, bytes);
                    FillPattern(expected, 0, len, ++passSalt);
                    fixed (byte* wp = expected) { vbo.BufferSubData(Gl11.GL_ARRAY_BUFFER, 0, (nint)len, wp); }
                    fixed (byte* rp = actual) { vbo.GetBufferSubData(Gl11.GL_ARRAY_BUFFER, 0, (nint)len, rp); }
                    err = Gl11.glGetError();
                    ok = err == Gl11.GL_NO_ERROR && PatternsEqual(expected, actual, len);
                }

                if (ok)
                {
                    buffer = id;
                    allocatedBytes = bytes;
                    vbo.DrainErrors();
                    break;
                }

                if (id != 0)
                {
                    uint del = id;
                    vbo.DeleteBuffers(1, &del);
                }
                vbo.DrainErrors();
            }

            if (buffer == 0 || allocatedBytes <= 0)
            {
                return ResultBuilder.Build(StressKind.Vram, sw.Elapsed, 1, samples, false, 0, "MB/s",
                    "VRAM: buffer allocation failed (out of video memory)");
            }

            vbo.BindBuffer(Gl11.GL_ARRAY_BUFFER, buffer);
            vbo.DrainErrors();

            long bytesMoved = 0;
            double lastSampleTime = 0;
            long lastBytes = 0;
            int pass = 0;

            void EmitSample(double now)
            {
                double dt = Math.Max(0.001, now - lastSampleTime);
                double mbps = (bytesMoved - lastBytes) / 1_048_576.0 / dt;
                lastSampleTime = now;
                lastBytes = bytesMoved;
                var s = new StressSample
                {
                    Seconds = now,
                    ThroughputMbps = mbps,
                    RamUsedPct = MemoryStatus.UsedPct()
                };
                samples.Add(s);
                ProgressUtil.Report(progress, s);
            }

            while (sw.Elapsed < duration && !ct.IsCancellationRequested)
            {
                passSalt = ((uint)(pass * 0x9E3779B1u) ^ 0x5A5A5A5Au) | 1u;

                // Write pass: fill the whole buffer chunk by chunk.
                for (long off = 0; off < allocatedBytes; off += ChunkBytes)
                {
                    if (ct.IsCancellationRequested || sw.Elapsed >= duration) break;
                    int len = (int)Math.Min(ChunkBytes, allocatedBytes - off);
                    FillPattern(expected, off / ChunkBytes, len, passSalt);
                    fixed (byte* p = expected)
                        vbo.BufferSubData(Gl11.GL_ARRAY_BUFFER, (nint)off, (nint)len, p);
                    bytesMoved += len;

                    uint werr = Gl11.glGetError();
                    if (werr != Gl11.GL_NO_ERROR)
                    {
                        errors++;
                        vbo.DrainErrors();
                    }

                    double nowW = sw.Elapsed.TotalSeconds;
                    if (nowW - lastSampleTime >= 0.2) EmitSample(nowW);
                }

                // Read-back pass: verify every chunk.
                for (long off = 0; off < allocatedBytes; off += ChunkBytes)
                {
                    if (ct.IsCancellationRequested || sw.Elapsed >= duration) break;
                    int len = (int)Math.Min(ChunkBytes, allocatedBytes - off);
                    FillPattern(expected, off / ChunkBytes, len, passSalt);
                    fixed (byte* p = actual)
                        vbo.GetBufferSubData(Gl11.GL_ARRAY_BUFFER, (nint)off, (nint)len, p);
                    bytesMoved += len;

                    uint rerr = Gl11.glGetError();
                    if (rerr != Gl11.GL_NO_ERROR)
                    {
                        errors++;
                        vbo.DrainErrors();
                    }
                    else if (!PatternsEqual(expected, actual, len))
                    {
                        errors++;
                    }

                    double nowR = sw.Elapsed.TotalSeconds;
                    if (nowR - lastSampleTime >= 0.2) EmitSample(nowR);
                }

                pass++;
            }

            double elapsed = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            double avgMbps = bytesMoved / 1_048_576.0 / elapsed;

            if (buffer != 0)
            {
                uint del = buffer;
                vbo.BindBuffer(Gl11.GL_ARRAY_BUFFER, 0);
                vbo.DeleteBuffers(1, &del);
                buffer = 0;
            }

            return ResultBuilder.Build(StressKind.Vram, sw.Elapsed, errors, samples, false, avgMbps, "MB/s");
        }
        catch
        {
            errors++;
            if (buffer != 0 && vbo != null)
            {
                try
                {
                    uint del = buffer;
                    vbo.DeleteBuffers(1, &del);
                }
                catch { }
            }
            return ResultBuilder.Build(StressKind.Vram, sw.Elapsed, errors, samples, false, 0, "MB/s");
        }
        finally
        {
            try { gl?.Dispose(); } catch { }
        }
    }

    private static void FillPattern(byte[] buf, long chunkIndex, int len, uint salt)
    {
        uint seed = (uint)(chunkIndex * 131L) ^ salt;
        for (int i = 0; i < len; i++)
        {
            uint v = seed + (uint)i * 2654435761u;
            v ^= v >> 13;
            v *= 0x5bd1e995u;
            v ^= v >> 15;
            buf[i] = (byte)v;
        }
    }

    private static bool PatternsEqual(byte[] a, byte[] b, int len)
    {
        for (int i = 0; i < len; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    private sealed unsafe class VboApi
    {
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> GenBuffers;
        public readonly delegate* unmanaged[Stdcall]<uint, uint, void> BindBuffer;
        public readonly delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void> BufferData;
        public readonly delegate* unmanaged[Stdcall]<uint, nint, nint, void*, void> BufferSubData;
        public readonly delegate* unmanaged[Stdcall]<uint, nint, nint, void*, void> GetBufferSubData;
        public readonly delegate* unmanaged[Stdcall]<int, uint*, void> DeleteBuffers;

        private VboApi(
            delegate* unmanaged[Stdcall]<int, uint*, void> genBuffers,
            delegate* unmanaged[Stdcall]<uint, uint, void> bindBuffer,
            delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void> bufferData,
            delegate* unmanaged[Stdcall]<uint, nint, nint, void*, void> bufferSubData,
            delegate* unmanaged[Stdcall]<uint, nint, nint, void*, void> getBufferSubData,
            delegate* unmanaged[Stdcall]<int, uint*, void> deleteBuffers)
        {
            GenBuffers = genBuffers;
            BindBuffer = bindBuffer;
            BufferData = bufferData;
            BufferSubData = bufferSubData;
            GetBufferSubData = getBufferSubData;
            DeleteBuffers = deleteBuffers;
        }

        public static VboApi? TryCreate(GlContext gl)
        {
            try
            {
                IntPtr pGen = gl.GetProc("glGenBuffers");
                IntPtr pBind = gl.GetProc("glBindBuffer");
                IntPtr pData = gl.GetProc("glBufferData");
                IntPtr pSub = gl.GetProc("glBufferSubData");
                IntPtr pGet = gl.GetProc("glGetBufferSubData");
                IntPtr pDel = gl.GetProc("glDeleteBuffers");
                if (pGen == IntPtr.Zero || pBind == IntPtr.Zero || pData == IntPtr.Zero
                    || pSub == IntPtr.Zero || pGet == IntPtr.Zero || pDel == IntPtr.Zero)
                    return null;

                return new VboApi(
                    (delegate* unmanaged[Stdcall]<int, uint*, void>)pGen,
                    (delegate* unmanaged[Stdcall]<uint, uint, void>)pBind,
                    (delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void>)pData,
                    (delegate* unmanaged[Stdcall]<uint, nint, nint, void*, void>)pSub,
                    (delegate* unmanaged[Stdcall]<uint, nint, nint, void*, void>)pGet,
                    (delegate* unmanaged[Stdcall]<int, uint*, void>)pDel);
            }
            catch
            {
                return null;
            }
        }

        public void DrainErrors()
        {
            for (int i = 0; i < 32 && Gl11.glGetError() != Gl11.GL_NO_ERROR; i++) { }
        }
    }
}
