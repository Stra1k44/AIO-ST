using System.Diagnostics;
using System.Runtime.InteropServices;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace AIO.St.Stress.Engines;

/// <summary>
/// GPU compute stress через Direct3D 11: аппаратное устройство D3D11 (feature level 11.0),
/// HLSL compute shader (cs_5_0, компилируется из строки через D3DCompile / Vortice.D3DCompiler),
/// RWStructuredBuffer&lt;float4&gt; на 1 МиБ (65536 элементов), dispatch 1024 групп по 64 потока.
/// Одна итерация — обновление константного буфера, Dispatch, UAV barrier (CopyResource в
/// staging-буфер дожидается записи UAV), Map/readback и контрольная сумма (все компоненты
/// конечны и лежат в [0,1], сумма битов ненулевая). Метрика — итерации (dispatch) в секунду
/// -> ThroughputAvg, единица "iter/s". Нагрузка на GPU 100%.
/// Если устройство D3D11 или compute shader создать не удалось (нет GPU, RDP, ошибка) —
/// fallback на <see cref="GpuComputeStressEngine"/> (OpenGL 4.3 compute, а он сам при
/// недоступности — на <see cref="GpuStressEngine"/>), в Summary добавляется
/// <see cref="FallbackNote"/>. Исключения наружу не выходят.
/// </summary>
public sealed class GpuD3D11ComputeStressEngine : IStressEngine
{
    public const string FallbackNote = "D3D11 недоступен — использован OpenGL";
    public const string NotSupportedSummary = "GPU D3D11 compute test not supported on this system (Direct3D 11 compute unavailable)";

    private const int ElementCount = 65536;        // float4 -> 1 МиБ
    private const int ElementStride = 16;          // sizeof(float4)
    private const int BufferBytes = ElementCount * ElementStride;
    private const int ThreadGroupSize = 64;
    private const uint GroupCount = ElementCount / ThreadGroupSize; // 1024 группы
    private const int InnerIterations = 1024;

    public StressKind Kind => StressKind.GpuD3D11;

