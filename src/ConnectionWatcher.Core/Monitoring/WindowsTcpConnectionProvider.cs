// TCP monitoring and process attribution: windows tcp connection provider.
using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.Core.Monitoring;

/// <summary>
/// Read IPv4/IPv6 Windows TCP owner tables and release temporary
/// native buffers.
/// </summary>
public sealed class WindowsTcpConnectionProvider : ITcpConnectionProvider
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const uint ErrorInsufficientBuffer = 122;

    /// <summary>
    /// Read IPv4 and IPv6 owner tables without inspecting packet contents.
    /// </summary>
    public IReadOnlyList<TcpConnectionInfo> GetConnections()
    {
        List<TcpConnectionInfo> connections = [];
        ReadIpv4(connections);
        ReadIpv6(connections);
        return connections;
    }

    /// <summary>
    /// Read ipv4.
    /// </summary>
    private static void ReadIpv4(List<TcpConnectionInfo> destination)
    {
        ReadTable(
            AfInet,
            // Decode native IPv4 owner rows into managed connection records.
            (buffer, count) =>
            {
                int rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
                nint rowPointer = buffer + sizeof(uint);
                for (int index = 0; index < count; index++)
                {
                    MibTcpRowOwnerPid row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPointer);
                    int processId = (int)row.OwningPid;
                    destination.Add(
                        new TcpConnectionInfo(
                            new IPAddress(row.LocalAddress),
                            ConvertPort(row.LocalPort),
                            new IPAddress(row.RemoteAddress),
                            ConvertPort(row.RemotePort),
                            (TcpState)row.State,
                            processId,
                            ProcessFallbackName(processId),
                            null
                        )
                    );
                    rowPointer += rowSize;
                }
            }
        );
    }

    /// <summary>
    /// Read ipv6.
    /// </summary>
    private static void ReadIpv6(List<TcpConnectionInfo> destination)
    {
        ReadTable(
            AfInet6,
            // Decode native IPv6 owner rows into managed connection records.
            (buffer, count) =>
            {
                int rowSize = Marshal.SizeOf<MibTcp6RowOwnerPid>();
                nint rowPointer = buffer + sizeof(uint);
                for (int index = 0; index < count; index++)
                {
                    MibTcp6RowOwnerPid row = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(rowPointer);
                    int processId = (int)row.OwningPid;
                    destination.Add(
                        new TcpConnectionInfo(
                            new IPAddress(row.LocalAddress, row.LocalScopeId),
                            ConvertPort(row.LocalPort),
                            new IPAddress(row.RemoteAddress, row.RemoteScopeId),
                            ConvertPort(row.RemotePort),
                            (TcpState)row.State,
                            processId,
                            ProcessFallbackName(processId),
                            null
                        )
                    );
                    rowPointer += rowSize;
                }
            }
        );
    }

    /// <summary>
    /// Resize the native buffer when Windows reports a larger TCP table.
    /// </summary>
    private static void ReadTable(int addressFamily, Action<nint, int> readRows)
    {
        uint size = 0;
        uint result = GetExtendedTcpTable(
            nint.Zero,
            ref size,
            true,
            addressFamily,
            TcpTableClass.TcpTableOwnerPidAll,
            0
        );
        if (result != ErrorInsufficientBuffer && result != 0)
        {
            throw new Win32Exception((int)result);
        }

        nint buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            result = GetExtendedTcpTable(
                buffer,
                ref size,
                true,
                addressFamily,
                TcpTableClass.TcpTableOwnerPidAll,
                0
            );
            if (result != 0)
            {
                throw new Win32Exception((int)result);
            }

            readRows(buffer, Marshal.ReadInt32(buffer));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Process fallback name.
    /// </summary>
    private static string ProcessFallbackName(int processId) =>
        processId <= 0 ? "System" : $"PID {processId}";

    /// <summary>
    /// Decode the network-order port stored in the native table row.
    /// </summary>
    private static int ConvertPort(uint port)
    {
        return (ushort)IPAddress.NetworkToHostOrder((short)(port & 0xffff));
    }

    /// <summary>
    /// Get extended tcp table.
    /// </summary>
    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        nint tcpTable,
        ref uint size,
        [MarshalAs(UnmanagedType.Bool)] bool order,
        int addressFamily,
        TcpTableClass tableClass,
        uint reserved
    );

    private enum TcpTableClass
    {
        TcpTableBasicListener,
        TcpTableBasicConnections,
        TcpTableBasicAll,
        TcpTableOwnerPidListener,
        TcpTableOwnerPidConnections,
        TcpTableOwnerPidAll,
    }

    /// <summary>
    /// Match a native IPv4 TCP table row, including its owning PID.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddress;
        public uint LocalPort;
        public uint RemoteAddress;
        public uint RemotePort;
        public uint OwningPid;
    }

    /// <summary>
    /// Match a native IPv6 TCP table row, including scope IDs and owning
    /// PID.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddress;
        public uint LocalScopeId;
        public uint LocalPort;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddress;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }
}
