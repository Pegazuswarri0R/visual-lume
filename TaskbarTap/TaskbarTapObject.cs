using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace VisuaLumeTaskbarHost;

/// <summary>
/// Registration-free XAML Diagnostics TAP COM object loaded via Windows' official
/// InitializeXamlDiagnosticsEx API. Runs all XAML property mutations safely on
/// Explorer's exact XAML UI STA thread via a lightweight HWND_MESSAGE dispatcher.
/// Targets Windows 11 (22H2–26H2) Taskbar BackgroundFill, BackgroundStroke and
/// ScreenEdgeStroke across all monitors with 100% instant restoration.
/// </summary>
[ComVisible(true)]
[Guid("E2C6B8A5-5F9C-4D7E-8A56-AC8D3E4F5B68")]
[ClassInterface(ClassInterfaceType.None)]
public sealed class TaskbarTapObject : IObjectWithSite, IVisualTreeServiceCallback, IVisualTreeServiceCallback2
{
    public const string PipeName = "VisuaLumeTaskbarHost_v1";

    private const uint WM_APP_SYNC = 0x8001;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private sealed class NodeInfo
    {
        public ulong Handle { get; init; }
        public ulong Parent { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    private static readonly object SharedLock = new();
    private static readonly List<TaskbarTapObject> Instances = new();
    private static Thread? SharedPipeThread;
    private static volatile bool SharedHideFill;
    private static volatile bool SharedHideStroke;

    private readonly object _stateLock = new();
    private readonly Dictionary<ulong, NodeInfo> _nodes = new();
    private readonly HashSet<ulong> _fillHandles = new();
    private readonly HashSet<ulong> _strokeHandles = new();
    private readonly Dictionary<ulong, (bool hasVis, uint visIdx, bool hasOp, uint opIdx)> _propCache = new();

    private IntPtr _sitePtr;
    private IVisualTreeService? _vts;
    private IVisualTreeService2? _vts2;
    private bool _advised;
    private int _treeEventsCount;

    private IntPtr _uiMsgHwnd;
    private WndProcDelegate? _wndProcPin;
    private string? _wndClassName;

    private string? _visTypeName;
    private string? _doubleTypeName;
    private bool _dumpedPropsOnce;

    public int SetSite(IntPtr pUnkSite)
    {
        try
        {
            if (_sitePtr != IntPtr.Zero)
            {
                try
                {
                    if (_advised && _vts != null)
                        _vts.UnadviseVisualTreeChange(this);
                }
                catch { }
                _advised = false;
                Marshal.Release(_sitePtr);
                _sitePtr = IntPtr.Zero;
            }

            if (pUnkSite == IntPtr.Zero)
            {
                RequestSyncOnUiThread();
                return 0;
            }

            Marshal.AddRef(pUnkSite);
            _sitePtr = pUnkSite;

            Guid iidVts = XamlOmGuids.IID_IVisualTreeService;
            if (Marshal.QueryInterface(pUnkSite, in iidVts, out IntPtr vtsPtr) == 0 && vtsPtr != IntPtr.Zero)
            {
                _vts = (IVisualTreeService)Marshal.GetObjectForIUnknown(vtsPtr);
                Marshal.Release(vtsPtr);
            }

            Guid iidVts2 = XamlOmGuids.IID_IVisualTreeService2;
            if (Marshal.QueryInterface(pUnkSite, in iidVts2, out IntPtr vts2Ptr) == 0 && vts2Ptr != IntPtr.Zero)
            {
                _vts2 = (IVisualTreeService2)Marshal.GetObjectForIUnknown(vts2Ptr);
                Marshal.Release(vts2Ptr);
            }

            lock (SharedLock)
            {
                if (!Instances.Contains(this))
                    Instances.Add(this);
                EnsureSharedPipeServerLocked();
            }

            Log($"SetSite OK | tid={GetCurrentThreadId()} | vts={_vts != null} | vts2={_vts2 != null}");

            // Defer AdviseVisualTreeChange slightly after SetSite returns S_OK
            var adviseThread = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(50);
                    if (_vts != null)
                    {
                        int hr = _vts.AdviseVisualTreeChange(this);
                        _advised = hr == 0;
                        Log($"Deferred AdviseVisualTreeChange hr=0x{hr:X8}");
                    }
                }
                catch (Exception ex)
                {
                    Log($"Deferred AdviseVisualTreeChange error: {ex.Message}");
                }
            })
            {
                IsBackground = true,
                Name = "VisualLumeAdvise"
            };
            adviseThread.Start();
        }
        catch (Exception ex)
        {
            Log($"SetSite error: {ex.Message}");
        }

