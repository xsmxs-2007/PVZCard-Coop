using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace PVZCard.Coop;

internal static class P2pNative
{
    private const string Dll = "datachannel.dll";
    internal const int Unavailable = -3;
    private static IntPtr module;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Configuration
    {
        public IntPtr IceServers;
        public int IceServerCount;
        private IntPtr proxyServer, bindAddress;
        private int certificateType;
        private IntPtr certificateFile, keyFile, keyPass;
        private int transportPolicy;
        private byte enableIceTcp, enableIceUdpMux;
        public byte DisableAutoNegotiation;
        private byte forceMediaTransport;
        private ushort portRangeBegin, portRangeEnd;
        private int mtu;
        public int MaxMessageSize;
        private byte disableFingerprintVerification;
    }

    internal enum ConnectionState { New, Connecting, Connected, Disconnected, Failed, Closed }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void StateCallback(int connection, ConnectionState state, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void EventCallback(int connection, int value, IntPtr context);

    internal static void Load()
    {
        if (module != IntPtr.Zero) return;
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("P2P 需要 Windows x64 游戏");
        string folder = Path.GetDirectoryName(typeof(P2pNative).Assembly.Location);
        string file = Path.Combine(folder, "p2p", Dll);
        if (!File.Exists(file)) throw new FileNotFoundException("安装包中的 p2p/datachannel.dll 缺失");
        module = LoadLibraryExW(file, IntPtr.Zero, 0x00000100 | 0x00001000);
        if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法加载 WebRTC 组件");
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcCreatePeerConnection(ref Configuration config);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcDeletePeerConnection(int pc);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetStateChangeCallback(int pc, StateCallback callback);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetGatheringStateChangeCallback(int pc, EventCallback callback);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetDataChannelCallback(int pc, EventCallback callback);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetLocalDescription(int pc, string type);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcGetLocalDescription(int pc, byte[] buffer, int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetRemoteDescription(int pc, string description, string type);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcCreateDataChannel(int pc, string label);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcGetDataChannelLabel(int channel, byte[] buffer, int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcDeleteDataChannel(int channel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcGetBufferedAmount(int channel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcReceiveMessage(int channel, byte[] buffer, ref int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSendMessage(int channel, IntPtr buffer, int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool rtcIsOpen(int channel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool rtcIsClosed(int channel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int rtcGetSelectedCandidatePair(int pc, byte[] local, int localSize, byte[] remote, int remoteSize);
}