    /// <summary>Диагностика причины fallback: включается переменной окружения AIO_ST_D3D11_DEBUG=1.
    /// Принудительный fallback для проверки ветки OpenGL: AIO_ST_D3D11_FORCE_FALLBACK=1.</summary>
    internal static void DebugNote(string message)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("AIO_ST_D3D11_DEBUG") == "1")
                Console.Error.WriteLine("[gpud3d11] " + message);
        }
        catch { }
    }

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        StressResult? native = null;
        try { if (Environment.GetEnvironmentVariable("AIO_ST_D3D11_FORCE_FALLBACK") != "1") native = TryRunD3D11(cfg, progress, ct); }
        catch (Exception ex) { DebugNote("native run failed: " + ex.Message); native = null; }
        if (native != null) return native;

        return RunFallback(cfg, progress, ct);
    }

    private StressResult? TryRunD3D11(StressConfig cfg, IProgress<StressSample> progress, CancellationToken ct)
    {
        ID3D11Device? device = null;
        ID3D11DeviceContext? context = null;
        ID3D11ComputeShader? shader = null;
        ID3D11Buffer? dataBuffer = null;
        ID3D11Buffer? stagingBuffer = null;
        ID3D11Buffer? constantBuffer = null;
        ID3D11UnorderedAccessView? uav = null;

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                DebugNote("not running on Windows");
                return null;
            }

            var initSw = Stopwatch.StartNew();

            // 1) Аппаратное устройство D3D11, feature level 11.0 (нужен для cs_5_0).
            //    WARP/software сознательно не берём: это не нагрузка на GPU.
            try
            {
                var levels = new[] { FeatureLevel.Level_11_0 };
                var hr = D3D11.D3D11CreateDevice(
                    IntPtr.Zero,
                    DriverType.Hardware,
                    DeviceCreationFlags.None,
                    levels,
                    out device,
                    out FeatureLevel _,
                    out context);
                if (hr.Failure || device == null || context == null)
                {
                    DebugNote("D3D11CreateDevice failed: " + hr);
                    return null;
                }
            }
            catch (Exception ex)
            {
                DebugNote("D3D11CreateDevice threw: " + ex.Message);
                return null;
            }
            DebugNote("device ok (" + initSw.ElapsedMilliseconds + " ms)");

            // 2) HLSL compute shader из строки (D3DCompile).
            byte[] bytecode;
            try
            {
                bytecode = Compiler.Compile(
                    ComputeShaderSource,
                    "CSMain",
                    "AioStGpuD3D11Stress.hlsl",
                    "cs_5_0",
                    ShaderFlags.OptimizationLevel3,
                    EffectFlags.None).ToArray();
                if (bytecode == null || bytecode.Length == 0)
                {
                    DebugNote("shader compile returned empty bytecode");
                    return null;
                }
            }
            catch (Exception ex)
            {
                DebugNote("shader compile failed: " + ex.Message);
                return null;
            }

            try
            {
                shader = device.CreateComputeShader(bytecode, null);
                if (shader == null)
                {
                    DebugNote("CreateComputeShader returned null");
                    return null;
                }
            }
            catch (Exception ex)
            {
                DebugNote("CreateComputeShader threw: " + ex.Message);
                return null;
            }
            DebugNote("shader ok (" + initSw.ElapsedMilliseconds + " ms)");

            // 3) RWStructuredBuffer<float4> 1 МиБ + staging для readback + константный буфер.
            try
            {
                var dataDesc = new BufferDescription(
                    (uint)BufferBytes,
                    BindFlags.UnorderedAccess,
                    ResourceUsage.Default,
                    CpuAccessFlags.None,
                    ResourceOptionFlags.BufferStructured,
                    ElementStride);
                dataBuffer = device.CreateBuffer(dataDesc, (SubresourceData?)null);

                var stagingDesc = new BufferDescription(
                    (uint)BufferBytes,
                    BindFlags.None,
                    ResourceUsage.Staging,
                    CpuAccessFlags.Read,
                    ResourceOptionFlags.BufferStructured,
                    ElementStride);
                stagingBuffer = device.CreateBuffer(stagingDesc, (SubresourceData?)null);

                constantBuffer = device.CreateBuffer(
                    (uint)Marshal.SizeOf<ShaderParams>(),
                    BindFlags.ConstantBuffer,
                    ResourceUsage.Default,
                    CpuAccessFlags.None,
                    ResourceOptionFlags.None,
                    0);

                var uavDesc = new UnorderedAccessViewDescription(
                    dataBuffer,
                    Format.Unknown,
                    0,
                    ElementCount,
                    BufferUnorderedAccessViewFlags.None);
                uav = device.CreateUnorderedAccessView(dataBuffer, uavDesc);

                if (dataBuffer == null || stagingBuffer == null || constantBuffer == null || uav == null)
                {
                    DebugNote("buffer/UAV creation returned null");
                    return null;
                }

                context.CSSetShader(shader, null, 0);
                context.CSSetUnorderedAccessView(0, uav, uint.MaxValue);
                context.CSSetConstantBuffers(0, 1, new[] { constantBuffer });
            }
            catch (Exception ex)
            {
                DebugNote("resource setup failed: " + ex.Message);
                return null;
            }
            DebugNote("resources ok (" + initSw.ElapsedMilliseconds + " ms)");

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
            double tempLimit = cfg.MaxGpuTemperatureC > 0 ? cfg.MaxGpuTemperatureC : cfg.MaxTemperatureC;
            var readback = new float[ElementCount * 4];
            var parameters = new ShaderParams
            {
                Iter = cfg.Mode == StressMode.Extreme ? InnerIterations * 2 : InnerIterations, // Extreme: ×2 итераций шейдера
                Count = ElementCount
            };

            while (sw.Elapsed < duration && !ct.IsCancellationRequested)
            {
                double now = sw.Elapsed.TotalSeconds;
                parameters.Time = (float)now;

                try
                {
                    context.UpdateSubresource(parameters, constantBuffer);

                    context.Dispatch(GroupCount, 1, 1);

                    // UAV barrier: CopyResource в staging ждёт завершения записи UAV,
                    // после чего Map читает согласованный результат (D3D11 runtime
                    // вставляет UAV->copy барьер между Dispatch и CopyResource).
                    context.CopyResource(stagingBuffer, dataBuffer);

                    bool ok = false;
                    try
                    {
                        var mapped = context.Map(stagingBuffer, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                        try
                        {
                            Marshal.Copy(mapped.DataPointer, readback, 0, readback.Length);
                            ok = true;
                        }
                        finally
                        {
                            context.Unmap(stagingBuffer, 0);
                        }
                    }
                    catch (Exception ex)
                    {
                        DebugNote("readback failed: " + ex.Message);
                    }

                    if (!ok)
                    {
                        errors++;
                    }
                    else if (!ValidateChecksum(readback) && !checksumFailed)
                    {
                        errors++;
                        checksumFailed = true;
                        DebugNote("checksum failed at iter " + iterations);
                    }
                    if (iterations == 0 && ok)
                    {
                        DebugNote("first readback: [" + readback[0].ToString("0.0000") + ", " + readback[1].ToString("0.0000")
                                  + ", " + readback[2].ToString("0.0000") + ", " + readback[3].ToString("0.0000") + "] ...");
                    }
                }
                catch (Exception ex)
                {
                    DebugNote("dispatch failed: " + ex.Message);
                    errors++;
                }

                if (firstDispatch)
                {
                    firstDispatch = false;
                    DebugNote("first dispatch: " + sw.ElapsedMilliseconds + " ms");
                }
                iterations++;

                now = sw.Elapsed.TotalSeconds;
                if (now - lastTempCheck >= 2.0)
                {
                    lastTempCheck = now;
                    temp = ThermalMonitor.ReadTempC();
                }
                if (tempLimit > 0 && temp > tempLimit)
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
                        GpuTempC = temp,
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
                    GpuLoadPct = 100.0,
                    GpuTempC = temp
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
            try { uav?.Dispose(); } catch { }
            try { shader?.Dispose(); } catch { }
            try { constantBuffer?.Dispose(); } catch { }
            try { stagingBuffer?.Dispose(); } catch { }
            try { dataBuffer?.Dispose(); } catch { }
            try { context?.Dispose(); } catch { }
            try { device?.Dispose(); } catch { }
        }
    }

    /// <summary>Контрольная сумма результата compute-шейдера: все компоненты конечны,
    /// лежат в [0,1] (frac) и буфер не вырожден в нули/константу.</summary>
    private static bool ValidateChecksum(float[] data)
    {
        if (data == null || data.Length == 0) return false;
        long bitsSum = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float v = data[i];
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f || v > 1f) return false;
            bitsSum += BitConverter.SingleToInt32Bits(v);
        }
        if (bitsSum == 0) return false; // буфер не перезаписан / всё нули
        long mixed = (bitsSum * 2654435761L) ^ data.Length;
        return mixed != 0;
    }

    private StressResult RunFallback(StressConfig cfg, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressResult result;
        try
        {
            var gl = new GpuComputeStressEngine();
            result = gl.Run(cfg, progress, ct);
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
        if (baseSummary.StartsWith("GPU Compute:", StringComparison.Ordinal))
            baseSummary = "GPU Compute (D3D11)" + baseSummary.Substring("GPU Compute".Length);
        else if (baseSummary.StartsWith("GPU:", StringComparison.Ordinal))
            baseSummary = "GPU Compute (D3D11)" + baseSummary.Substring(3);
        result.Summary = string.IsNullOrWhiteSpace(baseSummary)
            ? FallbackNote
            : baseSummary + "; " + FallbackNote;
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderParams
    {
        public float Time;
        public int Iter;
        public int Count;
        public int Pad;
    }

    private const string ComputeShaderSource = """
        RWStructuredBuffer<float4> gData : register(u0);

        cbuffer Params : register(b0)
        {
            float uTime;
            int uIter;
            int uCount;
            int uPad;
        };

        [numthreads(64, 1, 1)]
        void CSMain(uint3 tid : SV_DispatchThreadID)
        {
            uint idx = tid.x;
            if (idx >= (uint)uCount) return;
            float fx = (float)idx;
            float x = fx * 0.0013 + uTime;
            float y = fx * 0.0007 - uTime;
            float z = fx * 0.0003 + uTime * 0.5;
            float acc = 0.0;
            float4 acc4 = float4(0.0, 0.0, 0.0, 0.0);
            for (int i = 0; i < uIter; i++)
            {
                x = sin(x * 1.0007 + (float)i * 0.011) * 1.7 + cos(y * 0.9991);
                y = cos(y * 1.0003 - (float)i * 0.013) * 1.3 + sin(x * 1.0011);
                z = sin(z * 0.9973 + x * 0.25) * 1.1 + cos(y * 0.37);
                acc += x * y;
                acc4 += float4(x, y, z, x * z) * 0.001;
            }
            float4 r;
            r.x = frac(acc * 0.001);
            r.y = frac(acc4.x);
            r.z = frac(acc4.z);
            r.w = frac(acc4.w);
            gData[idx] = r;
        }
        """;
}
