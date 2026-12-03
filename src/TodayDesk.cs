using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ShapePath = System.Windows.Shapes.Path;
using WinShape = System.Windows.Shapes.Shape;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using WpfApplication = System.Windows.Application;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfMessageBox = System.Windows.MessageBox;

namespace TodayDesk
{
    public sealed class Subject
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public string FolderPath { get; set; }
        public string CreatedAt { get; set; }
        public List<Assignment> Assignments { get; set; }

        public Subject()
        {
            Id = Guid.NewGuid();
            Name = "";
            FolderPath = "";
            CreatedAt = DateTime.Now.ToString("o");
            Assignments = new List<Assignment>();
        }
    }

    public sealed class Assignment
    {
        public Guid Id { get; set; }
        public string Title { get; set; }
        public string Deadline { get; set; }
        public bool ManualComplete { get; set; }
        public bool ReopenedAfterAuto { get; set; }
        public string CompletedAt { get; set; }
        public string Note { get; set; }
        public string CreatedAt { get; set; }
        public List<StepItem> Steps { get; set; }

        public Assignment()
        {
            Id = Guid.NewGuid();
            Title = "";
            Deadline = "";
            Note = "";
            CreatedAt = DateTime.Now.ToString("o");
            Steps = new List<StepItem>();
        }
    }

    public sealed class StepItem
    {
        public Guid Id { get; set; }
        public string Text { get; set; }
        public bool IsDone { get; set; }
        public string Note { get; set; }

        public StepItem()
        {
            Id = Guid.NewGuid();
            Text = "";
            Note = "";
        }
    }

    public sealed class RecycleEntry
    {
        public Guid Id { get; set; }
        public string Kind { get; set; }
        public string Title { get; set; }
        public string OriginalSubjectId { get; set; }
        public string OriginalSubjectName { get; set; }
        public string OriginalAssignmentId { get; set; }
        public string OriginalAssignmentTitle { get; set; }
        public string DeletedAt { get; set; }
        public string PayloadJson { get; set; }

        public RecycleEntry()
        {
            Id = Guid.NewGuid();
            Kind = "";
            Title = "";
            OriginalSubjectId = "";
            OriginalSubjectName = "";
            OriginalAssignmentId = "";
            OriginalAssignmentTitle = "";
            DeletedAt = DateTime.Now.ToString("o");
            PayloadJson = "";
        }
    }

    public sealed class WindowSettings
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Topmost { get; set; }
        public bool Compact { get; set; }

        public WindowSettings()
        {
            Left = double.NaN;
            Top = double.NaN;
            Width = 360;
            Height = 520;
            Topmost = true;
            Compact = false;
        }
    }

    public sealed class AppState
    {
        public int SchemaVersion { get; set; }
        public List<Subject> Subjects { get; set; }
        public List<RecycleEntry> RecycleBin { get; set; }
        public WindowSettings Window { get; set; }
        public bool AutoStart { get; set; }

        public AppState()
        {
            SchemaVersion = 2;
            Subjects = new List<Subject>();
            RecycleBin = new List<RecycleEntry>();
            Window = new WindowSettings();
            AutoStart = true;
        }
    }

    internal sealed class LoadResult
    {
        public AppState State { get; set; }
        public bool IsFirstRun { get; set; }
        public string Warning { get; set; }
    }

    internal sealed class StateStore
    {
        private readonly JavaScriptSerializer serializer;

        public string DataDirectory { get; private set; }
        public string StatePath { get; private set; }
        public string BackupPath { get; private set; }
        public string InitializationWarning { get; private set; }

        public StateStore()
        {
            serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = Int32.MaxValue;
            string testDirectory = Environment.GetEnvironmentVariable("TODAYDESK_DATA_DIR");
            string preferredDirectory = String.IsNullOrWhiteSpace(testDirectory)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "今日课桌")
                : testDirectory;

            DataDirectory = preferredDirectory;
            try
            {
                Directory.CreateDirectory(DataDirectory);
            }
            catch (Exception preferredError)
            {
                string fallbackDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                try
                {
                    Directory.CreateDirectory(fallbackDirectory);
                    DataDirectory = fallbackDirectory;
                    InitializationWarning = "用户数据目录不可写，已切换到程序目录下的 data 文件夹。\r\n" + preferredError.Message;
                }
                catch
                {
                    InitializationWarning = "用户数据目录不可写，保存时可能失败。\r\n" + preferredError.Message;
                }
            }
            StatePath = Path.Combine(DataDirectory, "state.json");
            BackupPath = Path.Combine(DataDirectory, "state.json.bak");
        }

        public LoadResult Load()
        {
            var result = new LoadResult();
            result.Warning = InitializationWarning;
            try
            {
                Directory.CreateDirectory(DataDirectory);
            }
            catch (Exception ex)
            {
                result.State = CreateDefault();
                result.IsFirstRun = true;
                result.Warning = CombineWarnings(InitializationWarning, "无法创建数据目录，当前修改可能无法保存。\r\n" + ex.Message);
                return result;
            }

            if (!File.Exists(StatePath))
            {
                result.State = CreateDefault();
                result.IsFirstRun = true;
                return result;
            }

            try
            {
                result.State = ParseFile(StatePath);
                result.IsFirstRun = false;
                Normalize(result.State);
                return result;
            }
            catch (Exception primaryError)
            {
                PreserveCorruptCopy();
                if (File.Exists(BackupPath))
                {
                    try
                    {
                        result.State = ParseFile(BackupPath);
                        Normalize(result.State);
                        result.IsFirstRun = false;
                        result.Warning = CombineWarnings(InitializationWarning, "主数据文件损坏，已从最近备份恢复。损坏文件已保留。\r\n" + primaryError.Message);
                        return result;
                    }
                    catch
                    {
                    }
                }

                result.State = CreateDefault();
                result.IsFirstRun = false;
                result.Warning = CombineWarnings(InitializationWarning, "主数据和备份均无法读取，已保留损坏文件并打开空清单。\r\n" + primaryError.Message);
                return result;
            }
        }

        private static string CombineWarnings(string first, string second)
        {
            if (String.IsNullOrWhiteSpace(first))
            {
                return second;
            }
            if (String.IsNullOrWhiteSpace(second))
            {
                return first;
            }
            return first + "\r\n\r\n" + second;
        }

        public void Save(AppState state)
        {
            if (state == null)
            {
                return;
            }

            Directory.CreateDirectory(DataDirectory);
            Normalize(state);
            string json = serializer.Serialize(state);
            string tempPath = StatePath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));

            if (File.Exists(StatePath))
            {
                try
                {
                    File.Replace(tempPath, StatePath, BackupPath, true);
                }
                catch
                {
                    File.Copy(StatePath, BackupPath, true);
                    File.Copy(tempPath, StatePath, true);
                    File.Delete(tempPath);
                }
            }
            else
            {
                File.Move(tempPath, StatePath);
            }
        }

        public string Serialize(object value)
        {
            return serializer.Serialize(value);
        }

        public T Deserialize<T>(string json)
        {
            return serializer.Deserialize<T>(json);
        }

        private AppState ParseFile(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            AppState state = serializer.Deserialize<AppState>(json);
            if (state == null)
            {
                throw new InvalidDataException("数据文件内容为空。");
            }
            return state;
        }

        private void PreserveCorruptCopy()
        {
            try
            {
                string copyPath = Path.Combine(
                    DataDirectory,
                    "state.corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                File.Copy(StatePath, copyPath, false);
            }
            catch
            {
            }
        }

        private static AppState CreateDefault()
        {
            var state = new AppState();
            Rect area = SystemParameters.WorkArea;
            state.Window.Width = 360;
            state.Window.Height = Math.Min(520, Math.Max(440, area.Height - 220));
            state.Window.Left = Math.Max(area.Left + 20, area.Right - state.Window.Width - 24);
            state.Window.Top = Math.Max(area.Top + 20, area.Top + 64);
            return state;
        }

        private static void Normalize(AppState state)
        {
            if (state.Subjects == null)
            {
                state.Subjects = new List<Subject>();
            }
            if (state.RecycleBin == null)
            {
                state.RecycleBin = new List<RecycleEntry>();
            }
            if (state.Window == null)
            {
                state.Window = new WindowSettings();
            }
            if (state.SchemaVersion < 2)
            {
                state.Window.Width = 360;
                state.Window.Height = 520;
                state.SchemaVersion = 2;
            }
            if (double.IsNaN(state.Window.Width) || state.Window.Width < 320)
            {
                state.Window.Width = 360;
            }
            if (double.IsNaN(state.Window.Height) || state.Window.Height < 400)
            {
                state.Window.Height = 520;
            }

            foreach (Subject subject in state.Subjects)
            {
                if (subject.Id == Guid.Empty)
                {
                    subject.Id = Guid.NewGuid();
                }
                if (subject.Name == null)
                {
                    subject.Name = "";
                }
                if (subject.FolderPath == null)
                {
                    subject.FolderPath = "";
                }
                if (subject.Assignments == null)
                {
                    subject.Assignments = new List<Assignment>();
                }
                foreach (Assignment assignment in subject.Assignments)
                {
                    NormalizeAssignment(assignment);
                }
            }
        }

        internal static void NormalizeAssignment(Assignment assignment)
        {
            if (assignment.Id == Guid.Empty)
            {
                assignment.Id = Guid.NewGuid();
            }
            if (assignment.Title == null)
            {
                assignment.Title = "";
            }
            if (assignment.Deadline == null)
            {
                assignment.Deadline = "";
            }
            if (assignment.Note == null)
            {
                assignment.Note = "";
            }
            if (assignment.CreatedAt == null)
            {
                assignment.CreatedAt = DateTime.Now.ToString("o");
            }
            if (assignment.Steps == null)
            {
                assignment.Steps = new List<StepItem>();
            }
            foreach (StepItem step in assignment.Steps)
            {
                if (step.Id == Guid.Empty)
                {
                    step.Id = Guid.NewGuid();
                }
                if (step.Text == null)
                {
                    step.Text = "";
                }
                if (step.Note == null)
                {
                    step.Note = "";
                }
            }
        }
    }

    internal static class AutoStartManager
    {
        private const string ShortcutName = "今日课桌.lnk";

        public static void SetEnabled(bool enabled)
        {
            string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string shortcutPath = Path.Combine(startup, ShortcutName);
            if (!enabled)
            {
                if (File.Exists(shortcutPath))
                {
                    File.Delete(shortcutPath);
                }
                return;
            }

            string exePath = Assembly.GetExecutingAssembly().Location;
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("系统无法创建启动快捷方式。");
            }

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exePath) });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exePath + ",0" });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "今日课桌透明作业挂件" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
    }

    internal static class Theme
    {
        public static readonly FontFamily UiFont = new FontFamily("Microsoft YaHei UI");
        public static readonly FontFamily NumberFont = new FontFamily("Segoe UI Variable Display, Segoe UI");

        public static readonly SolidColorBrush Ink = MakeBrush(255, 250, 251, 252);
        public static readonly SolidColorBrush InkSoft = MakeBrush(238, 241, 244, 248);
        public static readonly SolidColorBrush Muted = MakeBrush(205, 216, 221, 227);
        public static readonly SolidColorBrush Hairline = MakeBrush(64, 255, 255, 255);
        public static readonly SolidColorBrush Accent = MakeBrush(255, 255, 177, 92);
        public static readonly SolidColorBrush AccentSoft = MakeBrush(48, 255, 177, 92);
        public static readonly SolidColorBrush Amber = MakeBrush(255, 255, 205, 117);
        public static readonly SolidColorBrush AmberSoft = MakeBrush(38, 255, 205, 117);
        public static readonly SolidColorBrush Danger = MakeBrush(255, 255, 139, 134);
        public static readonly SolidColorBrush DangerSoft = MakeBrush(40, 230, 83, 80);
        public static readonly SolidColorBrush Success = MakeBrush(255, 175, 232, 198);
        public static readonly SolidColorBrush SuccessSoft = MakeBrush(35, 84, 150, 119);
        public static readonly SolidColorBrush White = MakeBrush(255, 255, 255, 255);
        public static readonly SolidColorBrush ButtonTextOnAccent = MakeBrush(255, 255, 250, 242);
        public static readonly SolidColorBrush CheckMark = MakeBrush(255, 29, 31, 34);
        public static readonly SolidColorBrush Hover = MakeBrush(44, 255, 255, 255);
        public static readonly SolidColorBrush Pressed = MakeBrush(34, 255, 255, 255);
        public static readonly SolidColorBrush Input = MakeBrush(42, 8, 10, 13);
        public static readonly SolidColorBrush Highlight = MakeBrush(110, 255, 177, 92);

        public static LinearGradientBrush Glass()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(86, 31, 34, 41),
                WpfColor.FromArgb(40, 10, 12, 16),
                new Point(0, 0),
                new Point(1, 1));
            brush.GradientStops = new GradientStopCollection
            {
                new GradientStop(WpfColor.FromArgb(86, 31, 34, 41), 0.0),
                new GradientStop(WpfColor.FromArgb(62, 18, 21, 27), 0.48),
                new GradientStop(WpfColor.FromArgb(40, 10, 12, 16), 1.0)
            };
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush TopSheen()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(78, 255, 255, 255),
                WpfColor.FromArgb(0, 255, 255, 255),
                new Point(0, 0),
                new Point(0, 1));
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush TintGlass(byte red, byte green, byte blue)
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(92, red, green, blue),
                WpfColor.FromArgb(52, red, green, blue),
                new Point(0, 0),
                new Point(0, 1));
            brush.Freeze();
            return brush;
        }

        public static RadialGradientBrush Halo(byte red, byte green, byte blue, byte centerAlpha)
        {
            var brush = new RadialGradientBrush();
            brush.GradientOrigin = new Point(0.78, 0.18);
            brush.Center = new Point(0.78, 0.18);
            brush.RadiusX = 0.78;
            brush.RadiusY = 0.78;
            brush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(centerAlpha, red, green, blue), 0.0));
            brush.GradientStops.Add(new GradientStop(WpfColor.FromArgb((byte)(centerAlpha / 3), red, green, blue), 0.58));
            brush.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0, red, green, blue), 1.0));
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush AccentGlass()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(120, 255, 194, 91),
                WpfColor.FromArgb(52, 228, 105, 30),
                new Point(0, 0),
                new Point(0, 1));
            brush.GradientStops = new GradientStopCollection
            {
                new GradientStop(WpfColor.FromArgb(120, 255, 198, 99), 0.0),
                new GradientStop(WpfColor.FromArgb(88, 249, 139, 40), 0.54),
                new GradientStop(WpfColor.FromArgb(52, 228, 105, 30), 1.0)
            };
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush AccentGlassHover()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(138, 255, 210, 119),
                WpfColor.FromArgb(68, 237, 119, 35),
                new Point(0, 0),
                new Point(0, 1));
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush DangerGlass()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(205, 221, 91, 86),
                WpfColor.FromArgb(155, 157, 50, 48),
                new Point(0, 0),
                new Point(0, 1));
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush DialogGlass()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(128, 34, 37, 44),
                WpfColor.FromArgb(82, 12, 14, 18),
                new Point(0, 0),
                new Point(1, 1));
            brush.GradientStops = new GradientStopCollection
            {
                new GradientStop(WpfColor.FromArgb(128, 34, 37, 44), 0.0),
                new GradientStop(WpfColor.FromArgb(104, 20, 23, 29), 0.52),
                new GradientStop(WpfColor.FromArgb(82, 12, 14, 18), 1.0)
            };
            brush.Freeze();
            return brush;
        }

        public static LinearGradientBrush MenuGlass()
        {
            var brush = new LinearGradientBrush(
                WpfColor.FromArgb(166, 29, 32, 38),
                WpfColor.FromArgb(142, 16, 18, 22),
                new Point(0, 0),
                new Point(0, 1));
            brush.Freeze();
            return brush;
        }

        public static SolidColorBrush MakeBrush(byte alpha, byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(WpfColor.FromArgb(alpha, red, green, blue));
            brush.Freeze();
            return brush;
        }
    }

    public static class Program
    {
        private const string MutexName = "Local\\TodayDesk.Homework.Widget.v1";
        private const string ActivateEventName = "Local\\TodayDesk.Activate.v1";

        [STAThread]
        public static void Main()
        {
            bool createdNew;
            var mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                try
                {
                    using (EventWaitHandle activate = EventWaitHandle.OpenExisting(ActivateEventName))
                    {
                        activate.Set();
                    }
                }
                catch
                {
                }
                return;
            }

            EventWaitHandle activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            var application = new WpfApplication();
            application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            application.DispatcherUnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs args)
            {
                WpfMessageBox.Show(
                    "今日课桌遇到未处理的问题：\r\n" + args.Exception.Message,
                    "今日课桌",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                args.Handled = true;
            };

            try
            {
                var window = new MainWindow();
                var activationThread = new Thread(delegate()
                {
                    while (true)
                    {
                        if (!activationEvent.WaitOne())
                        {
                            break;
                        }
                        application.Dispatcher.BeginInvoke(new Action(window.RevealFromSecondInstance));
                    }
                });
                activationThread.IsBackground = true;
                activationThread.Name = "TodayDesk.Activation";
                activationThread.Start();

                application.Run(window);
                activationEvent.Set();
            }
            finally
            {
                activationEvent.Dispose();
                try
                {
                    mutex.ReleaseMutex();
                }
                catch
                {
                }
                mutex.Dispose();
            }
        }
    }

    internal sealed class AssignmentDialogResult
    {
        public string Title { get; set; }
        public string Deadline { get; set; }
        public List<string> InitialSteps { get; set; }

        public AssignmentDialogResult()
        {
            Title = "";
            Deadline = "";
            InitialSteps = new List<string>();
        }
    }

    internal sealed class DialogShell
    {
        public Window Window { get; set; }
        public StackPanel Body { get; set; }
        public StackPanel Footer { get; set; }
    }

    internal sealed class GlassMenuAction
    {
        public string Text { get; set; }
        public Action Action { get; set; }
        public bool IsDanger { get; set; }

        public GlassMenuAction(string text, Action action, bool isDanger)
        {
            Text = text;
            Action = action;
            IsDanger = isDanger;
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(
            IntPtr hwnd,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        private const uint MonitorDefaultToNearest = 2;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpNoSize = 0x0001;

        public static bool TryGetMonitorWorkArea(IntPtr hwnd, out RECT workArea)
        {
            IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = new MONITORINFO();
            info.cbSize = Marshal.SizeOf(info);
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                workArea = info.rcWork;
                return true;
            }
            workArea = new RECT();
            return false;
        }

        public static bool TryGetWindowBounds(IntPtr hwnd, out RECT bounds)
        {
            return GetWindowRect(hwnd, out bounds);
        }

        public static void SnapWindow(IntPtr hwnd, int left, int top, int width, int height, bool resize)
        {
            uint flags = SwpNoZOrder | SwpNoActivate;
            if (!resize)
            {
                flags |= SwpNoSize;
            }
            SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, flags);
        }

        public static void ActivateWindowByTitle(string title)
        {
            IntPtr handle = FindWindow(null, title);
            if (handle != IntPtr.Zero)
            {
                ShowWindowAsync(handle, 5);
                SetForegroundWindow(handle);
            }
        }

        public static void ReleaseIcon(IntPtr handle)
        {
            if (handle != IntPtr.Zero)
            {
                DestroyIcon(handle);
            }
        }
    }

    public sealed class MainWindow : Window
    {
        private const double MaxWindowWidth = 480;
        private const double MaxWindowHeight = 620;
        private const double CornerSnapDistance = 64;

        private readonly StateStore store;
        private AppState state;
        private readonly HashSet<string> openNotes;
        private readonly HashSet<string> openCompletedAssignments;
        private readonly DispatcherTimer saveTimer;
        private readonly DispatcherTimer statusTimer;
        private readonly DispatcherTimer clockTimer;
        private readonly Style quietButtonStyle;
        private readonly Style accentButtonStyle;
        private readonly Style linkButtonStyle;
        private readonly Style dangerButtonStyle;
        private readonly Style inputStyle;
        private readonly Style completionCheckStyle;
        private readonly Style stepCheckStyle;
        private Forms.NotifyIcon trayIcon;
        private Forms.ToolStripMenuItem trayPinItem;
        private Forms.ToolStripMenuItem trayStartItem;
        private bool isExiting;
        private bool suppressSizeSave;
        private bool showCompleted;
        private string pendingWarning;
        private string currentStatus;
        private DateTime lastClockDate;
        private ScrollViewer mainScroll;
        private TextBlock statusText;
        private Border statusBorder;
        private Drawing.Icon trayDrawingIcon;

        public MainWindow()
        {
            Title = "今日课桌";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowInTaskbar = true;
            MinWidth = 320;
            MinHeight = 400;
            MaxWidth = MaxWindowWidth;
            MaxHeight = Math.Max(400, Math.Min(MaxWindowHeight, SystemParameters.WorkArea.Height - 16));
            FontFamily = Theme.UiFont;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            store = new StateStore();
            LoadResult loaded = store.Load();
            state = loaded.State;
            pendingWarning = loaded.Warning;
            openNotes = new HashSet<string>();
            openCompletedAssignments = new HashSet<string>();
            lastClockDate = DateTime.Today;

            quietButtonStyle = CreateButtonStyle(false);
            accentButtonStyle = CreateButtonStyle(true);
            linkButtonStyle = CreateLinkButtonStyle();
            dangerButtonStyle = CreateDangerButtonStyle();
            inputStyle = CreateTextBoxStyle();
            completionCheckStyle = CreateCheckStyle(19);
            stepCheckStyle = CreateCheckStyle(16);

            saveTimer = new DispatcherTimer();
            saveTimer.Interval = TimeSpan.FromMilliseconds(650);
            saveTimer.Tick += delegate
            {
                saveTimer.Stop();
                SaveNow(false);
            };

            statusTimer = new DispatcherTimer();
            statusTimer.Interval = TimeSpan.FromSeconds(4.2);
            statusTimer.Tick += delegate
            {
                statusTimer.Stop();
                ShowStatus("");
            };

            clockTimer = new DispatcherTimer();
            clockTimer.Interval = TimeSpan.FromSeconds(30);
            clockTimer.Tick += delegate
            {
                if (DateTime.Today != lastClockDate)
                {
                    lastClockDate = DateTime.Today;
                    Rebuild();
                }
            };

            RestoreWindowSettings();
            Loaded += delegate
            {
                clockTimer.Start();
                bool testMode = Environment.GetEnvironmentVariable("TODAYDESK_TEST_MODE") == "1";
                if (!testMode && loaded.IsFirstRun)
                {
                    TryConfigureAutoStart(true, false);
                }
                else if (!testMode && state.AutoStart)
                {
                    TryConfigureAutoStart(true, false);
                }
                if (!String.IsNullOrWhiteSpace(pendingWarning))
                {
                    ShowStatus(pendingWarning, true);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        ShowGlassMessage(pendingWarning, "数据恢复提示", MessageBoxImage.Warning);
                        pendingWarning = null;
                    }));
                }
            };

            LocationChanged += delegate
            {
                if (state.Window.Compact)
                {
                    state.Window.Left = Left;
                    state.Window.Top = Top;
                    MarkDirty();
                }
                else
                {
                    CaptureWindowBounds(false);
                }
            };
            SizeChanged += delegate
            {
                if (!state.Window.Compact && !suppressSizeSave)
                {
                    CaptureWindowBounds(false);
                }
            };
            StateChanged += delegate
            {
                if (WindowState != WindowState.Normal)
                {
                    suppressSizeSave = true;
                    WindowState = WindowState.Normal;
                    Width = Math.Max(320, Math.Min(MaxWindowWidth, state.Window.Width));
                    Height = Math.Max(400, Math.Min(MaxWindowHeight, state.Window.Height));
                    suppressSizeSave = false;
                    ShowStatus("已阻止窗口最大化");
                }
            };
            Closing += OnWindowClosing;

            CreateTrayIcon();
            Rebuild();
        }

        public void RevealFromSecondInstance()
        {
            if (!IsVisible)
            {
                Show();
            }
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            Topmost = state.Window.Topmost;
        }

        private void RestoreWindowSettings()
        {
            Rect area = SystemParameters.WorkArea;
            double maxHeight = Math.Max(400, Math.Min(MaxWindowHeight, area.Height - 24));
            bool oversizedWidth = state.Window.Width > MaxWindowWidth;
            bool oversizedHeight = state.Window.Height > maxHeight;
            double width = oversizedWidth
                ? 360
                : Math.Max(320, Math.Min(MaxWindowWidth, state.Window.Width));
            double height = oversizedHeight
                ? Math.Min(520, maxHeight)
                : Math.Max(400, Math.Min(maxHeight, state.Window.Height));
            state.Window.Width = width;
            state.Window.Height = height;
            double left = double.IsNaN(state.Window.Left)
                ? Math.Max(area.Left + 16, area.Right - width - 24)
                : state.Window.Left;
            double top = double.IsNaN(state.Window.Top) ? area.Top + 48 : state.Window.Top;

            if (left > area.Right - 140 || left + width < area.Left + 140)
            {
                left = Math.Max(area.Left + 16, area.Right - width - 24);
            }
            if (top > area.Bottom - 100)
            {
                top = Math.Max(area.Top + 24, area.Bottom - height - 24);
            }

            Width = width;
            MaxWidth = MaxWindowWidth;
            MaxHeight = maxHeight;
            if (state.Window.Compact)
            {
                MinHeight = 92;
                Height = 136;
            }
            else
            {
                MinHeight = 400;
                Height = height;
            }
            Left = left;
            Top = top;
            Topmost = state.Window.Topmost;
        }

        private void CaptureWindowBounds(bool save)
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }
            if (state.Window.Compact)
            {
                state.Window.Left = Left;
                state.Window.Top = Top;
            }
            else
            {
                state.Window.Left = Left;
                state.Window.Top = Top;
                state.Window.Width = Math.Max(320, ActualWidth);
                state.Window.Height = Math.Max(400, ActualHeight);
            }
            if (save)
            {
                SaveNow(false);
            }
            else
            {
                MarkDirty();
            }
        }

        private void SnapToScreenTopRight()
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }

            IntPtr handle = new WindowInteropHelper(this).Handle;
            Native.RECT windowBounds;
            Native.RECT workArea;
            if (!Native.TryGetWindowBounds(handle, out windowBounds) ||
                !Native.TryGetMonitorWorkArea(handle, out workArea))
            {
                return;
            }

            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double threshold = CornerSnapDistance * scale;
            double dx = windowBounds.Right - workArea.Right;
            double dy = windowBounds.Top - workArea.Top;
            if (dx * dx + dy * dy > threshold * threshold)
            {
                return;
            }

            int width = Math.Max(1, windowBounds.Right - windowBounds.Left);
            int height = Math.Max(1, windowBounds.Bottom - windowBounds.Top);
            bool resize = false;
            if (width > workArea.Right - workArea.Left)
            {
                width = workArea.Right - workArea.Left;
                resize = true;
            }
            if (height > workArea.Bottom - workArea.Top)
            {
                height = workArea.Bottom - workArea.Top;
                resize = true;
            }

            int left = workArea.Right - width;
            int top = workArea.Top;
            Native.SnapWindow(handle, left, top, width, height, resize);

            Dispatcher.BeginInvoke(new Action(delegate
            {
                state.Window.Left = Left;
                state.Window.Top = Top;
                if (!state.Window.Compact)
                {
                    state.Window.Width = Math.Min(MaxWindowWidth, ActualWidth);
                    state.Window.Height = Math.Min(MaxWindowHeight, ActualHeight);
                }
                SaveNow(false);
                ShowStatus("已吸附到屏幕右上角");
            }), DispatcherPriority.Loaded);
        }

        private void Rebuild()
        {
            double scrollOffset = mainScroll == null ? 0 : mainScroll.VerticalOffset;
            mainScroll = null;
            statusText = null;
            statusBorder = null;

            if (state.Window.Compact)
            {
                Content = BuildCompactView();
            }
            else
            {
                Content = BuildExpandedView();
            }

            if (mainScroll != null && scrollOffset > 0)
            {
                double target = scrollOffset;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (mainScroll != null)
                    {
                        mainScroll.ScrollToVerticalOffset(Math.Min(target, mainScroll.ScrollableHeight));
                    }
                }), DispatcherPriority.Loaded);
            }
        }

        private UIElement BuildExpandedView()
        {
            Border surface;
            Grid shellHost = CreateShell(out surface);
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            surface.Child = root;

            UIElement header = BuildHeader(false);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            var scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Background = Brushes.Transparent;
            scroll.Padding = new Thickness(0);
            mainScroll = scroll;
            var content = new StackPanel();
            content.Margin = new Thickness(16, 0, 13, 6);
            BuildMainContent(content);
            scroll.Content = content;
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            UIElement footer = BuildFooter();
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            var resizer = new Thumb();
            resizer.Width = 20;
            resizer.Height = 20;
            resizer.HorizontalAlignment = HorizontalAlignment.Right;
            resizer.VerticalAlignment = VerticalAlignment.Bottom;
            resizer.Cursor = Cursors.SizeNWSE;
            resizer.Background = Brushes.Transparent;
            resizer.Opacity = 0;
            resizer.DragDelta += delegate(object sender, DragDeltaEventArgs args)
            {
                double areaHeight = SystemParameters.WorkArea.Height;
                Width = Math.Max(320, Math.Min(MaxWindowWidth, Width + args.HorizontalChange));
                Height = Math.Max(400, Math.Min(Math.Min(MaxWindowHeight, areaHeight - 24), Height + args.VerticalChange));
            };
            Grid.SetRowSpan(resizer, 3);
            root.Children.Add(resizer);

            return shellHost;
        }

        private Grid CreateShell(out Border surface)
        {
            var host = new Grid();
            var glass = new Border();
            glass.Margin = new Thickness(9);
            glass.CornerRadius = new CornerRadius(30);
            glass.Background = Theme.Glass();
            glass.Effect = new DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 6,
                Direction = 270,
                Color = WpfColor.FromArgb(115, 12, 18, 20),
                Opacity = 0.24
            };
            host.Children.Add(glass);
            AddLiquidGlassHighlights(host, 9, 30);

            surface = new Border();
            surface.Margin = new Thickness(9);
            surface.CornerRadius = new CornerRadius(30);
            surface.Background = Brushes.Transparent;
            surface.BorderBrush = Theme.MakeBrush(116, 255, 255, 255);
            surface.BorderThickness = new Thickness(1);
            host.Children.Add(surface);
            return host;
        }

        private void AddLiquidGlassHighlights(Grid host, double inset, double cornerRadius)
        {
            var halo = new Border();
            halo.Margin = new Thickness(inset + 2, inset + 1, inset + 2, inset + 1);
            halo.CornerRadius = new CornerRadius(cornerRadius - 2);
            halo.Background = Theme.Halo(255, 153, 63, 28);
            halo.IsHitTestVisible = false;
            host.Children.Add(halo);

            var sheen = new Border();
            sheen.Margin = new Thickness(inset + 2, inset + 1, inset + 2, 0);
            sheen.Height = 86;
            sheen.VerticalAlignment = VerticalAlignment.Top;
            sheen.CornerRadius = new CornerRadius(cornerRadius - 2);
            sheen.Background = Theme.TopSheen();
            sheen.IsHitTestVisible = false;
            host.Children.Add(sheen);

            var bevel = new Border();
            bevel.Margin = new Thickness(inset + 2, inset + 2, inset + 2, inset + 2);
            bevel.CornerRadius = new CornerRadius(cornerRadius - 2);
            bevel.BorderBrush = Theme.MakeBrush(46, 255, 255, 255);
            bevel.BorderThickness = new Thickness(0.8);
            bevel.IsHitTestVisible = false;
            host.Children.Add(bevel);

        }

        private UIElement BuildHeader(bool compact)
        {
            var outer = new Border();
            outer.Padding = compact
                ? new Thickness(16, 10, 12, 9)
                : new Thickness(18, 11, 13, 9);
            outer.Background = Brushes.Transparent;
            outer.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
            {
                if (args.ButtonState == MouseButtonState.Pressed)
                {
                    try
                    {
                        DragMove();
                        SnapToScreenTopRight();
                    }
                    catch
                    {
                    }
                }
            };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (compact)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            outer.Child = grid;

            var top = new Grid();
            var title = MakeText("今日课桌", 12, Theme.Muted, FontWeights.SemiBold);
            title.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(title);

            var actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            if (compact)
            {
                WpfButton expand = MakeButton("展开", false);
                expand.Foreground = Theme.Accent;
                expand.Click += delegate { ToggleCompact(); };
                actions.Children.Add(expand);
            }
            else
            {
                WpfButton pin = MakeButton(state.Window.Topmost ? "已置顶" : "置顶", false);
                pin.ToolTip = state.Window.Topmost ? "取消窗口置顶" : "让窗口保持在其他软件上方";
                pin.Click += delegate { ToggleTopmost(); };
                actions.Children.Add(pin);

                WpfButton compactButton = MakeButton("紧凑", false);
                compactButton.ToolTip = "收起为窄条";
                compactButton.Margin = new Thickness(5, 0, 0, 0);
                compactButton.Click += delegate { ToggleCompact(); };
                actions.Children.Add(compactButton);

                WpfButton hide = MakeButton("隐藏", false);
                hide.ToolTip = "隐藏到系统托盘";
                hide.Margin = new Thickness(5, 0, 0, 0);
                hide.Click += delegate { HideToTray(); };
                actions.Children.Add(hide);
            }
            top.Children.Add(actions);
            Grid.SetRow(top, 0);
            grid.Children.Add(top);

            var dateLine = new Grid();
            dateLine.Margin = new Thickness(0, 7, 0, 0);
            var dateStack = new StackPanel();
            dateStack.Orientation = Orientation.Horizontal;
            dateStack.VerticalAlignment = VerticalAlignment.Center;
            string dateText = string.Format("{0}年{1}月{2}日", DateTime.Today.Year, DateTime.Today.Month, DateTime.Today.Day);
            TextBlock date = MakeText(dateText, compact ? 17 : 20, Theme.Ink, FontWeights.SemiBold);
            date.FontFamily = Theme.NumberFont;
            dateStack.Children.Add(date);
            TextBlock weekday = MakeText(ChineseWeekday(DateTime.Today.DayOfWeek), 12, Theme.Accent, FontWeights.SemiBold);
            weekday.Margin = new Thickness(7, 3, 0, 0);
            dateStack.Children.Add(weekday);
            dateLine.Children.Add(dateStack);

            int activeCount = ActiveAssignmentCount();
            TextBlock count = MakeText(activeCount == 0 ? "今天清空啦" : string.Format("{0} 项未完成", activeCount), 12, Theme.Muted, FontWeights.Normal);
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.VerticalAlignment = VerticalAlignment.Center;
            dateLine.Children.Add(count);
            Grid.SetRow(dateLine, 1);
            grid.Children.Add(dateLine);

            if (compact)
            {
                Assignment next = NextAssignment();
                string nextText = next == null ? "没有待完成作业" : "最近：" + next.Title + "  " + DeadlineShort(next.Deadline);
                TextBlock nextLine = MakeText(nextText, 12, Theme.Muted, FontWeights.Normal);
                nextLine.Margin = new Thickness(0, 6, 0, 0);
                nextLine.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetRow(nextLine, 2);
                grid.Children.Add(nextLine);
            }

            return outer;
        }

        private void BuildMainContent(StackPanel content)
        {
            if (state.Subjects.Count == 0)
            {
                content.Children.Add(BuildEmptyState());
                return;
            }

            bool hasActive = false;
            foreach (Subject subject in state.Subjects)
            {
                List<Assignment> active = subject.Assignments
                    .Where(a => !IsComplete(a))
                    .OrderBy(a => DeadlineSortKey(a))
                    .ThenBy(a => a.CreatedAt)
                    .ToList();
                if (active.Count > 0)
                {
                    hasActive = true;
                }
                content.Children.Add(BuildSubjectSection(subject, active));
            }

            int totalAssignments = state.Subjects.Sum(s => s.Assignments.Count);
            if (!hasActive && totalAssignments > 0)
            {
                Border clear = new Border();
                clear.Margin = new Thickness(0, 6, 0, 10);
                clear.Padding = new Thickness(12, 10, 12, 10);
                clear.CornerRadius = new CornerRadius(14);
                clear.Background = Theme.TintGlass(84, 150, 119);
                clear.BorderBrush = Theme.MakeBrush(60, 255, 255, 255);
                clear.BorderThickness = new Thickness(1);
                clear.Child = MakeText("所有作业都完成了。可以给自己留一点空白。", 13, Theme.Success, FontWeights.Normal);
                content.Children.Add(clear);
            }

            if (showCompleted)
            {
                content.Children.Add(BuildCompletedSection());
            }

        }

        private UIElement BuildEmptyState()
        {
            var panel = new StackPanel();
            panel.Margin = new Thickness(2, 24, 2, 18);

            var rule = new Border();
            rule.Width = 44;
            rule.Height = 3;
            rule.CornerRadius = new CornerRadius(2);
            rule.Background = Theme.Accent;
            rule.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(rule);

            TextBlock title = MakeText("把这学期放上桌面", 18, Theme.Ink, FontWeights.SemiBold);
            title.Margin = new Thickness(0, 14, 0, 7);
            title.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(title);

            TextBlock copy = MakeText("添加第一个学科，再为它关联一个文件夹。作业、步骤和备注都会自动保存在本机。", 13, Theme.Muted, FontWeights.Normal);
            copy.LineHeight = 21;
            copy.MaxWidth = 300;
            copy.TextWrapping = TextWrapping.Wrap;
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(copy);

            WpfButton add = MakeButton("添加第一个学科", true);
            add.Margin = new Thickness(0, 16, 0, 0);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Click += delegate { AddSubject(); };
            panel.Children.Add(add);
            return panel;
        }

        private UIElement BuildSubjectSection(Subject subject, List<Assignment> active)
        {
            var section = new StackPanel();
            section.Margin = new Thickness(0, 3, 0, 8);

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var rail = new Border();
            rail.Width = 7;
            rail.Height = 7;
            rail.CornerRadius = new CornerRadius(3.5);
            rail.Background = Theme.Accent;
            rail.HorizontalAlignment = HorizontalAlignment.Left;
            rail.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rail, 0);
            header.Children.Add(rail);

            TextBlock name = MakeText(subject.Name, 15, Theme.Ink, FontWeights.SemiBold);
            name.Margin = new Thickness(3, 0, 0, 0);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(name, 1);
            header.Children.Add(name);

            WpfButton folder = BuildFolderButton(subject);
            Grid.SetColumn(folder, 2);
            header.Children.Add(folder);

            WpfButton menu = BuildSubjectMenuButton(subject);
            menu.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(menu, 3);
            header.Children.Add(menu);
            section.Children.Add(header);

            if (active.Count == 0)
            {
                TextBlock noActive = MakeText("这项学科暂时没有进行中的作业", 12, Theme.Muted, FontWeights.Normal);
                noActive.Margin = new Thickness(15, 5, 0, 3);
                section.Children.Add(noActive);
            }
            else
            {
                foreach (Assignment assignment in active)
                {
                    section.Children.Add(BuildAssignment(subject, assignment, false));
                }
            }

            WpfButton addAssignment = MakeButton("＋ 添加作业", false);
            addAssignment.HorizontalAlignment = HorizontalAlignment.Left;
            addAssignment.Margin = new Thickness(3, 4, 0, 0);
            addAssignment.Click += delegate { AddAssignment(subject); };
            section.Children.Add(addAssignment);

            var divider = new Border();
            divider.Height = 1;
            divider.Margin = new Thickness(0, 9, 0, 0);
            divider.Background = Theme.Hairline;
            section.Children.Add(divider);
            return section;
        }

        private WpfButton BuildFolderButton(Subject subject)
        {
            var button = MakeButton("", false);
            button.Width = 29;
            button.Height = 28;
            button.Padding = new Thickness(6);
            button.ToolTip = String.IsNullOrWhiteSpace(subject.FolderPath)
                ? "选择该学科的作业文件夹"
                : "打开文件夹：" + subject.FolderPath;
            AutomationProperties.SetName(button, "打开学科文件夹");

            var icon = new ShapePath();
            icon.Data = Geometry.Parse("M2,5 L8,5 L10,7 L20,7 C21.1,7 22,7.9 22,9 L22,18 C22,19.1 21.1,20 20,20 L2,20 C0.9,20 0,19.1 0,18 L0,7 C0,5.9 0.9,5 2,5 Z");
            icon.Stretch = Stretch.Uniform;
            icon.Width = 15;
            icon.Height = 13;
            icon.Fill = String.IsNullOrWhiteSpace(subject.FolderPath)
                ? Theme.MakeBrush(35, 218, 157, 48)
                : Theme.MakeBrush(22, 53, 59, 65);
            icon.Stroke = String.IsNullOrWhiteSpace(subject.FolderPath) ? Theme.Amber : Theme.InkSoft;
            icon.StrokeThickness = 1.25;
            icon.StrokeLineJoin = PenLineJoin.Round;
            button.Content = icon;
            button.Click += delegate { OpenOrChooseFolder(subject); };
            return button;
        }

        private WpfButton BuildSubjectMenuButton(Subject subject)
        {
            WpfButton button = MakeButton("⋯", false);
            button.Width = 28;
            button.Height = 28;
            button.Padding = new Thickness(4);
            button.ToolTip = "学科操作";
            AutomationProperties.SetName(button, "学科操作");
            button.Click += delegate
            {
                ShowGlassMenu(
                    button,
                    new GlassMenuAction("编辑学科名称", delegate { EditSubject(subject); }, false),
                    new GlassMenuAction("选择或更换文件夹", delegate { SelectFolder(subject); }, false),
                    new GlassMenuAction("将学科移入回收站", delegate { DeleteSubject(subject); }, true));
            };
            return button;
        }

        private UIElement BuildAssignment(Subject subject, Assignment assignment, bool completedContext)
        {
            var panel = new StackPanel();
            panel.Margin = new Thickness(8, 7, 0, 3);

            if (completedContext)
            {
                TextBlock subjectLabel = MakeText(subject.Name + " · 已完成", 12, Theme.Success, FontWeights.Normal);
                subjectLabel.Margin = new Thickness(27, 0, 0, 3);
                panel.Children.Add(subjectLabel);
            }

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bool complete = IsComplete(assignment);
            CheckBox completeCheck = new CheckBox();
            completeCheck.Style = completionCheckStyle;
            completeCheck.IsChecked = complete;
            completeCheck.VerticalAlignment = VerticalAlignment.Top;
            completeCheck.Margin = new Thickness(0, 1, 8, 0);
            completeCheck.ToolTip = complete ? "取消整项完成" : "手动标记整项完成";
            AutomationProperties.SetName(completeCheck, complete ? "取消整项完成" : "标记整项完成");
            completeCheck.Checked += delegate { SetAssignmentComplete(assignment, true); };
            completeCheck.Unchecked += delegate { SetAssignmentComplete(assignment, false); };
            Grid.SetColumn(completeCheck, 0);
            head.Children.Add(completeCheck);

            TextBlock title = MakeText(assignment.Title, 13.5, complete ? Theme.Muted : Theme.Ink, FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            title.VerticalAlignment = VerticalAlignment.Top;
            title.Margin = new Thickness(0, 0, 6, 0);
            if (complete)
            {
                title.TextDecorations = TextDecorations.Strikethrough;
            }
            Grid.SetColumn(title, 1);
            head.Children.Add(title);

            WpfButton menu = BuildAssignmentMenuButton(subject, assignment);
            Grid.SetColumn(menu, 2);
            head.Children.Add(menu);
            panel.Children.Add(head);

            var meta = new WrapPanel();
            meta.Margin = new Thickness(27, 4, 0, 0);

            Border deadline = BuildDeadlineBadge(assignment, complete);
            deadline.Margin = new Thickness(0, 0, 8, 5);
            meta.Children.Add(deadline);

            int doneSteps = assignment.Steps.Count(s => s.IsDone);
            string progressText = assignment.Steps.Count == 0 ? "无步骤" : string.Format("步骤 {0}/{1}", doneSteps, assignment.Steps.Count);
            TextBlock progress = MakeText(progressText, 12, Theme.Muted, FontWeights.Normal);
            progress.Margin = new Thickness(0, 4, 10, 5);
            progress.VerticalAlignment = VerticalAlignment.Center;
            meta.Children.Add(progress);

            bool assignmentNoteOpen = openNotes.Contains(AssignmentNoteKey(assignment));
            WpfButton noteButton = BuildNoteIconButton(
                "作业备注",
                !String.IsNullOrWhiteSpace(assignment.Note),
                assignmentNoteOpen,
                24,
                delegate { ToggleNote(AssignmentNoteKey(assignment)); });
            noteButton.Margin = new Thickness(0, 0, 0, 3);
            noteButton.ToolTip = assignmentNoteOpen ? "收起作业备注" : "展开作业备注";
            meta.Children.Add(noteButton);

            if (!complete)
            {
                WpfButton stepToggle = MakeButton("＋", false);
                stepToggle.Padding = new Thickness(6, 2, 6, 2);
                stepToggle.Margin = new Thickness(4, 0, 0, 3);
                stepToggle.ToolTip = "添加步骤";
                AutomationProperties.SetName(stepToggle, "添加步骤");
                stepToggle.Click += delegate { AddStep(assignment); };
                meta.Children.Add(stepToggle);
            }
            else
            {
                string expandKey = AssignmentExpandKey(assignment);
                bool expanded = openCompletedAssignments.Contains(expandKey);
                WpfButton expand = MakeButton(expanded ? "收起步骤" : "查看步骤", false);
                expand.Padding = new Thickness(7, 2, 7, 2);
                expand.Margin = new Thickness(4, 0, 0, 3);
                expand.Click += delegate
                {
                    if (openCompletedAssignments.Contains(expandKey))
                    {
                        openCompletedAssignments.Remove(expandKey);
                    }
                    else
                    {
                        openCompletedAssignments.Add(expandKey);
                    }
                    Rebuild();
                };
                meta.Children.Add(expand);
            }

            panel.Children.Add(meta);

            if (assignmentNoteOpen)
            {
                panel.Children.Add(BuildNoteEditor(
                    "作业备注",
                    assignment.Note,
                    delegate(string value) { assignment.Note = value; },
                    delegate { ToggleNote(AssignmentNoteKey(assignment)); }));
            }

            bool showSteps = !complete || openCompletedAssignments.Contains(AssignmentExpandKey(assignment));
            if (showSteps)
            {
                foreach (StepItem step in assignment.Steps)
                {
                    panel.Children.Add(BuildStep(assignment, step));
                }
            }

            return panel;
        }

        private WpfButton BuildAssignmentMenuButton(Subject subject, Assignment assignment)
        {
            WpfButton button = MakeButton("⋯", false);
            button.Width = 27;
            button.Height = 26;
            button.Padding = new Thickness(4);
            button.ToolTip = "作业操作";
            AutomationProperties.SetName(button, "作业操作");
            button.Click += delegate
            {
                ShowGlassMenu(
                    button,
                    new GlassMenuAction("编辑作业", delegate { EditAssignment(assignment); }, false),
                    new GlassMenuAction("添加步骤", delegate { AddStep(assignment); }, false),
                    new GlassMenuAction("移入回收站", delegate { DeleteAssignment(subject, assignment); }, true));
            };
            return button;
        }

        private void ShowGlassMenu(WpfButton anchor, params GlassMenuAction[] actions)
        {
            var popup = new Popup();
            popup.AllowsTransparency = true;
            popup.Placement = PlacementMode.Custom;
            popup.PlacementTarget = anchor;
            popup.StaysOpen = false;
            popup.PopupAnimation = PopupAnimation.Fade;

            var menuSurface = new Border();
            menuSurface.MinWidth = 174;
            menuSurface.Padding = new Thickness(5);
            menuSurface.CornerRadius = new CornerRadius(14);
            menuSurface.Background = Theme.MenuGlass();
            menuSurface.BorderBrush = Theme.MakeBrush(92, 255, 255, 255);
            menuSurface.BorderThickness = new Thickness(1);
            menuSurface.Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 5,
                Direction = 270,
                Color = WpfColor.FromArgb(125, 0, 0, 0),
                Opacity = 0.32
            };

            var menuStack = new StackPanel();
            bool addedDangerSeparator = false;
            foreach (GlassMenuAction item in actions)
            {
                if (item.IsDanger && !addedDangerSeparator)
                {
                    var separator = new Border();
                    separator.Height = 1;
                    separator.Margin = new Thickness(7, 4, 7, 4);
                    separator.Background = Theme.Hairline;
                    menuStack.Children.Add(separator);
                    addedDangerSeparator = true;
                }

                var itemButton = MakeButton(item.Text, false);
                itemButton.HorizontalContentAlignment = HorizontalAlignment.Left;
                itemButton.MinWidth = 162;
                itemButton.Padding = new Thickness(11, 7, 11, 7);
                itemButton.Background = Brushes.Transparent;
                itemButton.BorderThickness = new Thickness(0);
                itemButton.Foreground = item.IsDanger ? Theme.Danger : Theme.InkSoft;
                GlassMenuAction currentAction = item;
                itemButton.Click += delegate
                {
                    popup.IsOpen = false;
                    if (currentAction.Action != null)
                    {
                        Dispatcher.BeginInvoke(currentAction.Action, DispatcherPriority.Background);
                    }
                };
                menuStack.Children.Add(itemButton);
            }
            menuSurface.Child = menuStack;
            popup.Child = menuSurface;
            popup.CustomPopupPlacementCallback = delegate(Size popupSize, Size targetSize, Point offset)
            {
                return new[]
                {
                    new CustomPopupPlacement(
                        new Point(targetSize.Width - popupSize.Width, targetSize.Height + 6),
                        PopupPrimaryAxis.Horizontal),
                    new CustomPopupPlacement(
                        new Point(targetSize.Width - popupSize.Width, -popupSize.Height - 6),
                        PopupPrimaryAxis.Horizontal)
                };
            };
            popup.IsOpen = true;
        }

        private WpfButton BuildNoteIconButton(string label, bool hasNote, bool isOpen, double size, Action action)
        {
            WpfButton button = MakeButton("", false);
            button.Width = size;
            button.Height = size - 1;
            button.Padding = new Thickness(2);
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);

            var iconGrid = new Grid();
            var notePath = new ShapePath();
            notePath.Data = Geometry.Parse("M3,2 L14,2 L18,6 L18,18 L3,18 Z M14,2 L14,6 L18,6 M6,10 L15,10 M6,13 L12,13");
            notePath.Stretch = Stretch.Uniform;
            notePath.Width = size - 10;
            notePath.Height = size - 10;
            notePath.Stroke = isOpen ? Theme.Accent : Theme.InkSoft;
            notePath.StrokeThickness = 1.35;
            notePath.Fill = Brushes.Transparent;
            notePath.StrokeStartLineCap = PenLineCap.Round;
            notePath.StrokeEndLineCap = PenLineCap.Round;
            notePath.StrokeLineJoin = PenLineJoin.Round;
            notePath.HorizontalAlignment = HorizontalAlignment.Center;
            notePath.VerticalAlignment = VerticalAlignment.Center;
            iconGrid.Children.Add(notePath);

            if (hasNote)
            {
                var dot = new Border();
                dot.Width = 4;
                dot.Height = 4;
                dot.CornerRadius = new CornerRadius(2);
                dot.Background = Theme.Accent;
                dot.HorizontalAlignment = HorizontalAlignment.Right;
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(0, 2, 2, 0);
                iconGrid.Children.Add(dot);
            }

            button.Content = iconGrid;
            button.Click += delegate { action(); };
            return button;
        }

        private UIElement BuildStep(Assignment assignment, StepItem step)
        {
            var wrap = new StackPanel();
            wrap.Margin = new Thickness(27, 5, 0, 0);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            CheckBox check = new CheckBox();
            check.Style = stepCheckStyle;
            check.IsChecked = step.IsDone;
            check.VerticalAlignment = VerticalAlignment.Top;
            check.Margin = new Thickness(0, 1, 9, 0);
            check.ToolTip = step.IsDone ? "标记为未完成" : "完成这一步";
            AutomationProperties.SetName(check, check.ToolTip.ToString());
            check.Checked += delegate { SetStepDone(assignment, step, true); };
            check.Unchecked += delegate { SetStepDone(assignment, step, false); };
            Grid.SetColumn(check, 0);
            row.Children.Add(check);

            TextBlock text = MakeText(step.Text, 12.5, step.IsDone ? Theme.Muted : Theme.InkSoft, FontWeights.Normal);
            text.TextWrapping = TextWrapping.Wrap;
            if (step.IsDone)
            {
                text.TextDecorations = TextDecorations.Strikethrough;
            }
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            WpfButton note = BuildNoteIconButton(
                "步骤备注",
                !String.IsNullOrWhiteSpace(step.Note),
                openNotes.Contains(StepNoteKey(step)),
                21,
                delegate { ToggleNote(StepNoteKey(step)); });
            note.Margin = new Thickness(4, 0, 1, 0);
            note.ToolTip = openNotes.Contains(StepNoteKey(step)) ? "收起步骤备注" : "展开步骤备注";
            Grid.SetColumn(note, 2);
            row.Children.Add(note);

            WpfButton menu = MakeButton("⋯", false);
            menu.Width = 25;
            menu.Height = 23;
            menu.Padding = new Thickness(3);
            menu.FontSize = 13;
            menu.Click += delegate
            {
                ShowGlassMenu(
                    menu,
                    new GlassMenuAction("编辑步骤", delegate { EditStep(step); }, false),
                    new GlassMenuAction("删除步骤", delegate { DeleteStep(assignment, step); }, true));
            };
            Grid.SetColumn(menu, 3);
            row.Children.Add(menu);
            wrap.Children.Add(row);

            if (openNotes.Contains(StepNoteKey(step)))
            {
                wrap.Children.Add(BuildNoteEditor(
                    "步骤备注",
                    step.Note,
                    delegate(string value) { step.Note = value; },
                    delegate { ToggleNote(StepNoteKey(step)); }));
            }
            return wrap;
        }

        private UIElement BuildNoteEditor(string label, string initial, Action<string> update, Action close)
        {
            var border = new Border();
            border.Margin = new Thickness(27, 6, 0, 4);
            border.Padding = new Thickness(10, 8, 10, 9);
            border.CornerRadius = new CornerRadius(12);
            border.Background = Theme.MakeBrush(44, 255, 255, 255);
            border.BorderBrush = Theme.Hairline;
            border.BorderThickness = new Thickness(1);

            var stack = new StackPanel();
            var head = new Grid();
            TextBlock title = MakeText(label, 12, Theme.Muted, FontWeights.SemiBold);
            head.Children.Add(title);
            WpfButton collapse = MakeButton("收起", false);
            collapse.Padding = new Thickness(5, 1, 5, 1);
            collapse.HorizontalAlignment = HorizontalAlignment.Right;
            collapse.FontSize = 12;
            collapse.Click += delegate { close(); };
            head.Children.Add(collapse);
            stack.Children.Add(head);

            TextBox editor = CreateTextBox();
            editor.Text = initial ?? "";
            editor.Margin = new Thickness(0, 7, 0, 0);
            editor.MinHeight = 68;
            editor.MaxHeight = 150;
            editor.AcceptsReturn = true;
            editor.TextWrapping = TextWrapping.Wrap;
            editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            editor.TextChanged += delegate
            {
                update(editor.Text);
                MarkDirty();
            };
            editor.LostKeyboardFocus += delegate { SaveNow(false); };
            stack.Children.Add(editor);
            border.Child = stack;
            return border;
        }

        private Border BuildDeadlineBadge(Assignment assignment, bool complete)
        {
            DeadlineState deadlineState = GetDeadlineState(assignment);
            var border = new Border();
            border.CornerRadius = new CornerRadius(9);
            border.Padding = new Thickness(7, 2, 7, 2);
            border.VerticalAlignment = VerticalAlignment.Center;
            border.BorderThickness = new Thickness(0.8);
            border.BorderBrush = Theme.MakeBrush(68, 255, 255, 255);

            if (complete)
            {
                border.Background = Theme.TintGlass(84, 150, 119);
                border.Child = MakeText("已完成", 12, Theme.Success, FontWeights.SemiBold);
            }
            else if (deadlineState.Kind == "overdue")
            {
                border.Background = Theme.TintGlass(205, 73, 70);
                border.Child = MakeText(deadlineState.Text, 12, Theme.Danger, FontWeights.SemiBold);
            }
            else if (deadlineState.Kind == "today")
            {
                border.Background = Theme.TintGlass(255, 159, 66);
                border.Child = MakeText(deadlineState.Text, 12, Theme.Accent, FontWeights.SemiBold);
            }
            else if (deadlineState.Kind == "soon")
            {
                border.Background = Theme.TintGlass(218, 166, 54);
                border.Child = MakeText(deadlineState.Text, 12, Theme.Amber, FontWeights.SemiBold);
            }
            else
            {
                border.Background = Theme.TintGlass(80, 88, 94);
                border.Child = MakeText(deadlineState.Text, 12, Theme.Muted, FontWeights.Normal);
            }
            return border;
        }

        private UIElement BuildCompletedSection()
        {
            var section = new StackPanel();
            section.Margin = new Thickness(0, 7, 0, 10);

            List<KeyValuePair<Subject, Assignment>> completed = new List<KeyValuePair<Subject, Assignment>>();
            foreach (Subject subject in state.Subjects)
            {
                foreach (Assignment assignment in subject.Assignments.Where(IsComplete))
                {
                    completed.Add(new KeyValuePair<Subject, Assignment>(subject, assignment));
                }
            }
            completed = completed
                .OrderByDescending(pair => ParseDateTime(pair.Value.CompletedAt, DateTime.MinValue))
                .ToList();

            var titleRow = new Grid();
            TextBlock heading = MakeText(string.Format("已完成  {0}", completed.Count), 15, Theme.Ink, FontWeights.SemiBold);
            titleRow.Children.Add(heading);
            WpfButton close = MakeButton("收起", false);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Padding = new Thickness(7, 2, 7, 2);
            close.Click += delegate
            {
                showCompleted = false;
                Rebuild();
            };
            titleRow.Children.Add(close);
            section.Children.Add(titleRow);

            var divider = new Border();
            divider.Height = 1;
            divider.Margin = new Thickness(0, 9, 0, 3);
            divider.Background = Theme.Hairline;
            section.Children.Add(divider);

            if (completed.Count == 0)
            {
                TextBlock empty = MakeText("还没有完成项。", 12, Theme.Muted, FontWeights.Normal);
                empty.Margin = new Thickness(0, 10, 0, 0);
                section.Children.Add(empty);
            }
            else
            {
                foreach (KeyValuePair<Subject, Assignment> pair in completed)
                {
                    section.Children.Add(BuildAssignment(pair.Key, pair.Value, true));
                }
            }
            return section;
        }

        private UIElement BuildFooter()
        {
            var wrap = new StackPanel();
            var line = new Border();
            line.Height = 1;
            line.Background = Theme.Hairline;
            wrap.Children.Add(line);

            if (!String.IsNullOrWhiteSpace(currentStatus))
            {
                statusBorder = BuildStatusStrip();
                statusBorder.Margin = new Thickness(14, 6, 14, 0);
                wrap.Children.Add(statusBorder);
                statusText = FindFirstTextBlock(statusBorder);
            }

            var footer = new Grid();
            footer.Margin = new Thickness(13, 7, 11, 7);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            WpfButton add = MakeButton("＋ 学科", false);
            add.Click += delegate { AddSubject(); };
            Grid.SetColumn(add, 0);
            footer.Children.Add(add);

            int completeCount = state.Subjects.Sum(s => s.Assignments.Count(IsComplete));
            WpfButton completed = MakeButton(string.Format("已完成 {0}", completeCount), false);
            completed.Margin = new Thickness(5, 0, 0, 0);
            completed.Click += delegate
            {
                showCompleted = !showCompleted;
                Rebuild();
                if (showCompleted && mainScroll != null)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (mainScroll != null)
                        {
                            mainScroll.ScrollToEnd();
                        }
                    }), DispatcherPriority.Loaded);
                }
            };
            Grid.SetColumn(completed, 2);
            footer.Children.Add(completed);

            WpfButton recycle = MakeButton(string.Format("回收站 {0}", state.RecycleBin.Count), false);
            recycle.Margin = new Thickness(5, 0, 0, 0);
            recycle.Click += delegate { ShowRecycleBin(); };
            Grid.SetColumn(recycle, 3);
            footer.Children.Add(recycle);

            wrap.Children.Add(footer);
            return wrap;
        }

        private Border BuildStatusStrip()
        {
            var border = new Border();
            border.Padding = new Thickness(9, 6, 9, 6);
            border.CornerRadius = new CornerRadius(10);
            border.Background = Theme.MakeBrush(38, 255, 255, 255);
            var text = MakeText(currentStatus, 12, Theme.InkSoft, FontWeights.Normal);
            text.TextWrapping = TextWrapping.Wrap;
            border.Child = text;
            return border;
        }

        private UIElement BuildCompactView()
        {
            Border surface;
            Grid shellHost = CreateShell(out surface);
            surface.Padding = new Thickness(0);
            surface.Child = BuildHeader(true);
            return shellHost;
        }

        private void ToggleTopmost()
        {
            state.Window.Topmost = !state.Window.Topmost;
            Topmost = state.Window.Topmost;
            if (trayPinItem != null)
            {
                trayPinItem.Checked = state.Window.Topmost;
            }
            SaveNow(false);
            Rebuild();
            ShowStatus(state.Window.Topmost ? "窗口已置顶" : "窗口已取消置顶");
        }

        private void ToggleCompact()
        {
            if (!state.Window.Compact)
            {
                state.Window.Width = Math.Max(320, ActualWidth);
                state.Window.Height = Math.Max(400, ActualHeight);
                state.Window.Compact = true;
                suppressSizeSave = true;
                MinHeight = 92;
                Width = Math.Min(380, Math.Max(320, state.Window.Width));
                Height = 136;
                suppressSizeSave = false;
            }
            else
            {
                state.Window.Compact = false;
                suppressSizeSave = true;
                MinHeight = 400;
                Width = Math.Max(320, state.Window.Width);
                Height = Math.Max(400, state.Window.Height);
                suppressSizeSave = false;
            }
            SaveNow(false);
            Rebuild();
        }

        private void HideToTray()
        {
            SaveNow(false);
            Hide();
        }

        private void ShowFromTray()
        {
            RevealFromSecondInstance();
        }

        private void ToggleNote(string key)
        {
            if (openNotes.Contains(key))
            {
                openNotes.Remove(key);
            }
            else
            {
                openNotes.Add(key);
            }
            SaveNow(false);
            Rebuild();
        }

        private void SetStepDone(Assignment assignment, StepItem step, bool done)
        {
            step.IsDone = done;
            if (done)
            {
                assignment.ReopenedAfterAuto = false;
            }
            UpdateCompletionStamp(assignment);
            SaveAndRebuild("步骤状态已更新");
        }

        private void SetAssignmentComplete(Assignment assignment, bool complete)
        {
            if (complete)
            {
                assignment.ManualComplete = true;
                assignment.ReopenedAfterAuto = false;
            }
            else
            {
                assignment.ManualComplete = false;
                bool allDone = assignment.Steps.Count > 0 && assignment.Steps.All(s => s.IsDone);
                assignment.ReopenedAfterAuto = allDone;
            }
            UpdateCompletionStamp(assignment);
            SaveAndRebuild(complete ? "已移入完成区" : "已放回进行中");
        }

        private void UpdateCompletionStamp(Assignment assignment)
        {
            if (IsComplete(assignment))
            {
                if (String.IsNullOrWhiteSpace(assignment.CompletedAt))
                {
                    assignment.CompletedAt = DateTime.Now.ToString("o");
                }
            }
            else
            {
                assignment.CompletedAt = "";
            }
        }

        private void SaveAndRebuild(string status)
        {
            SaveNow(false);
            Rebuild();
            if (!String.IsNullOrWhiteSpace(status))
            {
                ShowStatus(status);
            }
        }

        private void AddSubject()
        {
            string name = ShowTextPrompt("添加学科", "学科名称", "", "例如：高等数学");
            if (String.IsNullOrWhiteSpace(name))
            {
                return;
            }
            var subject = new Subject();
            subject.Name = name.Trim();
            state.Subjects.Add(subject);
            SaveAndRebuild("已添加学科");
        }

        private void EditSubject(Subject subject)
        {
            string name = ShowTextPrompt("编辑学科", "学科名称", subject.Name, "");
            if (String.IsNullOrWhiteSpace(name))
            {
                return;
            }
            subject.Name = name.Trim();
            SaveAndRebuild("学科名称已更新");
        }

        private void SelectFolder(Subject subject)
        {
            using (var dialog = new Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择“" + subject.Name + "”的作业文件夹";
                dialog.ShowNewFolderButton = true;
                if (!String.IsNullOrWhiteSpace(subject.FolderPath) && Directory.Exists(subject.FolderPath))
                {
                    dialog.SelectedPath = subject.FolderPath;
                }
                if (dialog.ShowDialog() == Forms.DialogResult.OK)
                {
                    subject.FolderPath = dialog.SelectedPath;
                    SaveAndRebuild("文件夹已关联");
                }
            }
        }

        private void OpenOrChooseFolder(Subject subject)
        {
            if (String.IsNullOrWhiteSpace(subject.FolderPath))
            {
                SelectFolder(subject);
                return;
            }
            if (!Directory.Exists(subject.FolderPath))
            {
                bool relink = ShowGlassConfirm(
                    "文件夹不可用",
                    "这个文件夹已不存在：\r\n" + subject.FolderPath + "\r\n\r\n要重新选择吗？",
                    "重新选择",
                    false,
                    this);
                if (relink)
                {
                    SelectFolder(subject);
                }
                return;
            }

            try
            {
                var info = new ProcessStartInfo();
                info.FileName = "explorer.exe";
                info.Arguments = "\"" + subject.FolderPath + "\"";
                info.UseShellExecute = true;
                Process.Start(info);
            }
            catch (Exception ex)
            {
                ShowGlassMessage("无法打开文件夹。\r\n" + ex.Message, "打开失败", MessageBoxImage.Error);
            }
        }

        private void AddAssignment(Subject subject)
        {
            AssignmentDialogResult result = ShowAssignmentDialog(null);
            if (result == null)
            {
                return;
            }
            var assignment = new Assignment();
            assignment.Title = result.Title;
            assignment.Deadline = result.Deadline;
            foreach (string stepText in result.InitialSteps)
            {
                var step = new StepItem();
                step.Text = stepText;
                assignment.Steps.Add(step);
            }
            subject.Assignments.Add(assignment);
            SaveAndRebuild("已添加作业");
        }

        private void EditAssignment(Assignment assignment)
        {
            AssignmentDialogResult result = ShowAssignmentDialog(assignment);
            if (result == null)
            {
                return;
            }
            assignment.Title = result.Title;
            assignment.Deadline = result.Deadline;
            SaveAndRebuild("作业已更新");
        }

        private void AddStep(Assignment assignment)
        {
            string text = ShowTextPrompt("添加步骤", "步骤内容", "", "例如：整理第 3 题错因");
            if (String.IsNullOrWhiteSpace(text))
            {
                return;
            }
            var step = new StepItem();
            step.Text = text.Trim();
            assignment.Steps.Add(step);
            assignment.ReopenedAfterAuto = false;
            UpdateCompletionStamp(assignment);
            SaveAndRebuild("已添加步骤");
        }

        private void EditStep(StepItem step)
        {
            string text = ShowTextPrompt("编辑步骤", "步骤内容", step.Text, "");
            if (String.IsNullOrWhiteSpace(text))
            {
                return;
            }
            step.Text = text.Trim();
            SaveAndRebuild("步骤已更新");
        }

        private void DeleteSubject(Subject subject)
        {
            bool confirmed = ShowGlassConfirm(
                "移入回收站",
                "将“" + subject.Name + "”及其中的全部作业移入回收站？\r\n\r\n之后仍可从这里恢复。",
                "移入回收站",
                false,
                this);
            if (!confirmed)
            {
                return;
            }

            var entry = new RecycleEntry();
            entry.Kind = "subject";
            entry.Title = subject.Name;
            entry.OriginalSubjectId = subject.Id.ToString();
            entry.OriginalSubjectName = subject.Name;
            entry.PayloadJson = store.Serialize(subject);
            state.RecycleBin.Add(entry);
            state.Subjects.Remove(subject);
            SaveAndRebuild("学科已移入回收站");
        }

        private void DeleteAssignment(Subject subject, Assignment assignment)
        {
            var entry = new RecycleEntry();
            entry.Kind = "assignment";
            entry.Title = assignment.Title;
            entry.OriginalSubjectId = subject.Id.ToString();
            entry.OriginalSubjectName = subject.Name;
            entry.OriginalAssignmentId = assignment.Id.ToString();
            entry.OriginalAssignmentTitle = assignment.Title;
            entry.PayloadJson = store.Serialize(assignment);
            state.RecycleBin.Add(entry);
            subject.Assignments.Remove(assignment);
            SaveAndRebuild("作业已移入回收站");
        }

        private void DeleteStep(Assignment assignment, StepItem step)
        {
            RecycleEntry entry = CreateStepRecycleEntry(assignment, step);
            state.RecycleBin.Add(entry);
            assignment.Steps.Remove(step);
            UpdateCompletionStamp(assignment);
            SaveAndRebuild("步骤已移入回收站");
        }

        private RecycleEntry CreateStepRecycleEntry(Assignment assignment, StepItem step)
        {
            Subject subject = FindSubjectForAssignment(assignment);
            var entry = new RecycleEntry();
            entry.Kind = "step";
            entry.Title = step.Text;
            entry.OriginalSubjectId = subject == null ? "" : subject.Id.ToString();
            entry.OriginalSubjectName = subject == null ? "" : subject.Name;
            entry.OriginalAssignmentId = assignment.Id.ToString();
            entry.OriginalAssignmentTitle = assignment.Title;
            entry.PayloadJson = store.Serialize(step);
            return entry;
        }

        private Subject FindSubjectForAssignment(Assignment assignment)
        {
            return state.Subjects.FirstOrDefault(s => s.Assignments.Any(a => a.Id == assignment.Id));
        }

        private void ShowRecycleBin()
        {
            DialogShell shell = CreateDialogShell("回收站", 590, 540);
            shell.Window.ShowInTaskbar = false;

            var clear = MakeButton("清空回收站", true);
            clear.Style = dangerButtonStyle;
            clear.Click += delegate { ClearRecycleBin(shell); };
            shell.Footer.Children.Add(clear);

            WpfButton close = MakeButton("关闭", false);
            close.Margin = new Thickness(8, 0, 0, 0);
            close.Click += delegate { shell.Window.Close(); };
            shell.Footer.Children.Add(close);

            PopulateRecycleDialog(shell);
            shell.Window.ShowDialog();
        }

        private void PopulateRecycleDialog(DialogShell shell)
        {
            shell.Body.Children.Clear();
            TextBlock intro = MakeText("这里只收纳你删除的学科、作业和步骤。清理前都可以恢复。", 12, Theme.Muted, FontWeights.Normal);
            intro.TextWrapping = TextWrapping.Wrap;
            intro.Margin = new Thickness(0, 0, 0, 13);
            shell.Body.Children.Add(intro);

            if (state.RecycleBin.Count == 0)
            {
                TextBlock empty = MakeText("回收站是空的。", 15, Theme.Ink, FontWeights.SemiBold);
                empty.Margin = new Thickness(0, 28, 0, 0);
                shell.Body.Children.Add(empty);
                TextBlock help = MakeText("删除的内容会保存在这里，不会自动清理。", 12, Theme.Muted, FontWeights.Normal);
                help.Margin = new Thickness(0, 7, 0, 0);
                shell.Body.Children.Add(help);
                return;
            }

            foreach (RecycleEntry entry in state.RecycleBin.OrderByDescending(e => ParseDateTime(e.DeletedAt, DateTime.MinValue)).ToList())
            {
                shell.Body.Children.Add(BuildRecycleRow(shell, entry));
            }
        }

        private UIElement BuildRecycleRow(DialogShell shell, RecycleEntry entry)
        {
            var border = new Border();
            border.Margin = new Thickness(0, 0, 0, 8);
            border.Padding = new Thickness(12, 10, 10, 10);
            border.CornerRadius = new CornerRadius(10);
            border.Background = Theme.MakeBrush(45, 255, 255, 255);
            border.BorderBrush = Theme.Hairline;
            border.BorderThickness = new Thickness(1);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var textStack = new StackPanel();
            TextBlock title = MakeText(entry.Title, 13, Theme.Ink, FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            textStack.Children.Add(title);
            string kind = entry.Kind == "subject" ? "学科" : (entry.Kind == "assignment" ? "作业" : "步骤");
            string context = entry.Kind == "step"
                ? " · 属于 " + entry.OriginalAssignmentTitle
                : (entry.Kind == "assignment" ? " · " + entry.OriginalSubjectName : "");
            DateTime deleted = ParseDateTime(entry.DeletedAt, DateTime.Now);
            TextBlock meta = MakeText(string.Format("{0}{1} · {2} 删除", kind, context, deleted.ToString("M月d日 HH:mm")), 12, Theme.Muted, FontWeights.Normal);
            meta.Margin = new Thickness(0, 4, 0, 0);
            meta.TextWrapping = TextWrapping.Wrap;
            textStack.Children.Add(meta);
            Grid.SetColumn(textStack, 0);
            grid.Children.Add(textStack);

            WpfButton restore = MakeButton("恢复", false);
            restore.Margin = new Thickness(8, 0, 0, 0);
            restore.Click += delegate
            {
                if (RestoreRecycleEntry(entry, shell.Window))
                {
                    PopulateRecycleDialog(shell);
                }
            };
            Grid.SetColumn(restore, 1);
            grid.Children.Add(restore);

            WpfButton delete = MakeButton("永久删除", false);
            delete.Margin = new Thickness(6, 0, 0, 0);
            delete.Foreground = Theme.Danger;
            delete.Click += delegate
            {
                bool confirmed = ShowGlassConfirm(
                    "永久删除",
                    "永久删除“" + entry.Title + "”？此操作无法撤销。",
                    "永久删除",
                    true,
                    shell.Window);
                if (confirmed)
                {
                    state.RecycleBin.Remove(entry);
                    SaveNow(false);
                    Rebuild();
                    PopulateRecycleDialog(shell);
                }
            };
            Grid.SetColumn(delete, 2);
            grid.Children.Add(delete);

            border.Child = grid;
            return border;
        }

        private bool RestoreRecycleEntry(RecycleEntry entry, Window owner)
        {
            try
            {
                if (entry.Kind == "subject")
                {
                    Subject subject = store.Deserialize<Subject>(entry.PayloadJson);
                    if (subject == null)
                    {
                        throw new InvalidDataException("学科快照为空。");
                    }
                    if (state.Subjects.Any(s => s.Id == subject.Id))
                    {
                        subject.Id = Guid.NewGuid();
                    }
                    if (subject.Assignments == null)
                    {
                        subject.Assignments = new List<Assignment>();
                    }
                    foreach (Assignment assignment in subject.Assignments)
                    {
                        StateStore.NormalizeAssignment(assignment);
                    }
                    state.Subjects.Add(subject);
                }
                else if (entry.Kind == "assignment")
                {
                    Guid subjectId;
                    if (!Guid.TryParse(entry.OriginalSubjectId, out subjectId))
                    {
                        throw new InvalidDataException("原始学科信息不完整。");
                    }
                    Subject subject = state.Subjects.FirstOrDefault(s => s.Id == subjectId);
                    if (subject == null)
                    {
                        ShowGlassMessage(
                            "所属学科已不在当前清单中。\r\n请先在回收站恢复该学科，再恢复这份作业。",
                            "无法恢复作业",
                            MessageBoxImage.Information,
                            owner);
                        return false;
                    }
                    Assignment assignment = store.Deserialize<Assignment>(entry.PayloadJson);
                    if (assignment == null)
                    {
                        throw new InvalidDataException("作业快照为空。");
                    }
                    StateStore.NormalizeAssignment(assignment);
                    if (subject.Assignments.Any(a => a.Id == assignment.Id))
                    {
                        assignment.Id = Guid.NewGuid();
                    }
                    subject.Assignments.Add(assignment);
                }
                else
                {
                    Guid subjectId;
                    Guid assignmentId;
                    Guid.TryParse(entry.OriginalSubjectId, out subjectId);
                    if (!Guid.TryParse(entry.OriginalAssignmentId, out assignmentId))
                    {
                        throw new InvalidDataException("原始作业信息不完整。");
                    }
                    Subject subject = state.Subjects.FirstOrDefault(s => s.Id == subjectId);
                    Assignment assignment = subject == null ? null : subject.Assignments.FirstOrDefault(a => a.Id == assignmentId);
                    if (assignment == null)
                    {
                        ShowGlassMessage(
                            "所属作业已不在当前清单中。\r\n请先恢复学科和作业，再恢复这个步骤。",
                            "无法恢复步骤",
                            MessageBoxImage.Information,
                            owner);
                        return false;
                    }
                    StepItem step = store.Deserialize<StepItem>(entry.PayloadJson);
                    if (step == null)
                    {
                        throw new InvalidDataException("步骤快照为空。");
                    }
                    if (assignment.Steps.Any(s => s.Id == step.Id))
                    {
                        step.Id = Guid.NewGuid();
                    }
                    assignment.Steps.Add(step);
                    assignment.ReopenedAfterAuto = false;
                    UpdateCompletionStamp(assignment);
                }

                state.RecycleBin.Remove(entry);
                SaveNow(false);
                Rebuild();
                ShowStatus("已从回收站恢复");
                return true;
            }
            catch (Exception ex)
            {
                ShowGlassMessage(
                    "无法恢复这一项。\r\n" + ex.Message,
                    "恢复失败",
                    MessageBoxImage.Error,
                    owner);
                return false;
            }
        }

        private void ClearRecycleBin(DialogShell shell)
        {
            if (state.RecycleBin.Count == 0)
            {
                return;
            }
            bool confirmed = ShowGlassConfirm(
                "清空回收站",
                "永久清空回收站中的 " + state.RecycleBin.Count + " 项内容？\r\n\r\n此操作无法撤销。",
                "清空回收站",
                true,
                shell.Window);
            if (!confirmed)
            {
                return;
            }
            state.RecycleBin.Clear();
            SaveNow(false);
            Rebuild();
            PopulateRecycleDialog(shell);
        }

        private AssignmentDialogResult ShowAssignmentDialog(Assignment existing)
        {
            bool editing = existing != null;
            DialogShell shell = CreateDialogShell(editing ? "编辑作业" : "添加作业", 470, editing ? 350 : 510);

            TextBlock titleLabel = MakeText("作业名称", 12, Theme.Muted, FontWeights.SemiBold);
            shell.Body.Children.Add(titleLabel);
            TextBox title = CreateTextBox();
            title.Text = editing ? existing.Title : "";
            title.Margin = new Thickness(0, 6, 0, 14);
            title.MaxLength = 120;
            shell.Body.Children.Add(title);

            TextBlock deadlineLabel = MakeText("截止日期", 12, Theme.Muted, FontWeights.SemiBold);
            shell.Body.Children.Add(deadlineLabel);
            TextBox deadlineText = CreateTextBox();
            deadlineText.Text = editing ? existing.Deadline : "";
            deadlineText.Margin = new Thickness(0, 6, 0, 0);
            deadlineText.ToolTip = "格式：YYYY-MM-DD；可以留空";
            shell.Body.Children.Add(deadlineText);

            var dateActions = new StackPanel();
            dateActions.Orientation = Orientation.Horizontal;
            dateActions.Margin = new Thickness(0, 7, 0, 0);
            WpfButton todayButton = MakeButton("今天", false);
            todayButton.Padding = new Thickness(8, 3, 8, 3);
            todayButton.Click += delegate { deadlineText.Text = DateTime.Today.ToString("yyyy-MM-dd"); };
            dateActions.Children.Add(todayButton);
            WpfButton clearDate = MakeButton("清除日期", false);
            clearDate.Margin = new Thickness(5, 0, 0, 0);
            clearDate.Padding = new Thickness(8, 3, 8, 3);
            clearDate.Click += delegate { deadlineText.Text = ""; };
            dateActions.Children.Add(clearDate);
            shell.Body.Children.Add(dateActions);

            TextBlock deadlineHelp = MakeText("格式 YYYY-MM-DD，可以留空；到期当天不算逾期。", 12, Theme.Muted, FontWeights.Normal);
            deadlineHelp.Margin = new Thickness(0, 7, 0, 14);
            shell.Body.Children.Add(deadlineHelp);

            TextBox steps = null;
            if (!editing)
            {
                TextBlock stepLabel = MakeText("初始步骤", 12, Theme.Muted, FontWeights.SemiBold);
                shell.Body.Children.Add(stepLabel);
                steps = CreateTextBox();
                steps.Margin = new Thickness(0, 6, 0, 4);
                steps.MinHeight = 110;
                steps.AcceptsReturn = true;
                steps.TextWrapping = TextWrapping.Wrap;
                steps.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                steps.ToolTip = "每行会生成一个可勾选的步骤";
                shell.Body.Children.Add(steps);
                TextBlock stepsHelp = MakeText("每行一个步骤，保存后也可以继续添加。", 12, Theme.Muted, FontWeights.Normal);
                shell.Body.Children.Add(stepsHelp);
            }

            AssignmentDialogResult result = null;
            WpfButton cancel = MakeButton("取消", false);
            cancel.Click += delegate { shell.Window.Close(); };
            shell.Footer.Children.Add(cancel);

            WpfButton save = MakeButton(editing ? "保存" : "添加", true);
            save.Margin = new Thickness(8, 0, 0, 0);
            save.Click += delegate
            {
                string cleanTitle = (title.Text ?? "").Trim();
                if (String.IsNullOrWhiteSpace(cleanTitle))
                {
                    ShowGlassMessage("请填写作业名称。", "还差一个作业名称", MessageBoxImage.Information, shell.Window);
                    title.Focus();
                    return;
                }
                result = new AssignmentDialogResult();
                result.Title = cleanTitle;
                string deadlineValue = (deadlineText.Text ?? "").Trim();
                DateTime parsedDeadline = DateTime.MinValue;
                if (!String.IsNullOrWhiteSpace(deadlineValue) && !TryParseUserDate(deadlineValue, out parsedDeadline))
                {
                    ShowGlassMessage(
                        "日期格式无法识别。\r\n请使用 YYYY-MM-DD，例如 2026-12-08。",
                        "检查截止日期",
                        MessageBoxImage.Warning);
                    deadlineText.Focus();
                    return;
                }
                result.Deadline = String.IsNullOrWhiteSpace(deadlineValue)
                    ? ""
                    : parsedDeadline.ToString("yyyy-MM-dd");
                if (steps != null)
                {
                    foreach (string line in (steps.Text ?? "").Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string clean = line.Trim();
                        if (clean.Length > 0)
                        {
                            result.InitialSteps.Add(clean);
                        }
                    }
                }
                shell.Window.DialogResult = true;
            };
            shell.Footer.Children.Add(save);

            title.Focus();
            shell.Window.ShowDialog();
            return result;
        }

        private string ShowTextPrompt(string heading, string label, string initial, string placeholder)
        {
            DialogShell shell = CreateDialogShell(heading, 430, 265);
            TextBlock titleLabel = MakeText(label, 12, Theme.Muted, FontWeights.SemiBold);
            shell.Body.Children.Add(titleLabel);

            TextBox input = CreateTextBox();
            input.Text = initial ?? "";
            input.Margin = new Thickness(0, 7, 0, 0);
            input.MaxLength = 160;
            if (!String.IsNullOrWhiteSpace(placeholder) && String.IsNullOrWhiteSpace(initial))
            {
                input.ToolTip = placeholder;
            }
            shell.Body.Children.Add(input);

            if (!String.IsNullOrWhiteSpace(placeholder))
            {
                TextBlock hint = MakeText(placeholder, 12, Theme.Muted, FontWeights.Normal);
                hint.Margin = new Thickness(0, 7, 0, 0);
                shell.Body.Children.Add(hint);
            }

            string result = null;
            WpfButton cancel = MakeButton("取消", false);
            cancel.Click += delegate { shell.Window.Close(); };
            shell.Footer.Children.Add(cancel);

            WpfButton save = MakeButton("保存", true);
            save.Margin = new Thickness(8, 0, 0, 0);
            save.Click += delegate
            {
                string clean = (input.Text ?? "").Trim();
                if (String.IsNullOrWhiteSpace(clean))
                {
                    ShowGlassMessage("内容不能为空。", "还没有填写内容", MessageBoxImage.Information, shell.Window);
                    input.Focus();
                    return;
                }
                result = clean;
                shell.Window.DialogResult = true;
            };
            shell.Footer.Children.Add(save);

            input.Focus();
            shell.Window.ShowDialog();
            return result;
        }

        private void ShowGlassMessage(string message, string heading, MessageBoxImage icon)
        {
            ShowGlassMessage(message, heading, icon, this);
        }

        private void ShowGlassMessage(string message, string heading, MessageBoxImage icon, Window owner)
        {
            DialogShell shell = CreateDialogShell(heading, 430, 238, owner);
            AddGlassMessageBody(shell, message, icon);

            WpfButton close = MakeButton("知道了", true);
            close.IsDefault = true;
            close.Click += delegate { shell.Window.DialogResult = true; };
            shell.Footer.Children.Add(close);
            shell.Window.ShowDialog();
        }

        private bool ShowGlassConfirm(string heading, string message, string confirmText, bool dangerous, Window owner)
        {
            DialogShell shell = CreateDialogShell(heading, 446, 232, owner);
            AddGlassMessageBody(shell, message, MessageBoxImage.Warning);
            bool accepted = false;

            WpfButton cancel = MakeButton("取消", false);
            cancel.IsCancel = true;
            cancel.Click += delegate { shell.Window.DialogResult = false; };
            shell.Footer.Children.Add(cancel);

            WpfButton confirm = MakeButton(confirmText, true);
            confirm.IsDefault = true;
            confirm.Margin = new Thickness(8, 0, 0, 0);
            if (dangerous)
            {
                confirm.Style = dangerButtonStyle;
            }
            confirm.Click += delegate
            {
                accepted = true;
                shell.Window.DialogResult = true;
            };
            shell.Footer.Children.Add(confirm);

            shell.Window.ShowDialog();
            return accepted;
        }

        private void AddGlassMessageBody(DialogShell shell, string message, MessageBoxImage icon)
        {
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var marker = new Border();
            marker.Width = 4;
            marker.MinHeight = 54;
            marker.CornerRadius = new CornerRadius(2);
            marker.VerticalAlignment = VerticalAlignment.Stretch;
            marker.Margin = new Thickness(0, 2, 12, 2);
            marker.Background = icon == MessageBoxImage.Error
                ? Theme.Danger
                : (icon == MessageBoxImage.Warning ? Theme.Accent : Theme.Success);
            Grid.SetColumn(marker, 0);
            body.Children.Add(marker);

            TextBlock copy = MakeText(message, 13, Theme.Ink, FontWeights.Normal);
            copy.TextWrapping = TextWrapping.Wrap;
            copy.LineHeight = 22;
            copy.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(copy, 1);
            body.Children.Add(copy);
            shell.Body.Children.Add(body);
        }

        private DialogShell CreateDialogShell(string heading, double width, double height)
        {
            return CreateDialogShell(heading, width, height, this);
        }

        private DialogShell CreateDialogShell(string heading, double width, double height, Window owner)
        {
            var window = new Window();
            window.Owner = owner ?? this;
            window.Title = heading;
            window.Width = width;
            window.Height = height;
            window.MinWidth = 380;
            window.MinHeight = 220;
            window.WindowStyle = WindowStyle.None;
            window.AllowsTransparency = true;
            window.Background = Brushes.Transparent;
            window.ResizeMode = ResizeMode.NoResize;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowInTaskbar = false;
            window.FontFamily = Theme.UiFont;

            var host = new Grid();
            var glass = new Border();
            glass.Margin = new Thickness(12);
            glass.CornerRadius = new CornerRadius(24);
            glass.Background = Theme.DialogGlass();
            glass.Effect = new DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 7,
                Direction = 270,
                Color = WpfColor.FromArgb(135, 0, 0, 0),
                Opacity = 0.32
            };
            host.Children.Add(glass);
            AddLiquidGlassHighlights(host, 12, 24);

            var outer = new Border();
            outer.Margin = new Thickness(12);
            outer.Padding = new Thickness(0);
            outer.CornerRadius = new CornerRadius(24);
            outer.Background = Brushes.Transparent;
            outer.BorderBrush = Theme.MakeBrush(120, 255, 255, 255);
            outer.BorderThickness = new Thickness(1);
            host.Children.Add(outer);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.Child = grid;

            var header = new Border();
            header.Padding = new Thickness(19, 14, 14, 11);
            header.Background = Brushes.Transparent;
            header.MouseLeftButtonDown += delegate
            {
                try
                {
                    window.DragMove();
                }
                catch
                {
                }
            };
            var headerGrid = new Grid();
            TextBlock headingText = MakeText(heading, 17, Theme.Ink, FontWeights.SemiBold);
            headerGrid.Children.Add(headingText);
            WpfButton close = MakeButton("关闭", false);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Padding = new Thickness(8, 3, 8, 3);
            close.Click += delegate { window.Close(); };
            headerGrid.Children.Add(close);
            header.Child = headerGrid;
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            var scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            var body = new StackPanel();
            body.Margin = new Thickness(19, 3, 19, 12);
            scroll.Content = body;
            Grid.SetRow(scroll, 1);
            grid.Children.Add(scroll);

            var footerLine = new Border();
            footerLine.Background = Theme.Hairline;
            footerLine.Height = 1;
            var footer = new StackPanel();
            footer.Orientation = Orientation.Horizontal;
            footer.HorizontalAlignment = HorizontalAlignment.Right;
            footer.Margin = new Thickness(19, 10, 19, 14);

            var footerHost = new StackPanel();
            footerHost.Children.Add(footerLine);
            footerHost.Children.Add(footer);
            Grid.SetRow(footerHost, 2);
            grid.Children.Add(footerHost);

            window.Content = host;
            var shell = new DialogShell();
            shell.Window = window;
            shell.Body = body;
            shell.Footer = footer;
            return shell;
        }

        private Style CreateButtonStyle(bool accent)
        {
            Brush accentBackground = Theme.AccentGlass();
            Brush quietBackground = Theme.MakeBrush(16, 255, 255, 255);
            Brush accentBorder = Theme.MakeBrush(222, 255, 188, 98);
            Brush quietBorder = Theme.MakeBrush(42, 255, 255, 255);
            var sheenBrush = new LinearGradientBrush(
                WpfColor.FromArgb(accent ? (byte)76 : (byte)34, 255, 255, 255),
                WpfColor.FromArgb(0, 255, 255, 255),
                new Point(0, 0),
                new Point(0, 1));
            sheenBrush.Freeze();

            var style = new Style(typeof(WpfButton));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, Theme.UiFont));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            style.Setters.Add(new Setter(Control.ForegroundProperty, accent ? Theme.ButtonTextOnAccent : Theme.InkSoft));
            style.Setters.Add(new Setter(Control.BackgroundProperty, accent ? accentBackground : quietBackground));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, accent ? accentBorder : quietBorder));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9, 3, 9, 3)));
            style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));

            var template = new ControlTemplate(typeof(WpfButton));
            var root = new FrameworkElementFactory(typeof(Grid));

            var shadow = new FrameworkElementFactory(typeof(Border), "Shadow");
            shadow.SetValue(
                Border.BackgroundProperty,
                accent
                    ? Theme.MakeBrush(56, 255, 116, 32)
                    : Theme.MakeBrush(12, 0, 0, 0));
            shadow.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            shadow.SetValue(UIElement.IsHitTestVisibleProperty, false);
            shadow.SetValue(UIElement.EffectProperty, new DropShadowEffect
            {
                BlurRadius = accent ? 13 : 6,
                ShadowDepth = accent ? 3 : 1,
                Direction = 270,
                Color = accent ? WpfColor.FromArgb(125, 255, 122, 34) : WpfColor.FromArgb(100, 0, 0, 0),
                Opacity = accent ? 0.42 : 0.14
            });
            root.AppendChild(shadow);

            var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
            chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            chrome.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            var contentGrid = new FrameworkElementFactory(typeof(Grid));
            var sheen = new FrameworkElementFactory(typeof(Border));
            sheen.SetValue(FrameworkElement.HeightProperty, 12.0);
            sheen.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
            sheen.SetValue(FrameworkElement.MarginProperty, new Thickness(1, 1, 1, 0));
            sheen.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            sheen.SetValue(Border.BackgroundProperty, sheenBrush);
            sheen.SetValue(UIElement.IsHitTestVisibleProperty, false);
            contentGrid.AppendChild(sheen);

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            contentGrid.AppendChild(presenter);
            chrome.AppendChild(contentGrid);
            root.AppendChild(chrome);
            template.VisualTree = root;

            var hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(accent
                ? new Setter(Border.BackgroundProperty, Theme.AccentGlassHover(), "Chrome")
                : new Setter(Border.BackgroundProperty, Theme.Hover, "Chrome"));
            template.Triggers.Add(hover);

            var pressed = new Trigger();
            pressed.Property = ButtonBase.IsPressedProperty;
            pressed.Value = true;
            pressed.Setters.Add(accent
                ? new Setter(Border.BackgroundProperty, Theme.MakeBrush(255, 229, 152, 67), "Chrome")
                : new Setter(Border.BackgroundProperty, Theme.Pressed, "Chrome"));
            template.Triggers.Add(pressed);

            var focus = new Trigger();
            focus.Property = UIElement.IsKeyboardFocusedProperty;
            focus.Value = true;
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Accent, "Chrome"));
            template.Triggers.Add(focus);

            var disabled = new Trigger();
            disabled.Property = UIElement.IsEnabledProperty;
            disabled.Value = false;
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabled);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private Style CreateLinkButtonStyle()
        {
            Style style = CreateButtonStyle(false);
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            return style;
        }

        private Style CreateDangerButtonStyle()
        {
            Style style = CreateButtonStyle(false);
            style.Setters.Add(new Setter(Control.BackgroundProperty, Theme.DangerGlass()));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.MakeBrush(160, 255, 192, 188)));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Theme.White));
            return style;
        }

        private Style CreateTextBoxStyle()
        {
            var style = new Style(typeof(TextBox));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, Theme.UiFont));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Ink));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Theme.Input));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.Hairline));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9, 7, 9, 7)));
            style.Setters.Add(new Setter(TextBox.SelectionBrushProperty, Theme.Highlight));
            style.Setters.Add(new Setter(TextBox.CaretBrushProperty, Theme.Ink));

            var template = new ControlTemplate(typeof(TextBox));
            var border = new FrameworkElementFactory(typeof(Border), "Chrome");
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
            border.AppendChild(host);
            template.VisualTree = border;

            var focus = new Trigger();
            focus.Property = UIElement.IsKeyboardFocusWithinProperty;
            focus.Value = true;
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Accent, "Chrome"));
            template.Triggers.Add(focus);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private Style CreateCheckStyle(double size)
        {
            var style = new Style(typeof(CheckBox));
            style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Ink));

            var template = new ControlTemplate(typeof(CheckBox));
            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(FrameworkElement.WidthProperty, size);
            grid.SetValue(FrameworkElement.HeightProperty, size);

            var square = new FrameworkElementFactory(typeof(Border), "Square");
            square.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2));
            square.SetValue(Border.BackgroundProperty, Theme.MakeBrush(52, 255, 255, 255));
            square.SetValue(Border.BorderBrushProperty, Theme.MakeBrush(210, 82, 94, 88));
            square.SetValue(Border.BorderThicknessProperty, new Thickness(1.4));
            grid.AppendChild(square);

            var mark = new FrameworkElementFactory(typeof(ShapePath), "Mark");
            mark.SetValue(ShapePath.DataProperty, Geometry.Parse("M 3,7 L 7,11 L 14,3"));
            mark.SetValue(WinShape.StrokeProperty, Theme.CheckMark);
            mark.SetValue(WinShape.StrokeThicknessProperty, 2.0);
            mark.SetValue(WinShape.StrokeStartLineCapProperty, PenLineCap.Round);
            mark.SetValue(WinShape.StrokeEndLineCapProperty, PenLineCap.Round);
            mark.SetValue(WinShape.StrokeLineJoinProperty, PenLineJoin.Round);
            mark.SetValue(UIElement.OpacityProperty, 0.0);
            mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.AppendChild(mark);
            template.VisualTree = grid;

            var checkedTrigger = new Trigger();
            checkedTrigger.Property = ToggleButton.IsCheckedProperty;
            checkedTrigger.Value = true;
            checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Theme.Accent, "Square"));
            checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Accent, "Square"));
            checkedTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 1.0, "Mark"));
            template.Triggers.Add(checkedTrigger);

            var hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.Accent, "Square"));
            template.Triggers.Add(hover);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private WpfButton MakeButton(string text, bool accent)
        {
            var button = new WpfButton();
            button.Content = text;
            button.Style = accent ? accentButtonStyle : quietButtonStyle;
            button.MinHeight = 26;
            return button;
        }

        private TextBox CreateTextBox()
        {
            var box = new TextBox();
            box.Style = inputStyle;
            return box;
        }

        private static TextBlock MakeText(string text, double size, Brush brush, FontWeight weight)
        {
            var block = new TextBlock();
            block.Text = text ?? "";
            block.FontFamily = Theme.UiFont;
            block.FontSize = size;
            block.Foreground = brush;
            block.FontWeight = weight;
            TextOptions.SetTextFormattingMode(block, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(block, TextRenderingMode.ClearType);
            return block;
        }

        private void CreateTrayIcon()
        {
            try
            {
                trayDrawingIcon = CreateAppIcon();
                trayIcon = new Forms.NotifyIcon();
                trayIcon.Icon = trayDrawingIcon;
                trayIcon.Text = "今日课桌";
                trayIcon.Visible = true;
                Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                    trayDrawingIcon.Handle,
                    Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(32, 32));

                var menu = new Forms.ContextMenuStrip();
                var show = new Forms.ToolStripMenuItem("显示今日课桌");
                show.Click += delegate { Dispatcher.BeginInvoke(new Action(ShowFromTray)); };
                menu.Items.Add(show);
                menu.Items.Add(new Forms.ToolStripSeparator());

                trayPinItem = new Forms.ToolStripMenuItem("窗口置顶");
                trayPinItem.CheckOnClick = false;
                trayPinItem.Checked = state.Window.Topmost;
                trayPinItem.Click += delegate { Dispatcher.BeginInvoke(new Action(ToggleTopmost)); };
                menu.Items.Add(trayPinItem);

                trayStartItem = new Forms.ToolStripMenuItem("开机自动启动");
                trayStartItem.CheckOnClick = false;
                trayStartItem.Checked = state.AutoStart;
                trayStartItem.Click += delegate { Dispatcher.BeginInvoke(new Action(ToggleAutoStart)); };
                menu.Items.Add(trayStartItem);

                menu.Items.Add(new Forms.ToolStripSeparator());
                var exit = new Forms.ToolStripMenuItem("退出");
                exit.Click += delegate { Dispatcher.BeginInvoke(new Action(ExitApplication)); };
                menu.Items.Add(exit);

                trayIcon.ContextMenuStrip = menu;
                trayIcon.DoubleClick += delegate { Dispatcher.BeginInvoke(new Action(ShowFromTray)); };
            }
            catch
            {
            }
        }

        private Drawing.Icon CreateAppIcon()
        {
            using (var bitmap = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Drawing.Graphics graphics = Drawing.Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                graphics.Clear(Drawing.Color.Transparent);
                using (var background = new Drawing.SolidBrush(Drawing.Color.FromArgb(236, 247, 248, 245)))
                using (var accent = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 211, 100, 55)))
                using (var ink = new Drawing.Pen(Drawing.Color.FromArgb(255, 44, 51, 48), 2.2f))
                {
                    graphics.FillEllipse(background, 1, 1, 30, 30);
                    graphics.FillEllipse(accent, 6, 6, 20, 20);
                    graphics.DrawLine(ink, 11, 17, 14, 20);
                    graphics.DrawLine(ink, 14, 20, 22, 12);
                }
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Drawing.Icon temp = Drawing.Icon.FromHandle(handle))
                    {
                        return (Drawing.Icon)temp.Clone();
                    }
                }
                finally
                {
                    Native.ReleaseIcon(handle);
                }
            }
        }

        private void ToggleAutoStart()
        {
            bool next = !state.AutoStart;
            if (TryConfigureAutoStart(next, true))
            {
                state.AutoStart = next;
                if (trayStartItem != null)
                {
                    trayStartItem.Checked = next;
                }
                SaveNow(false);
                ShowStatus(next ? "已启用开机自动启动" : "已关闭开机自动启动");
            }
        }

        private bool TryConfigureAutoStart(bool enabled, bool showError)
        {
            try
            {
                AutoStartManager.SetEnabled(enabled);
                state.AutoStart = enabled;
                if (trayStartItem != null)
                {
                    trayStartItem.Checked = enabled;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (showError)
                {
                    ShowGlassMessage(
                        "无法更新开机启动设置。\r\n" + ex.Message,
                        "开机启动设置失败",
                        MessageBoxImage.Warning);
                }
                return false;
            }
        }

        private void ExitApplication()
        {
            isExiting = true;
            SaveNow(false);
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayIcon = null;
            }
            WpfApplication.Current.Shutdown();
        }

        private void OnWindowClosing(object sender, CancelEventArgs args)
        {
            if (!isExiting)
            {
                args.Cancel = true;
                HideToTray();
                return;
            }
            SaveNow(false);
        }

        private void MarkDirty()
        {
            saveTimer.Stop();
            saveTimer.Start();
        }

        private void SaveNow(bool showSuccess)
        {
            saveTimer.Stop();
            try
            {
                CaptureWindowBounds(false);
                store.Save(state);
                if (showSuccess)
                {
                    ShowStatus("已保存");
                }
            }
            catch (Exception ex)
            {
                ShowStatus("保存失败：" + ex.Message, true);
            }
        }

        private void ShowStatus(string message)
        {
            ShowStatus(message, false);
        }

        private void ShowStatus(string message, bool isError)
        {
            currentStatus = message;
            statusTimer.Stop();
            if (statusBorder != null && statusText != null)
            {
                statusBorder.Visibility = String.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
                statusText.Text = message ?? "";
                statusText.Foreground = isError ? Theme.Danger : Theme.InkSoft;
            }
            else
            {
                Rebuild();
            }
            if (!String.IsNullOrWhiteSpace(message))
            {
                statusTimer.Start();
            }
        }

        private int ActiveAssignmentCount()
        {
            return state.Subjects.Sum(s => s.Assignments.Count(a => !IsComplete(a)));
        }

        private Assignment NextAssignment()
        {
            return state.Subjects
                .SelectMany(s => s.Assignments)
                .Where(a => !IsComplete(a))
                .OrderBy(DeadlineSortKey)
                .FirstOrDefault();
        }

        private static bool IsComplete(Assignment assignment)
        {
            if (assignment == null)
            {
                return false;
            }
            if (assignment.ManualComplete)
            {
                return true;
            }
            bool allDone = assignment.Steps != null &&
                assignment.Steps.Count > 0 &&
                assignment.Steps.All(s => s.IsDone);
            return allDone && !assignment.ReopenedAfterAuto;
        }

        private static string DeadlineSortKey(Assignment assignment)
        {
            DateTime deadline;
            if (!TryParseDate(assignment.Deadline, out deadline))
            {
                return "9999-12-31";
            }
            return deadline.ToString("yyyy-MM-dd");
        }

        private static string DeadlineShort(string deadlineText)
        {
            DeadlineState state = GetDeadlineState(deadlineText);
            return state.Text;
        }

        private static DeadlineState GetDeadlineState(Assignment assignment)
        {
            return GetDeadlineState(assignment.Deadline);
        }

        private static DeadlineState GetDeadlineState(string deadlineText)
        {
            DateTime deadline;
            if (!TryParseDate(deadlineText, out deadline))
            {
                return new DeadlineState { Kind = "none", Text = "无截止日期" };
            }
            int days = (deadline.Date - DateTime.Today).Days;
            if (days < 0)
            {
                return new DeadlineState { Kind = "overdue", Text = string.Format("逾期 {0} 天", -days) };
            }
            if (days == 0)
            {
                return new DeadlineState { Kind = "today", Text = "今天截止" };
            }
            if (days == 1)
            {
                return new DeadlineState { Kind = "soon", Text = "明天截止" };
            }
            if (days <= 3)
            {
                return new DeadlineState { Kind = "soon", Text = string.Format("{0} 天后截止", days) };
            }
            return new DeadlineState { Kind = "future", Text = string.Format("{0}月{1}日截止", deadline.Month, deadline.Day) };
        }

        private static bool TryParseDate(string text, out DateTime value)
        {
            return DateTime.TryParseExact(
                text ?? "",
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out value);
        }

        private static bool TryParseUserDate(string text, out DateTime value)
        {
            if (TryParseDate(text, out value))
            {
                return true;
            }
            if (DateTime.TryParse(
                text,
                System.Globalization.CultureInfo.CurrentCulture,
                System.Globalization.DateTimeStyles.None,
                out value))
            {
                return value.Year >= 1900 && value.Year <= 2200;
            }
            value = DateTime.MinValue;
            return false;
        }

        private static DateTime ParseDateTime(string text, DateTime fallback)
        {
            DateTime value;
            return DateTime.TryParse(text, out value) ? value : fallback;
        }

        private static string ChineseWeekday(DayOfWeek weekday)
        {
            switch (weekday)
            {
                case DayOfWeek.Monday: return "周一";
                case DayOfWeek.Tuesday: return "周二";
                case DayOfWeek.Wednesday: return "周三";
                case DayOfWeek.Thursday: return "周四";
                case DayOfWeek.Friday: return "周五";
                case DayOfWeek.Saturday: return "周六";
                default: return "周日";
            }
        }

        private static string AssignmentNoteKey(Assignment assignment)
        {
            return "a:" + assignment.Id.ToString("N");
        }

        private static string StepNoteKey(StepItem step)
        {
            return "s:" + step.Id.ToString("N");
        }

        private static string AssignmentExpandKey(Assignment assignment)
        {
            return "ae:" + assignment.Id.ToString("N");
        }

        private static TextBlock FindFirstTextBlock(DependencyObject parent)
        {
            var block = parent as TextBlock;
            if (block != null)
            {
                return block;
            }
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int index = 0; index < count; index++)
            {
                TextBlock found = FindFirstTextBlock(VisualTreeHelper.GetChild(parent, index));
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }
    }

    internal sealed class DeadlineState
    {
        public string Kind { get; set; }
        public string Text { get; set; }
    }
}
