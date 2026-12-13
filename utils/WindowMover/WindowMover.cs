// WindowMover - move/resize/edit Windows with Win key and mouse.

// Hotkeys (resize & maximize can be swapped from the tray menu)
//   Win-LMB: Move window
//   Win-RMB: Resize window
//   Win-MMB: Maximize / restore window
//   Win-Alt-RMB: Minimize window
//   Win-Ctrl-RMB: Close window

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowMover;

static class DebugLogger
{
    private enum Level
    {
        Verbose,
        Info,
        Warn,
        Error
    }

    // Guards both console writes (so colored lines aren't interleaved/torn by other threads) and file writes.
    private static readonly object Sync = new();

    private static StreamWriter _logWriter;

    public static bool VerboseEnabled { get; private set; }

    /// <summary>Verbose diagnostic message - only logged when --verbose / -v is enabled.</summary>
    public static void Verbose(string msg)
    {
        if (!VerboseEnabled) return;
        Log(Level.Verbose, msg);
    }

    /// <summary>Plain info message - no prefix added.</summary>
    public static void Info(string msg) => Log(Level.Info, msg);

    /// <summary>Warning message, shown in yellow.</summary>
    public static void Warn(string msg) => Log(Level.Warn, msg);

    /// <summary>Error message, shown in red.</summary>
    public static void Error(string msg) => Log(Level.Error, msg);

    /// <summary>Enable or disable verbose logging.</summary>
    public static void SetVerbose(bool enabled) => VerboseEnabled = enabled;

    /// <summary>Enable file logging to a specific path.</summary>
    public static void SetLogPath(string path)
    {
        lock (Sync)
        {
            _logWriter?.Dispose();
            _logWriter = null;

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _logWriter = new StreamWriter(fs, Encoding.UTF8) { AutoFlush = true };
                }
                catch
                {
                    // tried
                }
            }
        }
    }

    /// <summary>Flush and close the log file stream if open.</summary>
    public static void Close()
    {
        lock (Sync)
        {
            _logWriter?.Dispose();
            _logWriter = null;
        }
    }

    private static void Log(Level level, string msg)
    {
        string prefix = level switch
        {
            Level.Verbose => "[V] ",
            Level.Warn => "Warning: ",
            Level.Error => "Error: ",
            _ => ""
        };

        string line =
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {prefix}{msg}";

        Debug.WriteLine(line);

        lock (Sync)
        {
            WriteColored(level, line);

            if (_logWriter != null)
            {
                try
                {
                    _logWriter.WriteLine(line);
                }
                catch
                {
                    // tried
                }
            }
        }
    }

    private static void WriteColored(Level level, string line)
    {
        // Don't touch ForegroundColor when output isn't an actual console
        if (Console.IsOutputRedirected || level == Level.Info)
        {
            Console.WriteLine(line);
            return;
        }

        ConsoleColor original = Console.ForegroundColor;
        Console.ForegroundColor = level switch
        {
            Level.Error => ConsoleColor.Red,
            Level.Warn => ConsoleColor.Yellow,
            Level.Verbose => ConsoleColor.DarkGray,
            _ => original
        };
        try
        {
            Console.WriteLine(line);
        }
        finally
        {
            Console.ForegroundColor = original;
        }
    }

    /// <summary>Dump window class name and rectangle for diagnostic purposes.</summary>
    public static void DumpWindow(string prefix, IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            Warn($"{prefix} - null hWnd");
            return;
        }

        try
        {
            var sb = new StringBuilder(256);
            Win32.GetClassNameW(hWnd, sb, sb.Capacity);
            string className = sb.ToString();
            Win32.GetWindowRect(hWnd, out var rect);
            Info(
                $"{prefix} - class: {className} pos: ({rect.Left},{rect.Top}) size: {rect.Width}x{rect.Height} hwnd: {hWnd:X8}");
        }
        catch (Exception ex)
        {
            Warn($"{prefix} - error: {ex.Message}");
        }
    }
}

static class CursorOverride
{
    private static readonly object Sync = new();
    private static bool _active;

    private static readonly uint[] OverriddenSlots =
    [
        Win32.OCR_NORMAL,
        Win32.OCR_IBEAM,
        Win32.OCR_CROSS,
        Win32.OCR_SIZENWSE,
        Win32.OCR_SIZENESW,
        Win32.OCR_SIZEWE,
        Win32.OCR_SIZENS,
        Win32.OCR_SIZEALL,
        Win32.OCR_HAND,
    ];

    /// <summary>
    /// Temporarily replace common system cursors with the specified standard cursor (OCR_* / IDC_*).
    /// </summary>
    public static void Apply(int targetCursorId)
    {
        lock (Sync)
        {
            // Restore first if already overridden so LoadCursorW reads the real system cursor.
            if (_active)
            {
                Win32.SystemParametersInfoW(Win32.SPI_SETCURSORS, 0, IntPtr.Zero, 0);
                _active = false;
            }

            IntPtr src = Win32.LoadCursorW(IntPtr.Zero, (IntPtr)targetCursorId);
            if (src == IntPtr.Zero) return;

            // Make a private master copy before mutating any OCR_* slots.
            IntPtr master = Win32.CopyIcon(src);
            if (master == IntPtr.Zero) return;

            try
            {
                foreach (uint slot in OverriddenSlots)
                {
                    IntPtr copy = Win32.CopyIcon(master);
                    if (copy != IntPtr.Zero && !Win32.SetSystemCursor(copy, slot))
                    {
                        Win32.DestroyIcon(copy);
                    }
                }

                _active = true;
            }
            finally
            {
                Win32.DestroyIcon(master);
            }
        }
    }

    /// <summary>
    /// Restore the user's configured Windows system cursors if currently overridden.
    /// </summary>
    public static void Restore()
    {
        lock (Sync)
        {
            if (!_active) return;
            Win32.SystemParametersInfoW(Win32.SPI_SETCURSORS, 0, IntPtr.Zero, 0);
            _active = false;
        }
    }
}

static class Program
{
    /// <summary>Special value telling Windows to attach to the parent process</summary>iu
    private const int ATTACH_PARENT_PROCESS = -1;

