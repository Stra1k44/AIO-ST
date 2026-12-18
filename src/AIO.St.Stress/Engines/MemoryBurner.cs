using System.Buffers.Binary;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

/// <summary>
/// Allocates MemoryPercent% of physical RAM in 64 MB blocks and performs random
/// write/read verify operations (control value per offset).
/// </summary>
internal static class MemoryBurner
{
    public const int BlockSize = 64 * 1024 * 1024;
    private const int ControlSeed = unchecked((int)0xC0FFEE11);

    public static List<byte[]> Allocate(double percent, out int errors, StressDataSet dataSet = StressDataSet.Large)
    {
        errors = 0;
        var blocks = new List<byte[]>();
        try
        {
            if (percent <= 0) percent = 50;
            percent = Math.Clamp(percent, 1, 90);
            var ms = MemoryStatus.Get();
            long total = (long)ms.TotalPhys;
            if (total <= 0) return blocks;

            long target;
            long min;
            if (dataSet == StressDataSet.Small)
            {
                // Data Set Small: рабочий набор ~32 КБ (L1) — проверка логики/памяти без давления на RAM.
                target = min = Math.Min(total / 2, StressDataSetInfo.SmallBytes);
            }
            else if (dataSet == StressDataSet.Medium)
            {
                // Data Set Medium: рабочий набор ~2 МБ (L2/L3).
                target = min = Math.Min(total / 2, StressDataSetInfo.MediumBytes);
            }
            else
            {
                target = (long)(total * (percent / 100.0));
                min = 64L * 1024 * 1024;
                if (target < min) target = Math.Min(total / 2, min);
            }

            long allocated = 0;
            while (allocated < target)
            {
                int size = (int)Math.Min(BlockSize, target - allocated);
                if (size < 4096) break;
                size &= ~4095;
                try
                {
                    var b = new byte[size];
                    // Touch each 4 KB page to commit physical memory.
                    for (int p = 0; p < size; p += 4096) b[p] = (byte)(p >> 12);
                    b[0] = unchecked((byte)ControlSeed);
                    blocks.Add(b);
                    allocated += size;
                }
                catch (OutOfMemoryException)
                {
                    break;
                }
            }
        }
        catch
        {
            errors++;
        }
        return blocks;
    }

    public static long RandomOps(List<byte[]> blocks, ref uint rng, int ops, ref int errors)
    {
        long bytes = 0;
        int count = blocks.Count;
        if (count == 0) return 0;

        for (int k = 0; k < ops; k++)
        {
            rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
            var block = blocks[(int)(rng % (uint)count)];
            if (block.Length < 8) continue;
            rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
            int off = (int)(rng % (uint)(block.Length - 8)) & ~7;

            int expected = ControlSeed ^ off ^ (k * 31);
            var span = block.AsSpan(off, 4);
            BinaryPrimitives.WriteInt32LittleEndian(span, expected);
            int got = BinaryPrimitives.ReadInt32LittleEndian(span);
            if (got != expected) errors++;
            bytes += 4;
        }
        return bytes;
    }

    public static void Release(List<byte[]>? blocks)
    {
        try
        {
            if (blocks != null) blocks.Clear();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        catch { }
    }
}
