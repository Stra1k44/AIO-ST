using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AIO.St.Core.Services;

/// <summary>
/// Parsed SATA / ATA SMART health summary.
/// </summary>
public sealed class AtaHealth
{
    public int TemperatureC { get; set; }
    public long PowerOnHours { get; set; }
    public int Wear { get; set; }
    public long ReadErrors { get; set; }
    public long WriteErrors { get; set; }
    public string Health { get; set; } = "Unknown";

    /// <summary>Raw attribute 5 (Reallocated_Sector_Ct).</summary>
    public long ReallocatedSectors { get; set; }

    /// <summary>Raw attribute 241 (Total_LBAs_Written) when reported.</summary>
    public long TotalLbasWritten { get; set; }
}

/// <summary>
/// Direct SATA/ATA SMART reader via DeviceIoControl(IOCTL_SMART_RECEIVE_DRIVE_DATA)
/// on \\.\PhysicalDriveN. Works without the Storage WMI provider; requires
/// elevation. Never throws; returns null on any failure (NVMe, USB, no admin...).
/// </summary>
public static class AtaSmart
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const int InvalidHandleValue = -1;

    // CTL_CODE(IOCTL_DISK_BASE (0x07), 0x0022, METHOD_BUFFERED (0), FILE_READ_ACCESS (1))
    private const uint IoctlSmartReceiveDriveData = 0x0007C088;

    private const int InputSize = 32;                              // SENDCMDINPARAMS
    private const int OutputHeaderSize = 16;                       // DWORD + DRIVERSTATUS (4 + 12)
    private const int SmartDataSize = 512;
    private const int OutputSize = OutputHeaderSize + SmartDataSize; // SENDCMDOUTPARAMS + 512 bytes

    private const byte SmartReadData = 0xD0;
    private const byte SmartCommand = 0xB0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        byte[] lpInBuffer,
        uint nInBufferSize,
        byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Reads ATA SMART attributes for PhysicalDrive<paramref name="diskNumber"/>.
    /// Returns null for non-SATA disks, missing elevation, or any IOCTL/parse
    /// failure. Never throws.
    /// </summary>
    public static AtaHealth? TryRead(int diskNumber)
    {
        if (diskNumber < 0 || !OperatingSystem.IsWindows()) return null;

        IntPtr handle = new IntPtr(InvalidHandleValue);
        try
        {
            var path = @"\\.\PhysicalDrive" + diskNumber;
            handle = CreateFileW(path, GenericRead | GenericWrite, FileShareRead | FileShareWrite,
                IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle == new IntPtr(InvalidHandleValue) || handle == IntPtr.Zero)
            {
                // Some drivers accept read-only access for the SMART IOCTL.
                handle = CreateFileW(path, GenericRead, FileShareRead | FileShareWrite,
                    IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (handle == new IntPtr(InvalidHandleValue) || handle == IntPtr.Zero)
                    return null;
            }

            return ReadSmart(handle);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != new IntPtr(InvalidHandleValue) && handle != IntPtr.Zero)
            {
                try { CloseHandle(handle); } catch { }
            }
        }
    }

    private static AtaHealth? ReadSmart(IntPtr handle)
    {
        try
        {
            // SENDCMDINPARAMS (32 bytes):
            // [0..3]  cBufferSize = 512
            // [4..11] IDEREGS: bFeaturesReg, bSectorCountReg, bSectorNumberReg,
            //         bCylLowReg, bCylHighReg, bDriveHeadReg, bCommandReg, bReserved
            // [12]    bDriveNumber
            // [13..15] bReserved[3]
            // [16..31] dwReserved[4]
            var input = new byte[InputSize];
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(0, 4), SmartDataSize);
            input[4] = SmartReadData;  // bFeaturesReg = SMART READ DATA
            input[5] = 1;              // bSectorCountReg
            input[6] = 1;              // bSectorNumberReg
            input[7] = 0x4F;           // bCylLowReg
            input[8] = 0xC2;           // bCylHighReg
            input[9] = 0xA0;           // bDriveHeadReg (master)
            input[10] = SmartCommand;  // bCommandReg = SMART
            input[12] = 0;             // bDriveNumber

            // SENDCMDOUTPARAMS (528 bytes):
            // [0..3]   cBufferSize
            // [4..15]  DRIVERSTATUS { bDriverError, bIDEStatus, bReserved[2], dwReserved[2] }
            // [16..527] bBuffer (512 bytes of SMART data)
            var output = new byte[OutputSize];

            uint returned;
            bool ok = DeviceIoControl(
                handle,
                IoctlSmartReceiveDriveData,
                input,
                (uint)input.Length,
                output,
                (uint)output.Length,
                out returned,
                IntPtr.Zero);
            if (!ok) return null;
            if (returned < OutputHeaderSize + 2) return null;

            // DriverStatus.bDriverError must be 0 (DRIVER_ERR_SUCCESS).
            if (output[4] != 0) return null;
            // IDE status error bit (BSY/DRDY/DRQ/ERR) - ERR = bit 0.
            if ((output[5] & 0x01) != 0) return null;

            var data = new byte[SmartDataSize];
            Buffer.BlockCopy(output, OutputHeaderSize, data, 0, SmartDataSize);
            return ParseSmartData(data);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parses the 512-byte ATA SMART data structure:
    /// [0..1] revision, [2..361] 30 attributes x 12 bytes:
    /// byte 0 = ID, [1..2] flags (LE), byte 3 = value (normalized),
    /// byte 4 = worst, [5..10] raw (48-bit LE).
    /// Returns null when no attribute is found (all-zero / garbage data).
    /// </summary>
    internal static AtaHealth? ParseSmartData(byte[] data)
    {
        if (data == null || data.Length < 362) return null;

        bool foundAny = false;
        long attr5 = 0, attr9 = 0, attr187 = 0, attr194 = 0, attr197 = 0, attr198 = 0, attr233 = 0, attr241 = 0;
        int attr233Value = -1;
        bool has194 = false, has233 = false, has241 = false;

        for (int i = 0; i < 30; i++)
        {
            int off = 2 + i * 12;
            byte id = data[off];
            if (id == 0) continue;
            foundAny = true;

            int value = data[off + 3];
            long raw = ReadRaw48(data, off + 5);

            switch (id)
            {
                case 5: attr5 = raw; break;
                case 9: attr9 = raw; break;
                case 187: attr187 = raw; break;
                case 194:
                    // Raw is 6 bytes; the current temperature is the low byte
                    // (upper bytes often carry min/max history).
                    attr194 = data[off + 5];
                    has194 = true;
                    break;
                case 197: attr197 = raw; break;
                case 198: attr198 = raw; break;
                case 233:
                    attr233 = raw;
                    attr233Value = value;
                    has233 = true;
                    break;
                case 241:
                    attr241 = raw;
                    has241 = true;
                    break;
            }
        }

        if (!foundAny) return null;

        int temperatureC = 0;
        if (has194 && attr194 > 0 && attr194 <= 150) temperatureC = (int)attr194;

        int wear = 0;
        if (has233 && attr233Value >= 0 && attr233Value <= 100)
        {
            // Media_Wearout_Indicator: normalized value starts at 100 (new).
            wear = 100 - attr233Value;
        }

        long readErrors = attr187;
        long writeErrors = attr197;

        string health = (attr5 == 0 && attr197 == 0 && attr198 == 0) ? "OK" : "WARNING";

        return new AtaHealth
        {
            TemperatureC = temperatureC,
            PowerOnHours = attr9,
            Wear = wear,
            ReadErrors = readErrors,
            WriteErrors = writeErrors,
            Health = health,
            ReallocatedSectors = attr5,
            TotalLbasWritten = has241 ? attr241 : 0
        };
    }

    private static long ReadRaw48(byte[] data, int offset)
    {
        long value = 0;
        for (int i = 5; i >= 0; i--)
        {
            value = (value << 8) | data[offset + i];
        }
        return value;
    }
}