    [STAThread]
    static void Main()
    {
        // ensure console output goes to the parent process (if started from terminal)
        Win32.AttachConsole(ATTACH_PARENT_PROCESS);

        // Log (rather than silently lose) any exception that would otherwise crash
        // this background/tray app without a trace.
        Application.ThreadException += (_, e) =>
            DebugLogger.Error($"Unhandled UI thread exception: {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            CursorOverride.Restore();
            DebugLogger.Error($"Unhandled exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => CursorOverride.Restore();

        // Ctrl+C to shut down the app cleanly (instead of hard-terminating)
        Console.CancelKeyPress += (_, e) =>
        {
            DebugLogger.Info("Ctrl+C received via console");
            e.Cancel = true;
            Application.Exit();
        };

        // Parse --log <path> and --verbose / -v from command line; both are off by default.
        string logPath = "";
        bool verbose = false;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 1; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                logPath = args[++i];
            }
            else if (string.Equals(args[i], "--verbose", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(args[i], "-v", StringComparison.OrdinalIgnoreCase))
            {
                verbose = true;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        DebugLogger.SetLogPath(logPath);
        DebugLogger.SetVerbose(verbose);
        DebugLogger.Info($"WindowMover started (verbose={verbose}).");
        Console.WriteLine(logPath != ""
            ? $"WindowMover running in system tray. Log: {logPath} (verbose={verbose})"
            : $"WindowMover running in system tray. File logging disabled (verbose={verbose})");
        Application.Run(new WindowMover());
        DebugLogger.Close();
        Console.WriteLine("WindowMover shut down.");
    }
}

enum MouseButton
{
    Left,
    Middle,
    Right,
}

class WindowMover : Form
{
    private const int SNAP_DISTANCE = 100;

    private IntPtr _mouseHookHandle = IntPtr.Zero;
    private IntPtr _keyboardHookHandle = IntPtr.Zero;
    private Win32.HookProc _hookProc;

    /// <summary>Drag session state</summary>
    private DragOperation _drag;

    private int _dragSessionId;

    /// <summary>Active background SetWindowPos worker state (Move drags, and Resize drags when Shift-snapping).</summary>
    private DragWorkerSession _dragWorker;

    private sealed class DragWorkerSession
    {
        public readonly object Sync = new();
        public readonly IntPtr Target;
        public readonly Rectangle InitRect;
        public readonly int SessionId;
        public readonly bool AllowResize;
        public Rectangle PendingRect;
        public bool HasPending;
        public int CoalescedCount;
        public bool Ended;

        public DragWorkerSession(IntPtr target, Rectangle initRect, int sessionId, bool allowResize)
        {
            Target = target;
            InitRect = initRect;
            SessionId = sessionId;
            AllowResize = allowResize;
        }

        public void QueueRect(Rectangle rect)
        {
            lock (Sync)
            {
                if (Ended) return;
                PendingRect = rect;
                HasPending = true;
                CoalescedCount++;
                Monitor.Pulse(Sync);
            }
        }

        public void End()
        {
            lock (Sync)
            {
                Ended = true;
                Monitor.Pulse(Sync);
            }
        }
    }

    public enum DragType
    {
        Move,
        Resize,
    }

    public struct DragOperation
    {
        /// <summary>Is a drag currently active?</summary>
        public bool IsActive;

        /// <summary>Monotonic id for this drag session, used to guard deferred callbacks.</summary>
        public int SessionId;

        /// <summary>The mouse button that initiated this drag.</summary>
        public MouseButton Button;

        /// <summary>The type of drag operation.</summary>
        public DragType Type;

        /// <summary>target window during drag.</summary>
        public IntPtr Target;

        /// <summary>Cursor position at drag start.</summary>
        public Win32.POINT StartPos;

        /// <summary>Latest known cursor position from mouse moves.</summary>
        public Win32.POINT CurrentPos;

        /// <summary>window rect at session start.</summary>
        public Rectangle InitRect;

        /// <summary>Should the window be snapped to edges during this drag?</summary>
        public bool ShouldSnap;

        /// <summary>corner/edge hit-test value for resize.</summary>
        public int HitTestVal;

        /// <summary>Whether this resize drag is delegated to Windows' native modal loop (false when Shift-snapping).</summary>
        public bool UseNativeResize;

        /// <summary>Whether StartNativeDrag actually posted WM_NCLBUTTONDOWN for this session.</summary>
        public bool NativeDragStarted;

        public void Clear()
        {
            IsActive = false;
            SessionId = 0;
            Button = default;
            Type = default;
            Target = IntPtr.Zero;
            StartPos = default;
            CurrentPos = default;
            InitRect = default;
            ShouldSnap = false;
            HitTestVal = 0;
            UseNativeResize = false;
            NativeDragStarted = false;
        }
    }

    /// <summary>
    /// Was the Win key used for any action during the current hold? Determines whether
    /// we've already suppressed the Start Menu trigger for this hold (see MarkWinKeyUsed).
    /// </summary>
    private bool _usedWinKey;

    /// <summary>
    /// Which mouse downs were just swallowed? so we can swallow mouse-up too.
    /// </summary>
    private HashSet<MouseButton> _activeMouseDowns = [];

    /// <summary>System tray icon for visibility / settings / exit.</summary>
    private NotifyIcon _trayIcon;

    /// <summary>Persisted user settings.</summary>
    private readonly WindowMoverSettings _settings;

    public WindowMover()
    {
        ShowInTaskbar = false;
        Opacity = 0;
        VisibleChanged += (_, _) =>
        {
            if (Visible) Hide();
        };

        Win32.SetProcessDpiAwarenessContext(Win32.DPI_PER_MONITOR_AWARE_V2);

        _settings = WindowMoverSettings.Load();

        var swapButtonsItem = new ToolStripMenuItem("MMB Resize, RMB Maximize/Restore")
        {
            CheckOnClick = true,
            Checked = _settings.SwapResizeAndMaximize,
        };
        swapButtonsItem.Click += (_, _) =>
        {
            _settings.SwapResizeAndMaximize = swapButtonsItem.Checked;
            _settings.Save();
        };

        // System tray icon - shows the app is running and provides settings & Exit
        _trayIcon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = "WindowMover - Win+mouse to move/resize windows",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip
            {
                Items =
                {
                    swapButtonsItem,
                    new ToolStripSeparator(),
                    new ToolStripMenuItem("Exit", null, (_, _) => Application.Exit()),
                }
            }
        };

        SetupHook();
    }

    private void SetupHook()
    {
        _hookProc = HookProc;
        var hModule = Win32.GetModuleHandleW(null);
        _mouseHookHandle = Win32.SetWindowsHookExW(Win32.WH_MOUSE_LL, _hookProc, hModule, 0);
        _keyboardHookHandle = Win32.SetWindowsHookExW(Win32.WH_KEYBOARD_LL, _hookProc, hModule, 0);

        if (_mouseHookHandle == IntPtr.Zero || _keyboardHookHandle == IntPtr.Zero)
        {
            DebugLogger.Error(
                $"Failed to install hook(s). mouse: {_mouseHookHandle != IntPtr.Zero} " +
                $"keyboard: {_keyboardHookHandle != IntPtr.Zero} GetLastError: {Marshal.GetLastWin32Error()}");
            MessageBox.Show(
                "Failed to install mouse/keyboard hook.\n\nThis usually means another app has registered the same hook.",
                "WindowMover", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else
        {
            DebugLogger.Info(
                $"Hooks installed. mouse: {_mouseHookHandle:X8} keyboard: {_keyboardHookHandle:X8}");
        }
    }

    /// <summary>
    /// Shared low-level hook callback for both WH_MOUSE_LL and WH_KEYBOARD_LL.
    /// Returning a nonzero IntPtr swallows the event.
    /// </summary>
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        int msg = wParam.ToInt32();
        bool isKeyboardMsg = msg is Win32.WM_KEYDOWN or Win32.WM_KEYUP or Win32.WM_SYSKEYDOWN or Win32.WM_SYSKEYUP;
        IntPtr hookHandle = isKeyboardMsg ? _keyboardHookHandle : _mouseHookHandle;

        if (nCode < 0)
            return Win32.CallNextHookEx(hookHandle, nCode, wParam, lParam);

        bool swallow = false;

        switch (msg)
        {
            case Win32.WM_LBUTTONDOWN:
                swallow = OnMouseDown(MouseButton.Left, Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;
            case Win32.WM_RBUTTONDOWN:
                swallow = OnMouseDown(MouseButton.Right, Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;
            case Win32.WM_MBUTTONDOWN:
                swallow = OnMouseDown(MouseButton.Middle, Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;

            case Win32.WM_LBUTTONUP:
                swallow = OnMouseUp(MouseButton.Left, Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;
            case Win32.WM_RBUTTONUP:
                swallow = OnMouseUp(MouseButton.Right, Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;
            case Win32.WM_MBUTTONUP:
                swallow = OnMouseUp(MouseButton.Middle, Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;

            case Win32.WM_MOUSEMOVE:
                OnMouseMove(Marshal.PtrToStructure<Win32.MSLLHOOKSTRUCT>(lParam));
                break;

            case Win32.WM_KEYDOWN:
            case Win32.WM_SYSKEYDOWN:
                swallow = OnKeyDown(Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam));
                break;

            case Win32.WM_KEYUP:
            case Win32.WM_SYSKEYUP:
                swallow = OnKeyUp(Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam));
                break;
        }

        if (swallow)
        {
            return (IntPtr)1;
        }

        return Win32.CallNextHookEx(hookHandle, nCode, wParam, lParam);
    }

    /// <summary>
    /// Handle starting move/resize or other actions.
    /// </summary>
    /// <returns>true if the event should be swallowed (an action was actually taken)</returns>
    private bool OnMouseDown(MouseButton button, Win32.MSLLHOOKSTRUCT mouse)
    {
        if (Win32.IsDummyInput(mouse))
        {
            return false;
        }

        if (!IsWinDown() || _drag.IsActive)
            return false;

        MouseButton resizeButton = _settings.SwapResizeAndMaximize ? MouseButton.Middle : MouseButton.Right;
        MouseButton maximizeButton = _settings.SwapResizeAndMaximize ? MouseButton.Right : MouseButton.Middle;

        bool actionHandled = false;
        if (button == MouseButton.Right && IsKeyDown(Win32.VK_MENU))
        {
            DebugLogger.Info("> Minimizing");
            actionHandled = Minimize();
        }
        else if (button == MouseButton.Right && IsKeyDown(Win32.VK_CONTROL))
        {
            DebugLogger.Info("> Closing");
            actionHandled = CloseWindow();
        }
        else if (button == maximizeButton)
        {
            DebugLogger.Info("> Toggling maximize");
            actionHandled = ToggleMaximize();
        }

        if (actionHandled)
        {
            MarkWinKeyUsed();
            _activeMouseDowns.Add(button);
            return true;
        }

        Win32.GetCursorPos(out var pt);
        IntPtr hWnd = RootWindowFromPoint(pt);
        DebugLogger.DumpWindow("Drag start cursor", hWnd);

        bool dragStarted = button == MouseButton.Left
            ? TryStartMoveDrag(hWnd, pt)
            : button == resizeButton && TryStartResizeDrag(hWnd, pt, button);

        if (!dragStarted)
            return false;

        _activeMouseDowns.Add(button);
        return true;
    }

    private bool OnMouseUp(MouseButton button, Win32.MSLLHOOKSTRUCT mouse)
    {
        if (Win32.IsDummyInput(mouse))
        {
            return false;
        }

        bool handled = false;

        if (_drag.IsActive && _drag.Button == button)
        {
            DebugLogger.Info($"{button} release - ending drag session");

            if (_dragWorker != null)
            {
                _dragWorker.End();
                _dragWorker = null;
            }

            if (_drag.NativeDragStarted)
            {
                // We own termination now (see StopNativeDrag) rather than relying on
                // the real physical up-event reaching the target, so it's safe - and
                // necessary for the Win+MMB resize case - to swallow this.
                StopNativeDrag(_drag.Target, _drag.HitTestVal);
            }

            _drag.Clear();
            RunDeferred(CursorOverride.Restore);
            handled = true;
        }

        // Only swallow mouse-ups for matching mouse-downs we actually swallowed.
        if (_activeMouseDowns.Remove(button))
        {
            DebugLogger.Info($"{button} release - consumed");
            handled = true;
        }

        return handled;
    }

    private bool OnMouseMove(Win32.MSLLHOOKSTRUCT mouse)
    {
        if (!_drag.IsActive || _drag.Target == IntPtr.Zero) return false;

        if (_drag.Type == DragType.Resize && _drag.UseNativeResize)
        {
            _drag.CurrentPos = mouse.pt;
            if (DebugLogger.VerboseEnabled)
            {
                Win32.GetCursorPos(out var cursorPt);
                Win32.GetWindowRect(_drag.Target, out var actualRect);
                DebugLogger.Verbose(
                    $"move[s{_drag.SessionId} Resize] hookPt={mouse.pt} cursorPt={cursorPt} " +
                    $"actual=({actualRect.Left},{actualRect.Top}) {actualRect.Width}x{actualRect.Height} hwnd={_drag.Target:X8}");
            }

            return false;
        }

        // handle move drags (and Shift-snapped resize drags) directly with SetWindowPos
        // update current pos so we can toggle snapping even without mouse movement
        _drag.CurrentPos = mouse.pt;

        if (DebugLogger.VerboseEnabled)
        {
            Win32.GetCursorPos(out var cursorPt);
            DebugLogger.Verbose(
                $"move[s{_drag.SessionId} {_drag.Type}] hookPt={mouse.pt} cursorPt={cursorPt} " +
                $"delta=({mouse.pt.X - _drag.StartPos.X},{mouse.pt.Y - _drag.StartPos.Y}) snap={_drag.ShouldSnap}");
        }

        UpdateDraggedWindowPos();

        return true;
    }

    private bool OnKeyDown(Win32.KBDLLHOOKSTRUCT kb)
    {
        // ignore any synthetic keystrokes we injected
        if (Win32.IsDummyInput(kb)) return false;

        // refresh dragged window pos/size when shift (snapping) changes
        if (_drag.IsActive &&
            kb.vkCode is Win32.VK_LSHIFT or Win32.VK_RSHIFT &&
            !_drag.ShouldSnap)
        {
            _drag.ShouldSnap = true;
            if (_drag.Type == DragType.Resize && _drag.UseNativeResize)
            {
                SwitchResizeToSetWindowPos();
            }
            else
            {
                UpdateDraggedWindowPos();
            }
        }

        return false;
    }

    private bool OnKeyUp(Win32.KBDLLHOOKSTRUCT kb)
    {
        if (Win32.IsDummyInput(kb)) return false;

        // refresh dragged window pos/size when shift (snapping) changes
        if (_drag.IsActive &&
            kb.vkCode is Win32.VK_LSHIFT or Win32.VK_RSHIFT &&
            _drag.ShouldSnap)
        {
            _drag.ShouldSnap = false;
            if (_drag.Type == DragType.Move || !_drag.UseNativeResize)
            {
                UpdateDraggedWindowPos();
            }
        }

        if (kb.vkCode is Win32.VK_LWIN or Win32.VK_RWIN && _usedWinKey)
        {
            // don't swallow Win up (so key state doesn't break), but suppress
            // start menu from showing by injecting a fake tap of the Ctrl key
            Win32.SuppressStartMenu();

            DebugLogger.Info($"Win key release (used: {_usedWinKey})");
            _usedWinKey = false;
        }

        return false;
    }

    /// <summary>
    /// Marks the Win key as "used" for the current hold.
    /// </summary>
    private void MarkWinKeyUsed()
    {
        if (_usedWinKey) return;
        _usedWinKey = true;
        DebugLogger.Info("Win key used for an action - suppressing Start Menu trigger");
    }

    // Move (Win+LButton)
    private bool TryStartMoveDrag(IntPtr hWnd, Win32.POINT pt)
    {
        if (!CanModifyWin(hWnd))
        {
            DebugLogger.Info("TryStartMoveDrag: CanModifyWin = false");
            return false;
        }

        Win32.GetWindowRect(hWnd, out var rect);
        var initRect = new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height);
        DebugLogger.Info(
            $"TryStartMoveDrag: pt: ({pt.X}, {pt.Y}), rect: ({rect.Left},{rect.Top}) {rect.Width}x{rect.Height}");

        StartMoveDrag(hWnd, pt, initRect);
        return true;
    }

    private void StartMoveDrag(IntPtr hWnd, Win32.POINT pt, Rectangle initRect)
    {
        DebugLogger.Info($"> Starting move drag: hWnd: {hWnd:X8}");

        int sessionId = ++_dragSessionId;
        _drag.IsActive = true;
        _drag.SessionId = sessionId;
        _drag.Button = MouseButton.Left;
        _drag.Type = DragType.Move;
        _drag.Target = hWnd;
        _drag.StartPos = pt;
        _drag.CurrentPos = pt;
        _drag.InitRect = initRect;
        _drag.ShouldSnap = IsKeyDown(Win32.VK_SHIFT);
        _drag.NativeDragStarted = false;
        MarkWinKeyUsed();

        // Apply default arrow cursor while moving (deferred out of WH_MOUSE_LL).
        RunDeferred(() =>
        {
            if (_drag.IsActive && _drag.SessionId == sessionId)
            {
                CursorOverride.Apply(Win32.OCR_NORMAL);
            }
        });

        // Run move SetWindowPos calls on a dedicated worker thread so:
        // 1. WH_MOUSE_LL never blocks on a slow target window
        // 2. Synchronous SetWindowPos naturally paces to the target's frame rate while
        //    coalescing intermediate mouse moves (avoiding SWP_ASYNCWINDOWPOS queue backlog /
        //    slow-motion replay in heavy apps like VS Code).
        StartDragWorker(hWnd, initRect, sessionId, allowResize: false, focusWindow: true);

        // use SetWindowPos instead of relying on the target window here,
        // trying to spoof HTCAPTION mouse input is not as reliable as it is for resize.
        // This also lets us move unmovable-windows in rare but useful situations.
    }

    private void StartDragWorker(IntPtr hWnd, Rectangle initRect, int sessionId, bool allowResize, bool focusWindow)
    {
        _dragWorker?.End();
        var session = new DragWorkerSession(hWnd, initRect, sessionId, allowResize);
        _dragWorker = session;
        Task.Run(() => RunDragWorker(session, focusWindow));
    }

    /// <summary>
    /// Update the current position (or size, when Shift-snapping a resize) of the dragged window,
    /// applying edge snapping if Shift is held. Coalesces into the background worker.
    /// </summary>
    private void UpdateDraggedWindowPos()
    {
        int deltaX = _drag.CurrentPos.X - _drag.StartPos.X;
        int deltaY = _drag.CurrentPos.Y - _drag.StartPos.Y;

        Rectangle newRect;
        if (_drag.Type == DragType.Resize)
        {
            newRect = ComputeResizedRect(_drag.InitRect, deltaX, deltaY, _drag.HitTestVal, _drag.ShouldSnap);
        }
        else
        {
            newRect = _drag.InitRect with { X = _drag.InitRect.Left + deltaX, Y = _drag.InitRect.Top + deltaY };
            if (_drag.ShouldSnap)
            {
                SnapToEdges(ref newRect);
            }
        }

        _dragWorker?.QueueRect(newRect);
    }

    private void RunDragWorker(DragWorkerSession session, bool focusWindow)
    {
        try
        {
            if (focusWindow)
            {
                FocusWindowForDrag(session.Target, session.InitRect, asyncCalls: false);
            }

            uint flags = Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER | (session.AllowResize ? 0 : Win32.SWP_NOSIZE);

            while (true)
            {
                Rectangle rect;
                int coalesced;
                bool done;

                lock (session.Sync)
                {
                    while (!session.HasPending && !session.Ended)
                    {
                        Monitor.Wait(session.Sync);
                    }

                    if (!session.HasPending)
                    {
                        break;
                    }

                    rect = session.PendingRect;
                    coalesced = session.CoalescedCount;
                    session.HasPending = false;
                    session.CoalescedCount = 0;
                    done = session.Ended;
                }

                long t0 = DebugLogger.VerboseEnabled ? Stopwatch.GetTimestamp() : 0;
                IntPtr res = Win32.SetWindowPos(session.Target, IntPtr.Zero,
                    rect.Left, rect.Top,
                    session.AllowResize ? rect.Width : 0,
                    session.AllowResize ? rect.Height : 0,
                    flags);

                if (DebugLogger.VerboseEnabled)
                {
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    int err = res == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
                    Win32.GetWindowRect(session.Target, out var actualRect);
                    DebugLogger.Verbose(
                        $"drag[s{session.SessionId}] SetWindowPos ({ms:F1}ms, coalesced={coalesced}) " +
                        $"target=({rect.Left},{rect.Top}) {rect.Width}x{rect.Height} " +
                        $"actual=({actualRect.Left},{actualRect.Top}) {actualRect.Width}x{actualRect.Height} " +
                        $"diff=({actualRect.Left - rect.Left},{actualRect.Top - rect.Top}) ok={res != IntPtr.Zero}" +
                        (err != 0 ? $" err={err}" : ""));
                }

                if (done) break;
            }
        }
        catch (Exception ex)
        {
            DebugLogger.Error($"RunDragWorker[s{session.SessionId}] failed: {ex}");
        }
    }

    /// <summary>
    /// Start a window resize if possible
    /// </summary>
    private bool TryStartResizeDrag(IntPtr hWnd, Win32.POINT pt, MouseButton button)
    {
        if (!CanModifyWin(hWnd))
        {
            DebugLogger.Warn("DetectResize: CanModifyWin returned false");
            return false;
        }

        int style = (int)Win32.GetWindowLongPtrW(hWnd, Win32.GWLP_STYLE).ToInt64();
        bool hasFrame = (style & (int)Win32.WS_THICKFRAME) != 0;
        DebugLogger.Info($"DetectResize: WS_THICKFRAME: {hasFrame} style: 0x{style:X8}");

        Win32.GetWindowRect(hWnd, out var rect);
        var initRect = new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height);
        DebugLogger.Info($"DetectResize: rect: {rect.Left},{rect.Top}) {rect.Width}x{rect.Height}");

        StartResizeDrag(hWnd, pt, initRect, button);
        return true;
    }

    private void StartResizeDrag(IntPtr hWnd, Win32.POINT pt, Rectangle initRect, MouseButton button)
    {
        bool shouldSnap = IsKeyDown(Win32.VK_SHIFT);
        bool useNative = !shouldSnap;

        int sessionId = ++_dragSessionId;
        _drag.IsActive = true;
        _drag.SessionId = sessionId;
        _drag.Button = button;
        _drag.Type = DragType.Resize;
        _drag.Target = hWnd;
        _drag.StartPos = pt;
        _drag.CurrentPos = pt;
        _drag.InitRect = initRect;
        _drag.ShouldSnap = shouldSnap;
        _drag.UseNativeResize = useNative;
        _drag.HitTestVal = ComputeResizeHitTest(hWnd, pt);
        _drag.NativeDragStarted = false;
        DebugLogger.Info($"> Starting drag resize: hit-test: HT{Hex8(_drag.HitTestVal)} native: {useNative} -> hWnd: {hWnd:X8}");
        MarkWinKeyUsed();

        int hitTest = _drag.HitTestVal;
        int resizeCursor = hitTest switch
        {
            Win32.HTLEFT or Win32.HTRIGHT => Win32.OCR_SIZEWE,
            Win32.HTTOP or Win32.HTBOTTOM => Win32.OCR_SIZENS,
            Win32.HTTOPLEFT or Win32.HTBOTTOMRIGHT => Win32.OCR_SIZENWSE,
            _ => Win32.OCR_SIZENESW,
        };

        if (useNative)
        {
            if (DebugLogger.VerboseEnabled)
            {
                DebugLogger.Verbose($"async[s{sessionId}] queueing StartNativeDrag hwnd={hWnd:X8} hitTest=HT{hitTest:X}");
            }
            RunDeferred(() =>
            {
                if (_drag.IsActive && _drag.SessionId == sessionId)
                {
                    CursorOverride.Apply(resizeCursor);
                    if (_drag.UseNativeResize)
                    {
                        if (DebugLogger.VerboseEnabled)
                        {
                            DebugLogger.Verbose($"async[s{sessionId}] running StartNativeDrag hwnd={hWnd:X8}");
                        }
                        _drag.NativeDragStarted = true;
                        StartNativeDrag(hWnd, hitTest, pt, initRect);
                    }
                }
                else if (DebugLogger.VerboseEnabled)
                {
                    DebugLogger.Verbose($"async[s{sessionId}] skipped StartNativeDrag (active={_drag.IsActive} curSession={_drag.SessionId})");
                }
            });
        }
        else
        {
            RunDeferred(() =>
            {
                if (_drag.IsActive && _drag.SessionId == sessionId)
                {
                    CursorOverride.Apply(resizeCursor);
                }
            });
            StartDragWorker(hWnd, initRect, sessionId, allowResize: true, focusWindow: true);
            UpdateDraggedWindowPos();
        }
    }

    /// <summary>
    /// Transition an active native resize drag into our SetWindowPos worker when Shift snapping is engaged.
    /// </summary>
    private void SwitchResizeToSetWindowPos()
    {
        DebugLogger.Info($"Switching resize drag [s{_drag.SessionId}] from native to SetWindowPos for snapping");

        _drag.UseNativeResize = false;
        if (_drag.NativeDragStarted)
        {
            StopNativeDrag(_drag.Target, _drag.HitTestVal);
            _drag.NativeDragStarted = false;
        }

        if (Win32.GetWindowRect(_drag.Target, out var rect))
        {
            _drag.InitRect = new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height);
        }
        if (Win32.GetCursorPos(out var curPt))
        {
            _drag.StartPos = curPt;
            _drag.CurrentPos = curPt;
        }

        StartDragWorker(_drag.Target, _drag.InitRect, _drag.SessionId, allowResize: true, focusWindow: false);
        UpdateDraggedWindowPos();
    }

    private static Win32.POINT SnapToEdge(Rectangle rect, int hitTest)
    {
        int x = hitTest is Win32.HTLEFT or Win32.HTTOPLEFT or Win32.HTBOTTOMLEFT ? rect.Left + 1
            : hitTest is Win32.HTRIGHT or Win32.HTTOPRIGHT or Win32.HTBOTTOMRIGHT ? rect.Right - 1
            : rect.Left + rect.Width / 2;

        int y = hitTest is Win32.HTTOP or Win32.HTTOPLEFT or Win32.HTTOPRIGHT ? rect.Top + 1
            : hitTest is Win32.HTBOTTOM or Win32.HTBOTTOMLEFT or Win32.HTBOTTOMRIGHT ? rect.Bottom - 1
            : rect.Top + rect.Height / 2;

        return new Win32.POINT { X = x, Y = y };
    }

    /// <summary>
    /// Simulate a left-mouse drag on a specific hit area of a window,
    /// to let it handle the input natively and respect any movement or size restrictions.
    /// Releases mouse capture (so the target's DefWindowProc doesn't refuse to start dragging).
    /// Uses PostMessage (not SendMessage) - the target's drag loop blocks ITS OWN
    /// thread until release, and SendMessage would block ours (the global mouse hook)
    /// for that whole time, stalling input system-wide.
    /// </summary>
    private void StartNativeDrag(IntPtr hWnd, int hitTest, Win32.POINT pt, Rectangle initRect)
    {
        FocusWindowForDrag(hWnd, initRect);

        // Some apps re-derive their own hit test from these coordinates instead
        // of trusting wParam, so the point needs to genuinely sit on the border for
        // the desired edge/corner - not just "somewhere in the right quadrant".
        var edgePt = SnapToEdge(initRect, hitTest);
        DebugLogger.Info($"posting LBUTTONDOWN at {edgePt} (snapped from {pt})");
        int lparam = (edgePt.X & 0xFFFF) | ((edgePt.Y & 0xFFFF) << 16);

        bool posted = Win32.PostMessageW(hWnd, Win32.WM_NCLBUTTONDOWN, (IntPtr)hitTest, (IntPtr)lparam);
        DebugLogger.Info($"native drag posted: {posted} hitTest: HT{hitTest:X} lParam: 0x{lparam:X8}");
    }

    /// <summary>
    /// Restore (if maximized) and bring to front the target window without blocking the hook thread.
    /// </summary>
    public void FocusWindowForDrag(IntPtr hWnd, Rectangle initRect, bool asyncCalls = true)
    {
        bool zoomed = IsZoomed(hWnd);
        if (zoomed)
        {
            bool restored = asyncCalls
                ? Win32.ShowWindowAsync(hWnd, Win32.SW_RESTORE)
                : Win32.ShowWindow(hWnd, Win32.SW_RESTORE);

            // preserve pre-restore size to make the transition feel seamless
            uint flags = Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER | (asyncCalls ? Win32.SWP_ASYNCWINDOWPOS : 0);
            IntPtr swpRes = Win32.SetWindowPos(hWnd, IntPtr.Zero,
                initRect.Left, initRect.Top,
                initRect.Width, initRect.Height,
                flags);

            if (DebugLogger.VerboseEnabled)
            {
                DebugLogger.Verbose(
                    $"FocusWindowForDrag: zoomed=true restore(async={asyncCalls})={restored} " +
                    $"SetWindowPos={swpRes != IntPtr.Zero} rect=({initRect.Left},{initRect.Top}) {initRect.Width}x{initRect.Height}");
            }
        }

        bool fg = Win32.SetForegroundWindow(hWnd);
        if (DebugLogger.VerboseEnabled)
        {
            DebugLogger.Verbose($"FocusWindowForDrag: hwnd={hWnd:X8} zoomed={zoomed} SetForegroundWindow={fg}");
        }
    }

    /// <summary>
    /// End the current drag, sending left-mouse-up events as needed (regardless of
    /// whether the left-mouse was the real button that started the drag).
    /// </summary>
    private static void StopNativeDrag(IntPtr hWnd, int hitTest)
    {
        if (hWnd == IntPtr.Zero) return;

        Win32.GetCursorPos(out var pt);
        int lparam = (pt.X & 0xFFFF) | ((pt.Y & 0xFFFF) << 16);

        // Pin the target's last-known tracking position to the release point first,
        // so a straggling real WM_MOUSEMOVE can't land after our up-message and
        // leave the loop waiting on stale position data. Both are PostMessage to a
        // specific HWND - this never touches the low-level hook chain or the RIT,
        // so unlike SendInput it can't deadlock the input subsystem, and unlike
        // SendMessage it can't block us waiting on the target's modal loop.
        Win32.PostMessageW(hWnd, (uint)Win32.WM_MOUSEMOVE, IntPtr.Zero, (IntPtr)lparam);
        Win32.PostMessageW(hWnd, Win32.WM_LBUTTONUP, (IntPtr)hitTest, (IntPtr)lparam);

        // as a fallback, send cancel mode to ensure the drag is abandoned if the
        // above "release mouse button" spoof doesn't work. This can happen rarely when
        // tapping right mouse quickly while moving.
        Win32.PostMessageW(hWnd, Win32.WM_CANCELMODE, IntPtr.Zero, IntPtr.Zero);

        DebugLogger.Info($"native drag stop posted, hitTest: HT{hitTest:X} lParam: 0x{lparam:X8}");
    }

    /// <summary>
    /// Toggle maximize/restore on the target window.
    /// </summary>
    /// <returns>True if the window was toggled</returns>
    private bool ToggleMaximize()
    {
        IntPtr hWnd = GetTargetWindow();
        if (!CanModifyWin(hWnd)) return false;
        bool zoomed = IsZoomed(hWnd);
        DebugLogger.Info($"ToggleMaximize: hWnd: {hWnd:X8} isZoomed: {zoomed}");
        RunDeferred(() => Win32.ShowWindowAsync(hWnd, zoomed ? Win32.SW_RESTORE : Win32.SW_MAXIMIZE));
        return true;
    }

    /// <summary>
    /// Minimize the target window
    /// </summary>
    /// <returns>True if the window was minimized</returns>
    private bool Minimize()
    {
        IntPtr hWnd = GetTargetWindow();
        if (!CanModifyWin(hWnd)) return false;
        DebugLogger.Info($"Minimize: hWnd: {hWnd:X8}");
        RunDeferred(() => Win32.ShowWindowAsync(hWnd, Win32.SW_MINIMIZE));
        return true;
    }

    /// <summary>
    /// Close the target window
    /// </summary>
    /// <returns>True if the window was closed</returns>
    private bool CloseWindow()
    {
        IntPtr hWnd = GetTargetWindow();
        if (!CanModifyWin(hWnd)) return false;
        DebugLogger.Info($"Close: hWnd: {hWnd:X8}");
        // PostMessage, not SendMessage: closing may pop a "save changes?" dialog,
        // which would otherwise block our hook until the user responds to it.
        RunDeferred(() => Win32.PostMessageW(hWnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
        return true;
    }

    /// <summary>
    /// Post work to the UI message loop so WH_MOUSE_LL returns immediately.
    /// </summary>
    private void RunDeferred(Action action)
    {
        if (IsDisposed) return;
        if (IsHandleCreated)
            BeginInvoke(action);
        else
            action();
    }

    /// <summary>
    /// Compute the resized rectangle for the active edge(s) of hitTest, optionally snapping those
    /// edges to the monitor work area.
    /// </summary>
    private static Rectangle ComputeResizedRect(Rectangle initRect, int deltaX, int deltaY, int hitTest, bool shouldSnap)
    {
        const int minSize = 100;

        bool movesLeft = hitTest is Win32.HTLEFT or Win32.HTTOPLEFT or Win32.HTBOTTOMLEFT;
        bool movesRight = hitTest is Win32.HTRIGHT or Win32.HTTOPRIGHT or Win32.HTBOTTOMRIGHT;
        bool movesTop = hitTest is Win32.HTTOP or Win32.HTTOPLEFT or Win32.HTTOPRIGHT;
        bool movesBottom = hitTest is Win32.HTBOTTOM or Win32.HTBOTTOMLEFT or Win32.HTBOTTOMRIGHT;

        int left = initRect.Left + (movesLeft ? deltaX : 0);
        int right = initRect.Right + (movesRight ? deltaX : 0);
        int top = initRect.Top + (movesTop ? deltaY : 0);
        int bottom = initRect.Bottom + (movesBottom ? deltaY : 0);

        if (shouldSnap)
        {
            var center = new Win32.POINT
            {
                X = (left + right) / 2,
                Y = (top + bottom) / 2
            };
            IntPtr hMonitor = Win32.MonitorFromPoint(center, Win32.MONITOR_DEFAULTTONEAREST);
            var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
            if (Win32.GetMonitorInfoW(hMonitor, ref mi))
            {
                var work = mi.rcWork;
                if (movesLeft && Math.Abs(left - work.Left) < SNAP_DISTANCE) left = work.Left;
                if (movesRight && Math.Abs(work.Right - right) < SNAP_DISTANCE) right = work.Right;
                if (movesTop && Math.Abs(top - work.Top) < SNAP_DISTANCE) top = work.Top;
                if (movesBottom && Math.Abs(work.Bottom - bottom) < SNAP_DISTANCE) bottom = work.Bottom;
            }
        }

        if (right - left < minSize)
        {
            if (movesLeft) left = right - minSize;
            else right = left + minSize;
        }

        if (bottom - top < minSize)
        {
            if (movesTop) top = bottom - minSize;
            else bottom = top + minSize;
        }

        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    /// <summary>
    /// Snap a window to the edges of the screen using SetWindowPos
    /// </summary>
    private static void SnapToEdges(ref Rectangle inOutRect)
    {
        Win32.POINT center = new Win32.POINT
        {
            X = inOutRect.Left + inOutRect.Width / 2,
            Y = inOutRect.Top + inOutRect.Height / 2
        };
        IntPtr hMonitor = Win32.MonitorFromPoint(center, Win32.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32.MONITORINFO();
        mi.cbSize = Marshal.SizeOf<Win32.MONITORINFO>();

        if (!Win32.GetMonitorInfoW(hMonitor, ref mi))
        {
            // DebugLogger.Warn($"[SnapToEdges] failed to find monitor for pos: ({center.X},{center.Y}), GetLastError={Marshal.GetLastWin32Error()}");
            return;
        }

        var work = mi.rcWork;
        int snapX = inOutRect.Left, snapY = inOutRect.Top;
        bool hasSnapX = false, hasSnapY = false;

        if (inOutRect.Left - work.Left < SNAP_DISTANCE)
        {
            snapX = work.Left;
            hasSnapX = true;
        }
        else if (work.Right - inOutRect.Right < SNAP_DISTANCE)
        {
            snapX = work.Right - inOutRect.Width;
            hasSnapX = true;
        }

        if (inOutRect.Top - work.Top < SNAP_DISTANCE)
        {
            snapY = work.Top;
            hasSnapY = true;
        }
        else if (work.Bottom - inOutRect.Bottom < SNAP_DISTANCE)
        {
            snapY = work.Bottom - inOutRect.Height;
            hasSnapY = true;
        }

        inOutRect.X = hasSnapX ? snapX : inOutRect.Left;
        inOutRect.Y = hasSnapY ? snapY : inOutRect.Top;
    }

    /// <summary>
    /// 8-direction resize hit-test using a 3x3 grid:
    /// outer middle-thirds select single-axis edge resize; center third falls back to 4 corners.
    /// </summary>
    private int ComputeResizeHitTest(IntPtr hWnd, Win32.POINT cursorScreen)
    {
        int w = Math.Max(1, _drag.InitRect.Width);
        int h = Math.Max(1, _drag.InitRect.Height);
        int relX = Math.Clamp(cursorScreen.X - _drag.InitRect.Left, 0, w);
        int relY = Math.Clamp(cursorScreen.Y - _drag.InitRect.Top, 0, h);

        // 3x3 thirds: 0 = left/top third, 1 = middle third, 2 = right/bottom third
        int col = relX * 3 < w ? 0 : (relX * 3 < w * 2 ? 1 : 2);
        int row = relY * 3 < h ? 0 : (relY * 3 < h * 2 ? 1 : 2);

        DebugLogger.Info(
            $"resize hit-test: rect=({_drag.InitRect.Left},{_drag.InitRect.Top}) {w}x{h} " +
            $"mouseRel=({relX},{relY}) cell=({row},{col})");

        if (col == 1 && row == 1)
        {
            bool left = relX < w / 2;
            bool top = relY < h / 2;
            return top
                ? (left ? Win32.HTTOPLEFT : Win32.HTTOPRIGHT)
                : (left ? Win32.HTBOTTOMLEFT : Win32.HTBOTTOMRIGHT);
        }

        return (row, col) switch
        {
            (0, 0) => Win32.HTTOPLEFT,
            (0, 1) => Win32.HTTOP,
            (0, 2) => Win32.HTTOPRIGHT,
            (1, 0) => Win32.HTLEFT,
            (1, 2) => Win32.HTRIGHT,
            (2, 0) => Win32.HTBOTTOMLEFT,
            (2, 1) => Win32.HTBOTTOM,
            _ => Win32.HTBOTTOMRIGHT,
        };
    }

    // Helpers

    private static bool IsKeyDown(byte vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsWinDown() => IsKeyDown(Win32.VK_LWIN) || IsKeyDown(Win32.VK_RWIN);

    /// <summary>
    /// Walk up to the root from WindowFromPoint to get the real top-level window.
    /// </summary>
    private static IntPtr RootWindowFromPoint(Win32.POINT pt)
    {
        IntPtr hWnd = Win32.WindowFromPoint(pt);
        return hWnd == IntPtr.Zero ? hWnd : Win32.GetAncestor(hWnd, Win32.GA_ROOT);
    }

    private IntPtr GetTargetWindow()
    {
        Win32.GetCursorPos(out var pt);
        IntPtr hWnd = RootWindowFromPoint(pt);
        DebugLogger.Info($"target window: ({pt.X},{pt.Y}) -> hWnd: {hWnd:X8}");
        return hWnd;
    }

    private bool IsZoomed(IntPtr hWnd) => Win32.IsZoomed(hWnd);

    private bool CanModifyWin(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;

        var sb = new StringBuilder(256);
        Win32.GetClassNameW(hWnd, sb, sb.Capacity);
        string winClass = sb.ToString();
        DebugLogger.Info($"can modify: class: \"{winClass}\"");

        if (winClass.Equals("Progman", StringComparison.OrdinalIgnoreCase)) return false;
        if (winClass.Equals("WorkerW", StringComparison.OrdinalIgnoreCase)) return false;
        if (winClass.Equals("XamlExplorerHostIslandWindow", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private string Hex8(int val) => $"0x{val:X8}";

    /// <summary>Load app.ico from the output directory next to the exe.</summary>
    private static Icon LoadAppIcon()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "app.ico");
        return File.Exists(path) ? new Icon(path) : SystemIcons.Shield;
    }

    // Cleanup
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        DebugLogger.Info("shutting down");
        base.OnFormClosing(e);
        _dragWorker?.End();
        CursorOverride.Restore();
        if (_mouseHookHandle != IntPtr.Zero) Win32.UnhookWindowsHookEx(_mouseHookHandle);
        if (_keyboardHookHandle != IntPtr.Zero) Win32.UnhookWindowsHookEx(_keyboardHookHandle);
        _trayIcon?.Dispose();
        DebugLogger.Info("WindowMover shut down");
    }
}
