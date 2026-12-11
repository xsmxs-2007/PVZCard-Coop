using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace PVZCard.Coop;

internal static class P2pNative
{
#if PVZCOOP_ANDROID
    private const string Dll = "libdatachannel.so";
    private static bool resolverInstalled;
#else
    private const string Dll = "datachannel.dll";
#endif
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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void ChannelCallback(int channel, IntPtr context);

    internal static void Load()
    {
        if (module != IntPtr.Zero) return;
#if PVZCOOP_ANDROID
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new PlatformNotSupportedException("此 P2P 组件需要 Android ARM64");
        string directory = Path.GetDirectoryName(typeof(P2pNative).Assembly.Location) ?? AppContext.BaseDirectory;
        string library = Path.Combine(directory, "p2p", Dll);
        using Stream source = File.Exists(library) ? File.OpenRead(library) :
            typeof(P2pNative).Assembly.GetManifestResourceStream("PVZCard.Coop.Android.libdatachannel.so") ??
            throw new FileNotFoundException("找不到 p2p/libdatachannel.so，请安装完整的 Android 联机包");
        if (!resolverInstalled)
        {
            NativeLibrary.SetDllImportResolver(typeof(P2pNative).Assembly,
                (name, _, _) => name == Dll ? module : IntPtr.Zero);
            resolverInstalled = true;
        }
        // Android's linker namespace blocks native libraries on emulated storage.
        // The launcher still distributes them alongside the managed plugin.
        var cache = Path.Combine(AndroidCodeCache(), "pvzcoop-native");
        Directory.CreateDirectory(cache);
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
        string nativeCopy = Path.Combine(cache, $"datachannel-{digest}.so");
        if (!File.Exists(nativeCopy))
        {
            string staging = Path.Combine(cache, $"{Guid.NewGuid():N}.tmp");
            try
            {
                source.Position = 0;
                using (var target = File.Create(staging)) source.CopyTo(target);
                File.SetUnixFileMode(staging, UnixFileMode.UserRead);
                File.Move(staging, nativeCopy, overwrite: true);
            }
            finally
            {
                File.Delete(staging);
            }
        }
        module = NativeLibrary.Load(nativeCopy);
#else
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("P2P 需要 Windows x64 游戏");
        string folder = Path.GetDirectoryName(typeof(P2pNative).Assembly.Location);
        string file = Path.Combine(folder, "p2p", Dll);
        if (!File.Exists(file)) throw new FileNotFoundException("安装包中的 p2p/datachannel.dll 缺失");
        module = LoadLibraryExW(file, IntPtr.Zero, 0x00000100 | 0x00001000);
        if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法加载 WebRTC 组件");
#endif
    }

#if PVZCOOP_ANDROID
    private static string AndroidCodeCache()
    {
        var unity = new UnityEngine.AndroidJavaClass("com.unity3d.player.UnityPlayer");
        UnityEngine.AndroidJavaObject? activity = null, cache = null;
        try
        {
            activity = unity.GetStatic<UnityEngine.AndroidJavaObject>("currentActivity");
            cache = activity.Call<UnityEngine.AndroidJavaObject>("getCodeCacheDir");
            return cache.Call<string>("getAbsolutePath");
        }
        finally
        {
            cache?.Dispose();
            activity?.Dispose();
            unity.Dispose();
        }
    }
#else
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
#endif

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
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetAvailableCallback(int channel, ChannelCallback callback);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSetClosedCallback(int channel, ChannelCallback callback);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcReceiveMessage(int channel, byte[] buffer, ref int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int rtcSendMessage(int channel, IntPtr buffer, int size);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool rtcIsOpen(int channel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool rtcIsClosed(int channel);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int rtcGetSelectedCandidatePair(int pc, byte[] local, int localSize, byte[] remote, int remoteSize);
}
