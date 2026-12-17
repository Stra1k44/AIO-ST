using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AIO.St.Core.Services;

/// <summary>
/// Parsed NVMe SMART / Health Information Log (log page 02h, 512 bytes).
/// </summary>
public sealed class NvmeHealth
{
    public int TemperatureC { get; set; }
    public long PowerOnHours { get; set; }
    public int Wear { get; set; }
    public long MediaErrors { get; set; }
    public long ErrorLogEntries { get; set; }
    public int CriticalWarning { get; set; }
}

/// <summary>
/// Direct NVMe SMART reader via IOCTL_STORAGE_QUERY_PROPERTY + NVMe log page.
/// Works from an elevated process without relying on the Storage WMI provider
/// (MSFT_StorageReliabilityCounter). Never throws; returns null on any failure.
/// </summary>
public static class NvmeSmart
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int InvalidHandleValue = -1;

    private const uint PropertyStandardQuery = 0;
    // STORAGE_PROPERTY_ID values (winioctl.h): 49 = adapter protocol specific,
    // 50 = device protocol specific. Log pages normally use the device value.
    private const uint StorageAdapterProtocolSpecificProperty = 49;
    private const uint StorageDeviceProtocolSpecificProperty = 50;

    private const uint ProtocolTypeNvme = 3;
    private const uint NvmeDataTypeLogPage = 2;
    private const uint NvmeLogPageHealthInfo = 0x02;

    // STORAGE_PROPERTY_QUERY (8 bytes: PropertyId + QueryType, AdditionalParameters
    // starts here) followed by STORAGE_PROTOCOL_SPECIFIC_DATA (10 DWORDs = 40 bytes).
    private const int QueryHeaderSize = 8;
    private const int ProtocolSpecificDataSize = 40;
    private const int HealthLogSize = 512;
    private const int BufferSize = QueryHeaderSize + ProtocolSpecificDataSize + HealthLogSize;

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
    /// Reads SMART / Health Information for PhysicalDrive<paramref name="diskNumber"/>.
    /// Returns null if the disk cannot be opened, is not NVMe, access is denied,
    /// or the IOCTL/data is invalid. Never throws.
    /// </summary>
    public static NvmeHealth? TryRead(int diskNumber)
    {
        if (diskNumber < 0 || !OperatingSystem.IsWindows()) return null;

        IntPtr handle = new IntPtr(InvalidHandleValue);
        try
        {
            var path = @"\\.\PhysicalDrive" + diskNumber;
            handle = CreateFileW(
                path,
                GenericRead,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);
            if (handle == new IntPtr(InvalidHandleValue) || handle == IntPtr.Zero)
                return null;

            // Device-type specific queries (50) are the usual choice for NVMe log
            // pages; some stacks only accept the adapter variant (49). Try both.
            var health = QueryHealthLog(handle, StorageDeviceProtocolSpecificProperty);
            if (health != null) return health;
            return QueryHealthLog(handle, StorageAdapterProtocolSpecificProperty);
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

    private static NvmeHealth? QueryHealthLog(IntPtr handle, uint propertyId)
    {
        try
        {
            var input = new byte[BufferSize];
            var output = new byte[BufferSize];

            // STORAGE_PROPERTY_QUERY
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(0, 4), propertyId);
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(4, 4), PropertyStandardQuery);

            // STORAGE_PROTOCOL_SPECIFIC_DATA at offset 8 (AdditionalParameters[0])
            int p = QueryHeaderSize;
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p + 0, 4), ProtocolTypeNvme);
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p + 4, 4), NvmeDataTypeLogPage);
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p + 8, 4), NvmeLogPageHealthInfo);
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p + 12, 4), 0); // request sub-value
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p + 16, 4), ProtocolSpecificDataSize); // ProtocolDataOffset
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(p + 20, 4), HealthLogSize); // ProtocolDataLength
            // FixedProtocolReturnData + ProtocolDataRequestSubValue2..4 remain 0.

            uint returned = 0;
            bool ok = DeviceIoControl(
                handle,
                IoctlStorageQueryProperty,
                input,
                (uint)BufferSize,
                output,
                (uint)BufferSize,
                out returned,
                IntPtr.Zero);
            if (!ok) return null;

            // Output is STORAGE_PROTOCOL_DATA_DESCRIPTOR:
            // { DWORD Version; DWORD Size; STORAGE_PROTOCOL_SPECIFIC_DATA; [data] }
            // Output buffer header (Version/Size) occupies the same first 8 bytes as
            // the input STORAGE_PROPERTY_QUERY header; ProtocolSpecificData follows.
            uint outOffset = BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(QueryHeaderSize + 16, 4));
            uint outLength = BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(QueryHeaderSize + 20, 4));

            int dataStart = QueryHeaderSize + ProtocolSpecificDataSize; // 48
            // ProtocolDataOffset is relative to the STORAGE_PROTOCOL_SPECIFIC_DATA.
            if (outOffset >= ProtocolSpecificDataSize &&
                QueryHeaderSize + (long)outOffset + HealthLogSize <= BufferSize)
            {
                dataStart = QueryHeaderSize + (int)outOffset;
            }
            if (outLength != 0 && outLength < HealthLogSize) return null;

            var log = new ReadOnlySpan<byte>(output, dataStart, HealthLogSize);
            return ParseHealthLog(log);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parses NVME_HEALTH_INFO_LOG (512 bytes). Offsets follow the Windows
    /// NVMe SMART / Health Information Log layout:
    /// [0] Critical Warning, [1..2] Composite Temperature (K), [5] Percentage Used,
    /// [32..47] Data Units Read, [48..63] Data Units Written, [64..79] Host Read
    /// Commands, [80..95] Host Write Commands, [112..127] Power Cycles,
    /// [128..143] Power On Hours, [144..159] Unsafe Shutdowns,
    /// [160..175] Media/Data Integrity Errors, [176..191] Error Info Log Entries.
    /// Counters are 128-bit little-endian; the low 64 bits are used.
    /// </summary>
    private static NvmeHealth ParseHealthLog(ReadOnlySpan<byte> log)
    {
        int criticalWarning = log[0];
        int kelvin = log[1] | (log[2] << 8);
        int temperatureC = 0;
        if (kelvin > 0)
        {
            int c = kelvin - 273;
            if (c >= -50 && c <= 150) temperatureC = c;
        }

        int wear = log[5];
        if (wear > 100) wear = 100;

        ulong powerOnHours = BinaryPrimitives.ReadUInt64LittleEndian(log.Slice(128, 8));
        ulong mediaErrors = BinaryPrimitives.ReadUInt64LittleEndian(log.Slice(160, 8));
        ulong errorLogEntries = BinaryPrimitives.ReadUInt64LittleEndian(log.Slice(176, 8));

        return new NvmeHealth
        {
            CriticalWarning = criticalWarning,
            TemperatureC = temperatureC,
            Wear = wear,
            PowerOnHours = powerOnHours > long.MaxValue ? long.MaxValue : (long)powerOnHours,
            MediaErrors = mediaErrors > long.MaxValue ? long.MaxValue : (long)mediaErrors,
            ErrorLogEntries = errorLogEntries > long.MaxValue ? long.MaxValue : (long)errorLogEntries
        };
    }
}