        return 0;
    }

    public int GetSite(ref Guid riid, out IntPtr ppvSite)
    {
        ppvSite = IntPtr.Zero;
        if (_sitePtr == IntPtr.Zero) return unchecked((int)0x80004005);
        return Marshal.QueryInterface(_sitePtr, in riid, out ppvSite);
    }

    public int OnElementStateChanged(ulong element, VisualElementState elementState, string? context)
    {
        return 0;
    }

    public int OnVisualTreeChange(ParentChildRelation relation, VisualElement element, VisualMutationType mutationType)
    {
        try
        {
            // Ensure our message-only dispatcher HWND is created on Explorer's exact XAML UI STA thread!
            if (_uiMsgHwnd == IntPtr.Zero)
            {
                CreateUiMessageWindowOnCurrentThread();
            }

            Interlocked.Increment(ref _treeEventsCount);

            if (mutationType == VisualMutationType.Add)
            {
                string type = ReadBstrSafe(element.Type);
                string name = ReadBstrSafe(element.Name);

                bool isTrackedTarget = false;
                lock (_stateLock)
                {
                    _nodes[element.Handle] = new NodeInfo
                    {
                        Handle = element.Handle,
                        Parent = relation.Parent,
                        Type = type,
                        Name = name
                    };

                    if (string.Equals(name, "BackgroundFill", StringComparison.Ordinal) &&
                        IsInsideTaskbarBackground(element.Handle))
                    {
                        _fillHandles.Add(element.Handle);
                        isTrackedTarget = true;
                        Log($"Matched Fill handle=0x{element.Handle:X} tid={GetCurrentThreadId()}");
                    }
                    else if ((string.Equals(name, "BackgroundStroke", StringComparison.Ordinal) ||
                              string.Equals(name, "ScreenEdgeStroke", StringComparison.Ordinal)) &&
                             IsInsideTaskbarBackground(element.Handle))
                    {
                        _strokeHandles.Add(element.Handle);
                        isTrackedTarget = true;
                        Log($"Matched Stroke handle=0x{element.Handle:X} name='{name}'");
                    }
                }

                if (isTrackedTarget && (SharedHideFill || SharedHideStroke))
                {
                    RequestSyncOnUiThread();
                }
            }
            else if (mutationType == VisualMutationType.Remove)
            {
                lock (_stateLock)
                {
                    _nodes.Remove(element.Handle);
                    _fillHandles.Remove(element.Handle);
                    _strokeHandles.Remove(element.Handle);
                    _propCache.Remove(element.Handle);
                }
            }
        }
        catch (Exception ex)
        {
            Log($"OnVisualTreeChange error: {ex.Message}");
        }

        return 0;
    }

    private void CreateUiMessageWindowOnCurrentThread()
    {
        try
        {
            _wndProcPin = UiWndProc;
            _wndClassName = $"VisualLumeTapMsg_{Guid.NewGuid():N}";
            IntPtr hInst = GetModuleHandle(null);

            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcPin),
                hInstance = hInst,
                lpszClassName = _wndClassName
            };
            RegisterClassEx(ref wc);

            _uiMsgHwnd = CreateWindowEx(
                0, _wndClassName, "VisualLumeTapDispatcher", 0,
                0, 0, 0, 0,
                HWND_MESSAGE, IntPtr.Zero, hInst, IntPtr.Zero);

            Log($"Created UI HWND_MESSAGE=0x{_uiMsgHwnd:X} on tid={GetCurrentThreadId()}");
        }
        catch (Exception ex)
        {
            Log($"CreateUiMessageWindow error: {ex.Message}");
        }
    }

    private IntPtr UiWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_APP_SYNC)
        {
            try
            {
                ApplyAllOnUiThread(SharedHideFill, SharedHideStroke);
            }
            catch (Exception ex)
            {
                Log($"UiWndProc sync error: {ex.Message}");
            }
            return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void RequestSyncOnUiThread()
    {
        if (_uiMsgHwnd != IntPtr.Zero)
        {
            PostMessage(_uiMsgHwnd, WM_APP_SYNC, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private bool IsInsideTaskbarBackground(ulong handle)
    {
        ulong cur = handle;
        for (int depth = 0; depth < 16; depth++)
        {
            if (!_nodes.TryGetValue(cur, out var node))
                break;

            if (node.Type.Contains("TaskbarBackground", StringComparison.OrdinalIgnoreCase) ||
                node.Type.Contains("TaskbarFrame", StringComparison.OrdinalIgnoreCase) ||
                node.Type.Contains("Taskbar.Taskbar", StringComparison.OrdinalIgnoreCase) ||
                node.Name.Contains("TaskbarFrame", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (node.Parent == 0 || node.Parent == cur)
                break;

            cur = node.Parent;
        }
        return false;
    }

    private static void EnsureSharedPipeServerLocked()
    {
        if (SharedPipeThread != null) return;
        SharedPipeThread = new Thread(PipeServerLoop)
        {
            IsBackground = true,
            Name = "VisualLumeTapPipe"
        };
        SharedPipeThread.Start();
    }

    private static void PipeServerLoop()
    {
        Log($"Shared pipe server starting on \\\\.\\pipe\\{PipeName}");
        while (true)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    4,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                server.WaitForConnection();
                Log("Pipe client connected.");

                using var reader = new StreamReader(server);
                using var writer = new StreamWriter(server) { AutoFlush = true };

                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    string response = HandleSharedCommand(line.Trim());
                    writer.WriteLine(response);
                }

                Log("Pipe client disconnected — restoring native taskbar.");
                BroadcastApply(false, false);
            }
            catch (Exception ex)
            {
                Log($"Pipe loop note: {ex.Message}");
                Thread.Sleep(250);
            }
        }
    }

    private static string HandleSharedCommand(string cmd)
    {
        try
        {
            if (cmd.Equals("PING", StringComparison.OrdinalIgnoreCase))
                return BuildSharedStatus("PONG");

            if (cmd.Equals("RESTORE", StringComparison.OrdinalIgnoreCase))
            {
                BroadcastApply(false, false);
                return BuildSharedStatus("RESTORED");
            }

            if (cmd.StartsWith("APPLY", StringComparison.OrdinalIgnoreCase))
            {
                bool fill = false;
                bool stroke = false;
                foreach (var p in cmd.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (p.Equals("fill=1", StringComparison.OrdinalIgnoreCase)) fill = true;
                    if (p.Equals("stroke=1", StringComparison.OrdinalIgnoreCase)) stroke = true;
                }
                BroadcastApply(fill, stroke);
                return BuildSharedStatus("APPLIED");
            }

            return "ERR|unknown_cmd";
        }
        catch (Exception ex)
        {
            return $"ERR|{ex.Message}";
        }
    }

    private static void BroadcastApply(bool fill, bool stroke)
    {
        SharedHideFill = fill;
        SharedHideStroke = stroke;
        TaskbarTapObject[] snapshot;
        lock (SharedLock) snapshot = Instances.ToArray();
        foreach (var inst in snapshot)
            inst.RequestSyncOnUiThread();
    }

    private static string BuildSharedStatus(string tag)
    {
        TaskbarTapObject[] snapshot;
        lock (SharedLock) snapshot = Instances.ToArray();

        int fills = 0, strokes = 0, nodes = 0, events = 0, advised = 0;
        foreach (var inst in snapshot)
        {
            lock (inst._stateLock)
            {
                fills += inst._fillHandles.Count;
                strokes += inst._strokeHandles.Count;
                nodes += inst._nodes.Count;
            }
            events += inst._treeEventsCount;
            if (inst._advised) advised++;
        }

        return $"{tag}|inst={snapshot.Length}|advised={advised}|events={events}|nodes={nodes}|fills={fills}|strokes={strokes}";
    }

    private void ApplyAllOnUiThread(bool hideFill, bool hideStroke)
    {
        if (_vts == null) return;

        ulong[] fills;
        ulong[] strokes;
        lock (_stateLock)
        {
            fills = _fillHandles.ToArray();
            strokes = _strokeHandles.ToArray();
        }

        foreach (ulong h in fills)
            ApplyElementHiddenOnUiThread(h, hideFill, "BackgroundFill");

        foreach (ulong h in strokes)
            ApplyElementHiddenOnUiThread(h, hideStroke, "BackgroundStroke");
    }

    private void ApplyElementHiddenOnUiThread(ulong handle, bool hide, string label)
    {
        if (_vts == null || handle == 0) return;

        try
        {
            if (!_propCache.TryGetValue(handle, out var props))
            {
                bool hasVis = TryResolvePropertyIndexOnUiThread(handle, "Visibility", out uint visIdx);
                bool hasOp = TryResolvePropertyIndexOnUiThread(handle, "Opacity", out uint opIdx);
                props = (hasVis, visIdx, hasOp, opIdx);
                if (hasVis || hasOp)
                    _propCache[handle] = props;
            }

            if (!props.hasVis && !props.hasOp)
            {
                Log($"{label} 0x{handle:X}: Could not resolve Visibility or Opacity index on UI thread.");
                return;
            }

            if (props.hasVis)
            {
                if (hide)
                {
                    ulong collapsed = CreateCollapsedVisibilityHandle();
                    if (collapsed != 0)
                    {
                        int hr = _vts.SetProperty(handle, collapsed, props.visIdx);
                        if (hr != 0) Log($"{label} 0x{handle:X} SetProperty(Visibility) hr=0x{hr:X8}");
                    }
                }
                else
                {
                    int hr = _vts.ClearProperty(handle, props.visIdx);
                    if (hr != 0) Log($"{label} 0x{handle:X} ClearProperty(Visibility) hr=0x{hr:X8}");
                }
            }

            if (props.hasOp)
            {
                if (hide)
                {
                    ulong zeroOp = CreateZeroOpacityHandle();
                    if (zeroOp != 0)
                    {
                        int hr = _vts.SetProperty(handle, zeroOp, props.opIdx);
                        if (hr != 0) Log($"{label} 0x{handle:X} SetProperty(Opacity) hr=0x{hr:X8}");
                    }
                }
                else
                {
                    int hr = _vts.ClearProperty(handle, props.opIdx);
                    if (hr != 0) Log($"{label} 0x{handle:X} ClearProperty(Opacity) hr=0x{hr:X8}");
                }
            }
        }
        catch (Exception ex)
        {
            Log($"ApplyElementHiddenOnUiThread({label}) error: {ex.Message}");
        }
    }

    private bool TryResolvePropertyIndexOnUiThread(ulong handle, string propName, out uint propIndex)
    {
        propIndex = 0;
        if (_vts2 != null)
        {
            int hr = _vts2.GetPropertyIndex(handle, propName, out uint idx);
            if (hr == 0)
            {
                propIndex = idx;
                return true;
            }
        }

        if (_vts == null) return false;

        int hrChain = _vts.GetPropertyValuesChain(handle, out uint srcCount, out IntPtr pSources, out uint propCount, out IntPtr pProps);
        if (hrChain != 0 || pProps == IntPtr.Zero)
        {
            Log($"GetPropertyValuesChain(0x{handle:X}) hr=0x{hrChain:X8} tid={GetCurrentThreadId()}");
            return false;
        }

        try
        {
            int propSize = Marshal.SizeOf<PropertyChainValue>();
            int srcSize = Marshal.SizeOf<PropertyChainSource>();
            bool found = false;

            if (!_dumpedPropsOnce)
            {
                _dumpedPropsOnce = true;
                var names = new List<string>();
                for (uint i = 0; i < propCount; i++)
                {
                    var pv = Marshal.PtrToStructure<PropertyChainValue>(IntPtr.Add(pProps, (int)(i * propSize)));
                    string pn = ReadBstrSafe(pv.PropertyName);
                    string vt = ReadBstrSafe(pv.Type);
                    if (pn is "Visibility" or "Opacity" or "Fill" or "Stroke")
                        names.Add($"{pn}(idx={pv.Index},type={vt})");
                }
                Log($"UI Thread Chain props: {string.Join(", ", names)} (total={propCount})");
            }

            for (uint i = 0; i < propCount; i++)
            {
                var pv = Marshal.PtrToStructure<PropertyChainValue>(IntPtr.Add(pProps, (int)(i * propSize)));
                string pn = ReadBstrSafe(pv.PropertyName);
                if (string.Equals(pn, propName, StringComparison.Ordinal))
                {
                    propIndex = pv.Index;
                    found = true;
                    break;
                }
            }

            for (uint i = 0; i < propCount; i++)
            {
                var pv = Marshal.PtrToStructure<PropertyChainValue>(IntPtr.Add(pProps, (int)(i * propSize)));
                FreeBstrSafe(pv.Type);
                FreeBstrSafe(pv.DeclaringType);
                FreeBstrSafe(pv.ValueType);
                FreeBstrSafe(pv.ItemType);
                FreeBstrSafe(pv.Value);
                FreeBstrSafe(pv.PropertyName);
            }
            for (uint i = 0; i < srcCount; i++)
            {
                var ps = Marshal.PtrToStructure<PropertyChainSource>(IntPtr.Add(pSources, (int)(i * srcSize)));
                FreeBstrSafe(ps.TargetType);
                FreeBstrSafe(ps.Name);
                FreeBstrSafe(ps.SrcInfo.FileName);
                FreeBstrSafe(ps.SrcInfo.Hash);
            }

            return found;
        }
        finally
        {
            if (pProps != IntPtr.Zero) Marshal.FreeCoTaskMem(pProps);
            if (pSources != IntPtr.Zero) Marshal.FreeCoTaskMem(pSources);
        }
    }

    private ulong CreateCollapsedVisibilityHandle()
    {
        if (_vts == null) return 0;

        if (_visTypeName != null)
        {
            return _vts.CreateInstance(_visTypeName, "Collapsed", out ulong h) == 0 ? h : 0;
        }

        string[] typeNames =
        {
            "Windows.UI.Xaml.Visibility",
            "Microsoft.UI.Xaml.Visibility",
            "Visibility"
        };

        foreach (var t in typeNames)
        {
            int hr = _vts.CreateInstance(t, "Collapsed", out ulong h);
            if (hr == 0 && h != 0)
            {
                _visTypeName = t;
                return h;
            }
        }
        Log("CreateInstance(Visibility, Collapsed) failed for all type names.");
        return 0;
    }

    private ulong CreateZeroOpacityHandle()
    {
        if (_vts == null) return 0;

        if (_doubleTypeName != null)
        {
            return _vts.CreateInstance(_doubleTypeName, "0", out ulong h) == 0 ? h : 0;
        }

        string[] typeNames =
        {
            "Double",
            "Windows.Foundation.Double",
            "System.Double"
        };

        foreach (var t in typeNames)
        {
            int hr = _vts.CreateInstance(t, "0", out ulong h);
            if (hr == 0 && h != 0)
            {
                _doubleTypeName = t;
                return h;
            }
        }
        Log("CreateInstance(Double, 0) failed for all type names.");
        return 0;
    }

    private static string ReadBstrSafe(IntPtr bstr)
    {
        if (bstr == IntPtr.Zero) return string.Empty;
        try { return Marshal.PtrToStringBSTR(bstr) ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static void FreeBstrSafe(IntPtr bstr)
    {
        if (bstr != IntPtr.Zero)
        {
            try { Marshal.FreeBSTR(bstr); } catch { }
        }
    }

    private static void Log(string msg)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VisuaLumeStation");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "tap.log"),
                $"[{DateTime.Now:HH:mm:ss.fff}] {msg}{Environment.NewLine}");
        }
        catch { }
    }
}
