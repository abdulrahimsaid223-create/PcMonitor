using System.Runtime.InteropServices;

namespace PcMonitor.Services
{
    internal static class TcpNativeMethods
    {
        internal const int AfInet = 2;
        internal const int AfInet6 = 23;
        internal const int TcpTableOwnerPidAll = 5;
        internal const int ErrorSuccess = 0;
        internal const int ErrorInsufficientBuffer = 122;
        internal const int ErrorAccessDenied = 5;
        internal const int ErrorNotSupported = 50;
        internal const int ErrorInvalidParameter = 87;
        internal const int MibTcpStateEstab = 5;
        internal const int TcpConnectionEstatsData = 1;

        [StructLayout(LayoutKind.Sequential)]
        internal struct MIB_TCPROW_OWNER_PID
        {
            public uint State;
            public uint LocalAddr;
            public uint LocalPort;
            public uint RemoteAddr;
            public uint RemotePort;
            public uint OwningPid;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MIB_TCP6ROW_OWNER_PID
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] LocalAddr;
            public uint LocalScopeId;
            public uint LocalPort;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] RemoteAddr;
            public uint RemoteScopeId;
            public uint RemotePort;
            public uint State;
            public uint OwningPid;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MIB_TCPROW
        {
            public uint State;
            public uint LocalAddr;
            public uint LocalPort;
            public uint RemoteAddr;
            public uint RemotePort;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MIB_TCP6ROW
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] LocalAddr;
            public uint LocalScopeId;
            public uint LocalPort;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] RemoteAddr;
            public uint RemoteScopeId;
            public uint RemotePort;
            public uint State;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TCP_ESTATS_DATA_ROD_v0
        {
            public ulong DataBytesOut;
            public ulong DataSegsOut;
            public ulong DataBytesIn;
            public ulong DataSegsIn;
            public ulong SegsOut;
            public ulong SegsIn;
            public uint SoftErrors;
            public uint SoftErrorReason;
            public uint SndUna;
            public uint SndNxt;
            public uint SndMax;
            public ulong ThruBytesAcked;
            public uint RcvNxt;
            public ulong ThruBytesReceived;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint GetExtendedTcpTable(
            IntPtr pTcpTable,
            ref int pdwSize,
            [MarshalAs(UnmanagedType.Bool)] bool bOrder,
            int ulAf,
            int tableClass,
            uint reserved);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint GetPerTcpConnectionEStats(
            ref MIB_TCPROW row,
            int estatsType,
            IntPtr rw,
            uint rwVersion,
            uint rwSize,
            IntPtr ros,
            uint rosVersion,
            uint rosSize,
            ref TCP_ESTATS_DATA_ROD_v0 rod,
            uint rodVersion,
            uint rodSize);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint SetPerTcpConnectionEStats(
            ref MIB_TCPROW row,
            int estatsType,
            ref byte rw,
            uint rwVersion,
            uint rwSize,
            IntPtr ros,
            uint rosVersion,
            uint rosSize,
            IntPtr rod,
            uint rodVersion,
            uint rodSize);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint GetPerTcp6ConnectionEStats(
            ref MIB_TCP6ROW row,
            int estatsType,
            IntPtr rw,
            uint rwVersion,
            uint rwSize,
            IntPtr ros,
            uint rosVersion,
            uint rosSize,
            ref TCP_ESTATS_DATA_ROD_v0 rod,
            uint rodVersion,
            uint rodSize);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint SetPerTcp6ConnectionEStats(
            ref MIB_TCP6ROW row,
            int estatsType,
            ref byte rw,
            uint rwVersion,
            uint rwSize,
            IntPtr ros,
            uint rosVersion,
            uint rosSize,
            IntPtr rod,
            uint rodVersion,
            uint rodSize);
    }
}
