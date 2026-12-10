using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SHADOW.Desktop;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private CpuTimes? _previousCpu;

    public MainWindow()
    {
        InitializeComponent();
        AppLog.Info("app.started");
        RefreshProviderStatus();
        _monitorTimer.Tick += (_, _) => RefreshSystemMetrics();
        Loaded += (_, _) => { RefreshSystemMetrics(); _monitorTimer.Start(); };
        Closed += (_, _) => _monitorTimer.Stop();
    }

    private void RefreshProviderStatus()
    {
        try
        {
            var savedKey = WindowsCredentialStore.Read();
            var environmentKey = Environment.GetEnvironmentVariable("SHADOW_API_KEY");
            var configured = !string.IsNullOrWhiteSpace(savedKey) || !string.IsNullOrWhiteSpace(environmentKey);
            ProviderStatus.Text = configured ? "AI provider: configured" : "AI provider: not configured";
        }
        catch (Exception ex)
        {
            AppLog.Error("dashboard.provider_status.failed", ex);
            ProviderStatus.Text = "AI provider: status unavailable";
        }
    }

    private void RefreshSystemMetrics()
    {
        try
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var current = new CpuTimes(ToUInt64(idle), ToUInt64(kernel), ToUInt64(user));
                if (_previousCpu is { } previous)
                {
                    var idleDelta = current.Idle - previous.Idle;
                    var totalDelta = (current.Kernel - previous.Kernel) + (current.User - previous.User);
                    if (totalDelta > 0)
                    {
                        var usage = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
                        CpuValue.Text = $"{usage:0}%";
                    }
                }
                _previousCpu = current;
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (GlobalMemoryStatusEx(ref memory))
            {
                var used = memory.TotalPhysical - memory.AvailablePhysical;
                MemoryValue.Text = $"{used / 1024d / 1024d / 1024d:0.0} / {memory.TotalPhysical / 1024d / 1024d / 1024d:0.0} GB";
            }

            var online = NetworkInterface.GetIsNetworkAvailable();
            NetworkValue.Text = online ? "Online" : "Offline";
            NetworkValue.Foreground = online
                ? new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#6DE2B2"))
                : new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E7A1A1"));
        }
        catch (Exception ex)
        {
            AppLog.Warning("dashboard.system_metrics.failed", ex);
        }
    }

    private static ulong ToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME time) =>
        ((ulong)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;

    private sealed record CpuTimes(ulong Idle, ulong Kernel, ulong User);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME idle,
        out System.Runtime.InteropServices.ComTypes.FILETIME kernel,
        out System.Runtime.InteropServices.ComTypes.FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string destination)
            return;

        if (destination == "Files")
        {
            var files = new FilesWindow { Owner = this };
            files.ShowDialog();
            FooterStatus.Text = "Files window closed. File search and previews are local and read-only.";
            return;
        }

        if (destination == "Voice")
        {
            var voice = new VoiceWindow { Owner = this };
            voice.ShowDialog();
            FooterStatus.Text = "Voice tools closed. Speech recognition runs locally on this PC.";
            return;
        }

        if (destination == "AI Chat")
        {
            var chat = new ChatWindow { Owner = this };
            chat.ShowDialog();
            FooterStatus.Text = "AI Chat closed. Conversation history is saved locally on this PC.";
            return;
        }

        if (destination == "Soul")
        {
            var soulStudio = new SoulStudioWindow { Owner = this };
            soulStudio.ShowDialog();
            var activeProfile = new SoulProfileStore().GetActiveProfile();
            FooterStatus.Text = $"Active character: {activeProfile.Name}. New AI chats use its profile.";
            return;
        }

        if (destination == "Settings")
        {
            var settings = new SettingsWindow { Owner = this };
            settings.ShowDialog();
            RefreshProviderStatus();
            FooterStatus.Text = "Provider settings checked. Open AI Chat to use them.";
            return;
        }

        if (destination == "Audit Log")
        {
            var auditLog = new AuditLogWindow { Owner = this };
            auditLog.ShowDialog();
            FooterStatus.Text = "Audit history closed. The local security log is read-only.";
            return;
        }

        if (destination == "Memory")
        {
            var memory = new MemoryWindow { Owner = this };
            memory.ShowDialog();
            FooterStatus.Text = "Memory manager closed. Your saved items remain local to this PC.";
            return;
        }

        if (destination == "Courses")
        {
            var courses = new CourseLibraryWindow { Owner = this };
            courses.ShowDialog();
            FooterStatus.Text = "Course library closed. Course checkpoints and lesson excerpts are stored locally.";
            return;
        }

        if (destination == "Skills")
        {
            var skills = new SkillLibraryWindow { Owner = this };
            skills.ShowDialog();
            FooterStatus.Text = "Learned skills reviewed. Saved procedural knowledge remains local to this PC.";
            return;
        }

        if (destination == "Computer Control")
        {
            var control = new ComputerControlWindow { Owner = this };
            control.ShowDialog();
            FooterStatus.Text = "Protected computer control closed. Confirmed actions are recorded locally.";
            return;
        }

        PageTitle.Text = destination.ToUpperInvariant();
        FooterStatus.Text = "SHADOW desktop foundation is running.";
    }
}